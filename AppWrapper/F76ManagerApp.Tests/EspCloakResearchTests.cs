using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using F76ManagerApp.Managers;
using F76ManagerApp.Managers.Esp;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Read-only research helpers for cloaking enemies and player-wearable coverage.
/// Gated so normal test runs stay fast.
/// </summary>
public class EspCloakResearchTests
{
    private readonly ITestOutputHelper _out;
    public EspCloakResearchTests(ITestOutputHelper o) => _out = o;

    [Fact]
    public void Report_actor_coverage_after_wearable_guard()
    {
        if (Environment.GetEnvironmentVariable("F76_ESP_CLOAK_RESEARCH") != "1")
            return;
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;
        var catalog = EspCatalogBuilder.LoadOrBuild(force: true);

        var cats = new[] { "enemies", "humans", "bosses", "legendary enemies", "event enemies" };
        foreach (var cat in cats)
        {
            var entries = catalog.Entries.Where(e => e.Category == cat && e.RecordType == "NPC_").ToList();
            int with = entries.Count(e => e.Parts.Count > 0);
            _out.WriteLine($"{cat}: {with}/{entries.Count} with meshes");
        }
        _out.WriteLine($"PlayerBodyMeshes: {catalog.PlayerBodyMeshes.Count}");
        _out.WriteLine($"PlayerWearableMeshes: {catalog.PlayerWearableMeshes.Count}");

        // Sample raiders: how many keep any mesh after wearable filter.
        var raiders = catalog.Entries.Where(e =>
            e.RecordType == "NPC_" &&
            e.EditorId.Contains("Raider", StringComparison.OrdinalIgnoreCase)).ToList();
        int raiderMeshes = raiders.Count(e => e.Parts.Count > 0);
        _out.WriteLine($"Raiders with meshes: {raiderMeshes}/{raiders.Count}");
        foreach (var r in raiders.Where(e => e.Parts.Count > 0).Take(8))
            _out.WriteLine($"  {r.EditorId}: {string.Join(", ", r.Parts.Select(p => p.Mesh))}");
    }

    [Fact]
    public void Scan_invisibility_chameleon_and_cloaking_npcs()
    {
        if (Environment.GetEnvironmentVariable("F76_ESP_CLOAK_RESEARCH") != "1")
            return;
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;

        string esm = Path.Combine(root, "Data", "SeventySix.esm");
        Assert.True(File.Exists(esm), esm);

        // Archetype enum (FO4/FO76 MGEF DATA): Invisibility=39, Chameleon=40 (approx — verify).
        // We'll collect MGEF by EDID keywords and by DATA archetype when present.
        var mgef = new Dictionary<uint, CloakMgef>();
        var efsh = new Dictionary<uint, CloakEfsh>();
        var spel = new Dictionary<uint, List<uint>>(); // spell -> mgef ids from EFID
        var ench = new Dictionary<uint, List<uint>>();
        var npcs = new List<CloakNpc>();

        using var fs = File.OpenRead(esm);
        using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
        SkipTes4(br);

        long length = fs.Length;
        while (fs.Position + 24 <= length)
        {
            long start = fs.Position;
            if (!TryReadHeader(br, out string type, out uint size, out uint flags, out uint formId))
                break;
            if (type == "GRUP")
                continue;

            byte[] payload;
            try
            {
                payload = br.ReadBytes((int)size);
                if (payload.Length != size) break;
                if ((flags & 0x00040000) != 0)
                    payload = Decompress(payload);
            }
            catch { break; }

            var fields = ParseFields(payload);
            string edid = GetZ(fields, "EDID");

            if (type == "MGEF")
            {
                // DATA layout: first uint32 is archetype (FO4).
                int archetype = -1;
                if (fields.TryGetValue("DATA", out var dataList) && dataList.Count > 0 && dataList[0].Length >= 4)
                    archetype = BitConverter.ToInt32(dataList[0], 0);
                uint hitShader = GetFormId(fields, "ESCE"); // not right — EFSH is in DATA
                // FO4 MGEF DATA: many fields; cast light / hit shader positions vary.
                // Prefer EDID + archetype heuristics.
                // Real invisibility / chameleon only — skip damage "cloak" auras.
                bool nameHit = edid.IndexOf("invis", StringComparison.OrdinalIgnoreCase) >= 0
                    || edid.IndexOf("chameleon", StringComparison.OrdinalIgnoreCase) >= 0
                    || edid.IndexOf("StealthBoy", StringComparison.OrdinalIgnoreCase) >= 0
                    || edid.IndexOf("AssaultronStealth", StringComparison.OrdinalIgnoreCase) >= 0
                    || edid.IndexOf("ActiveCamouflage", StringComparison.OrdinalIgnoreCase) >= 0
                    || edid.IndexOf("GhostBoy", StringComparison.OrdinalIgnoreCase) >= 0;
                if (nameHit)
                {
                    mgef[formId] = new CloakMgef
                    {
                        FormId = formId,
                        EditorId = edid,
                        Archetype = archetype,
                        HitShader = ExtractHitShader(fields),
                        Flags = flags
                    };
                }
            }
            else if (type == "EFSH")
            {
                efsh[formId] = new CloakEfsh
                {
                    FormId = formId,
                    EditorId = edid,
                    Flags = GetEfshFlags(fields),
                    RawFlags = flags
                };
            }
            else if (type == "SPEL" || type == "ENCH")
            {
                var effects = new List<uint>();
                if (fields.TryGetValue("EFID", out var efids))
                {
                    foreach (var b in efids)
                    {
                        if (b.Length >= 4)
                            effects.Add(BitConverter.ToUInt32(b, 0));
                    }
                }
                if (type == "SPEL") spel[formId] = effects;
                else ench[formId] = effects;
            }
            else if (type == "NPC_")
            {
                npcs.Add(new CloakNpc
                {
                    FormId = formId,
                    EditorId = edid,
                    SpellIds = GetFormIds(fields, "SPLO"),
                    PerkIds = GetFormIds(fields, "PRKR"), // PRKR is perk+rank
                    Keywords = GetFormIds(fields, "KWDA")
                });
            }
        }

        _out.WriteLine($"MGEF cloak candidates: {mgef.Count}");
        foreach (var m in mgef.Values.OrderBy(x => x.EditorId).Take(80))
        {
            string sh = m.HitShader != 0 && efsh.TryGetValue(m.HitShader, out var e)
                ? $"{e.EditorId} flags=0x{e.Flags:X8}"
                : $"0x{m.HitShader:X8}";
            _out.WriteLine($"  0x{m.FormId:X8} {m.EditorId} arch={m.Archetype} efsh={sh}");
        }

        var cloakMgefIds = new HashSet<uint>(mgef.Keys);
        var cloakSpells = spel.Where(kv => kv.Value.Any(id => cloakMgefIds.Contains(id)))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        var cloakEnch = ench.Where(kv => kv.Value.Any(id => cloakMgefIds.Contains(id)))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        _out.WriteLine($"SPEL with cloak MGEF: {cloakSpells.Count}");
        _out.WriteLine($"ENCH with cloak MGEF: {cloakEnch.Count}");

        // NPCs that directly list a cloak SPEL in SPLO.
        var cloakingNpcs = npcs.Where(n => n.SpellIds.Any(s => cloakSpells.ContainsKey(s))).ToList();
        _out.WriteLine($"NPC_ with cloak SPEL: {cloakingNpcs.Count}");

        var catalog = EspCatalogBuilder.LoadOrBuild(force: true);
        var byEdid = catalog.Entries
            .Where(e => e.RecordType == "NPC_")
            .GroupBy(e => e.EditorId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var groups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["stealth_boy_humans"] = new(),
            ["assaultron"] = new(),
            ["mothman"] = new(),
            ["legendary"] = new(),
            ["other"] = new()
        };

        string outDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "esp-audit");
        Directory.CreateDirectory(outDir);
        string reportPath = Path.Combine(outDir, "cloak-research.md");
        var sb = new StringBuilder();
        sb.AppendLine("# Cloak research");
        sb.AppendLine();
        sb.AppendLine($"MGEF candidates: {mgef.Count}");
        sb.AppendLine($"Cloaking NPC_ (direct SPEL): {cloakingNpcs.Count}");
        sb.AppendLine();
        sb.AppendLine("## Cloaking NPCs and ESP mesh coverage");
        int covered = 0;
        foreach (var n in cloakingNpcs.OrderBy(x => x.EditorId))
        {
            string group = Classify(n.EditorId);
            bool has = byEdid.TryGetValue(n.EditorId, out var entry) && entry.Parts.Count > 0;
            if (has) covered++;
            string meshes = has
                ? string.Join(", ", entry!.Parts.Select(p => p.Mesh))
                : "(no ESP meshes)";
            string line = $"- `{n.EditorId}` (0x{n.FormId:X8}) [{group}] {(has ? "COVERED" : "MISSING")}: {meshes}";
            groups[group].Add(line);
            sb.AppendLine(line);
        }
        sb.AppendLine();
        sb.AppendLine($"Covered: {covered}/{cloakingNpcs.Count}");
        sb.AppendLine();
        sb.AppendLine("## By group");
        foreach (var g in groups)
        {
            sb.AppendLine($"### {g.Key} ({g.Value.Count})");
            foreach (var line in g.Value.Take(40))
                sb.AppendLine(line);
            if (g.Value.Count > 40)
                sb.AppendLine($"... and {g.Value.Count - 40} more");
            sb.AppendLine();
        }

        sb.AppendLine("## MGEF → EFSH");
        foreach (var m in mgef.Values.OrderBy(x => x.EditorId))
        {
            if (m.HitShader != 0 && efsh.TryGetValue(m.HitShader, out var e))
                sb.AppendLine($"- {m.EditorId} → {e.EditorId} efshFlags=0x{e.Flags:X8} recFlags=0x{e.RawFlags:X8}");
            else
                sb.AppendLine($"- {m.EditorId} arch={m.Archetype} (no EFSH)");
        }

        File.WriteAllText(reportPath, sb.ToString());
        _out.WriteLine($"Wrote {reportPath}");
        _out.WriteLine($"Covered cloaking NPCs: {covered}/{cloakingNpcs.Count}");
    }

    private static string Classify(string edid)
    {
        if (edid.Contains("Assaultron", StringComparison.OrdinalIgnoreCase) ||
            edid.Contains("Robot", StringComparison.OrdinalIgnoreCase))
            return "assaultron";
        if (edid.Contains("Mothman", StringComparison.OrdinalIgnoreCase))
            return "mothman";
        if (edid.Contains("Legendary", StringComparison.OrdinalIgnoreCase) ||
            edid.Contains("LGND", StringComparison.OrdinalIgnoreCase))
            return "legendary";
        if (edid.Contains("Raider", StringComparison.OrdinalIgnoreCase) ||
            edid.Contains("BloodEagle", StringComparison.OrdinalIgnoreCase) ||
            edid.Contains("Cultist", StringComparison.OrdinalIgnoreCase) ||
            edid.Contains("Scorched", StringComparison.OrdinalIgnoreCase) ||
            edid.Contains("Settler", StringComparison.OrdinalIgnoreCase) ||
            edid.Contains("Human", StringComparison.OrdinalIgnoreCase) ||
            edid.Contains("Stealth", StringComparison.OrdinalIgnoreCase))
            return "stealth_boy_humans";
        return "other";
    }

    private sealed class CloakMgef
    {
        public uint FormId;
        public string EditorId = "";
        public int Archetype;
        public uint HitShader;
        public uint Flags;
    }

    private sealed class CloakEfsh
    {
        public uint FormId;
        public string EditorId = "";
        public uint Flags;
        public uint RawFlags;
    }

    private sealed class CloakNpc
    {
        public uint FormId;
        public string EditorId = "";
        public List<uint> SpellIds = new();
        public List<uint> PerkIds = new();
        public List<uint> Keywords = new();
    }

    // FO4 MGEF DATA: Hit Effect Shader is a formid inside DATA. Offsets vary by version;
    // also check DNAM / named fields when present. Fall back to scanning DATA for formids
    // that resolve as EFSH later.
    private static uint ExtractHitShader(Dictionary<string, List<byte[]>> fields)
    {
        if (fields.TryGetValue("DATA", out var list) && list.Count > 0)
        {
            var d = list[0];
            // Common FO4 layout: archetype(4) + ... hit shader around offset 0x40–0x60.
            // Scan every aligned formid; caller resolves against EFSH map.
            // Prefer a dedicated known offset when length allows.
            if (d.Length >= 0x48)
            {
                // Mutagen FO4: HitShader at offset after several floats — try 0x40.
                uint cand = BitConverter.ToUInt32(d, 0x40);
                if (cand != 0) return cand;
            }
        }
        return 0;
    }

    private static uint GetEfshFlags(Dictionary<string, List<byte[]>> fields)
    {
        // EFSH DATA starts with flags uint32 in FO4.
        if (!fields.TryGetValue("DATA", out var list) || list.Count == 0 || list[0].Length < 4)
            return 0;
        return BitConverter.ToUInt32(list[0], 0);
    }

    private static void SkipTes4(BinaryReader br)
    {
        if (!TryReadHeader(br, out var t, out var size, out _, out _)) return;
        if (t == "TES4") br.BaseStream.Position += size;
        else br.BaseStream.Position = 0;
    }

    private static bool TryReadHeader(BinaryReader br, out string type, out uint size, out uint flags, out uint formId)
    {
        type = ""; size = 0; flags = 0; formId = 0;
        if (br.BaseStream.Position + 24 > br.BaseStream.Length) return false;
        type = Encoding.ASCII.GetString(br.ReadBytes(4));
        size = br.ReadUInt32();
        flags = br.ReadUInt32();
        formId = br.ReadUInt32();
        br.ReadUInt32();
        br.ReadUInt16();
        br.ReadUInt16();
        return true;
    }

    private static byte[] Decompress(byte[] payload)
    {
        if (payload.Length < 4) return payload;
        uint uncompressed = BitConverter.ToUInt32(payload, 0);
        using var ms = new MemoryStream(payload, 4, payload.Length - 4);
        using var zs = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionMode.Decompress);
        var buf = new byte[uncompressed];
        int read = 0;
        while (read < buf.Length)
        {
            int n = zs.Read(buf, read, buf.Length - read);
            if (n <= 0) break;
            read += n;
        }
        return buf;
    }

    private static Dictionary<string, List<byte[]>> ParseFields(byte[] payload)
    {
        var fields = new Dictionary<string, List<byte[]>>(StringComparer.Ordinal);
        int o = 0;
        while (o + 6 <= payload.Length)
        {
            string type = Encoding.ASCII.GetString(payload, o, 4);
            ushort size = BitConverter.ToUInt16(payload, o + 4);
            o += 6;
            if (o + size > payload.Length) break;
            var data = new byte[size];
            Buffer.BlockCopy(payload, o, data, 0, size);
            o += size;
            if (!fields.TryGetValue(type, out var list))
                fields[type] = list = new List<byte[]>();
            list.Add(data);
        }
        return fields;
    }

    private static string GetZ(Dictionary<string, List<byte[]>> fields, string key)
    {
        if (!fields.TryGetValue(key, out var list) || list.Count == 0) return "";
        var d = list[0];
        int n = Array.IndexOf(d, (byte)0);
        if (n < 0) n = d.Length;
        return Encoding.UTF8.GetString(d, 0, n);
    }

    private static uint GetFormId(Dictionary<string, List<byte[]>> fields, string key)
    {
        if (!fields.TryGetValue(key, out var list) || list.Count == 0 || list[0].Length < 4) return 0;
        return BitConverter.ToUInt32(list[0], 0);
    }

    private static List<uint> GetFormIds(Dictionary<string, List<byte[]>> fields, string key)
    {
        var result = new List<uint>();
        if (!fields.TryGetValue(key, out var list)) return result;
        foreach (var d in list)
        {
            if (d.Length == 4)
                result.Add(BitConverter.ToUInt32(d, 0));
            else if (key == "KWDA" || key == "SPLO")
            {
                for (int i = 0; i + 4 <= d.Length; i += 4)
                    result.Add(BitConverter.ToUInt32(d, i));
            }
            else if (key == "PRKR" && d.Length >= 4)
                result.Add(BitConverter.ToUInt32(d, 0));
        }
        return result;
    }

    private static bool TryGameRoot(out string root)
    {
        root = @"D:\Steam\steamapps\common\Fallout76";
        if (Directory.Exists(root) && File.Exists(Path.Combine(root, "Fallout76.exe")))
            return true;
        root = "";
        return false;
    }
}
