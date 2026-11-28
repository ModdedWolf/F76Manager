using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using F76ManagerApp.Managers;
using F76ManagerApp.Managers.Esp;
using Xunit;

/// <summary>
/// Full ESP mesh audit. Opt-in only: set F76_ESP_AUDIT=1 and have a local Fallout 76 install.
/// Writes audit.csv + audit-summary.md next to the test output directory.
/// </summary>
public class EspAuditTests
{
    private static readonly string[] Looks = { "outline", "rim", "fill", "bright" };
    private static readonly string[] Markers = { "none", "arrow", "icon", "letter", "beam" };

    [Fact]
    public void Full_mesh_audit_every_look_and_marker()
    {
        if (!IsAuditEnabled())
            return;
        if (!TryGameRoot(out string root))
            return;

        AppPaths.GamePath = root;
        string outDir = Path.Combine(AppContext.BaseDirectory, "esp-audit");
        Directory.CreateDirectory(outDir);
        string csvPath = Path.Combine(outDir, "audit.csv");
        string summaryPath = Path.Combine(outDir, "audit-summary.md");
        string checkpointPath = Path.Combine(outDir, "audit-checkpoint.txt");

        var catalog = EspCatalogBuilder.LoadOrBuild(force: true);
        Assert.NotEmpty(catalog.Entries);

        // Unique mesh → categories that use it.
        var meshCats = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in catalog.Entries)
        {
            foreach (var part in entry.Parts)
            {
                if (string.IsNullOrWhiteSpace(part.Mesh)) continue;
                string mesh = EspMeshResolver.NormalizeMesh(part.Mesh);
                if (!meshCats.TryGetValue(mesh, out var set))
                    meshCats[mesh] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                set.Add(entry.Category);
            }
        }

        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(checkpointPath))
        {
            foreach (var line in File.ReadAllLines(checkpointPath))
            {
                if (!string.IsNullOrWhiteSpace(line))
                    done.Add(line.Trim());
            }
        }

        var failures = new ConcurrentDictionary<(string Check, string Category), ConcurrentBag<string>>();
        var softSkips = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        long processed = done.Count;
        long total = meshCats.Count;
        var csvLock = new object();
        if (!File.Exists(csvPath))
            File.WriteAllText(csvPath, "category,mesh,look,marker,check,detail\n");

        var workDirRoot = Path.Combine(Path.GetTempPath(), "f76esp_audit_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDirRoot);

        try
        {
            var pending = meshCats.Keys.Where(m => !done.Contains(m)).ToList();
            // Optional sample limit for iterative fixes: F76_ESP_AUDIT_LIMIT=200
            if (int.TryParse(Environment.GetEnvironmentVariable("F76_ESP_AUDIT_LIMIT"), out int limit) &&
                limit > 0 &&
                pending.Count > limit)
            {
                // Stratify: up to N/categories per category, then fill.
                var byCat = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var mesh in pending)
                {
                    string cat = meshCats[mesh].OrderBy(c => c).First();
                    if (!byCat.TryGetValue(cat, out var list))
                        byCat[cat] = list = new List<string>();
                    list.Add(mesh);
                }
                int per = Math.Max(1, limit / Math.Max(1, byCat.Count));
                var sample = new List<string>();
                foreach (var kv in byCat.OrderBy(k => k.Key))
                    sample.AddRange(kv.Value.Take(per));
                if (sample.Count < limit)
                {
                    foreach (var mesh in pending)
                    {
                        if (sample.Count >= limit) break;
                        if (!sample.Contains(mesh, StringComparer.OrdinalIgnoreCase))
                            sample.Add(mesh);
                    }
                }
                pending = sample.Take(limit).ToList();
                total = pending.Count;
                Console.WriteLine($"[ESP AUDIT] Sample limit {limit}: auditing {pending.Count} meshes");
            }

            Parallel.ForEach(
                pending,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount - 1) },
                () =>
                {
                    string dir = Path.Combine(workDirRoot, "t" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(dir);
                    return (Work: dir, Glow: new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                },
                (mesh, loopState, local) =>
                {
                    _ = loopState;
                    string cats = string.Join("|", meshCats[mesh].OrderBy(c => c));
                    if (EspCatalogBuilder.IsPlayerBodyMeshPath(mesh) ||
                        (catalog.PlayerBodyMeshes != null && catalog.PlayerBodyMeshes.Contains(mesh)))
                    {
                        Interlocked.Increment(ref processed);
                        NoteSoft(softSkips, "player_body");
                        Checkpoint(checkpointPath, mesh);
                        return local;
                    }
                    if (catalog.PlayerWearableMeshes != null && catalog.PlayerWearableMeshes.Contains(mesh))
                    {
                        Interlocked.Increment(ref processed);
                        NoteSoft(softSkips, "player_wearable");
                        Checkpoint(checkpointPath, mesh);
                        return local;
                    }

                    if (!EspMeshResolver.TryReadMesh(mesh, out var nifBytes, out string? _))
                    {
                        // ESM references cut/test assets that are not packed in BA2s.
                        NoteSoft(softSkips, "missing_mesh");
                        Checkpoint(checkpointPath, mesh);
                        Interlocked.Increment(ref processed);
                        return local;
                    }

                    string work = local.Work;
                    var writtenGlow = local.Glow;

                    bool hasBounds = EspNifWriter.TryMeasureMeshBounds(
                        nifBytes, out float cx, out float cy, out float minZ, out float maxZ, out float _);
                    bool skinned = EspNifWriter.TryMeasureSkinnedArrowAnchor(
                        nifBytes, out float torsoX, out float torsoY, out float _, out float posedTop);
                    float expectedArrowZ = skinned
                        ? Math.Max(maxZ, posedTop) + EspMarkerFactory.DefaultMarkerGap
                        : maxZ + EspMarkerFactory.DefaultMarkerGap;
                    float expectedXyX = skinned ? torsoX : cx;
                    float expectedXyY = skinned ? torsoY : cy;

                    foreach (var lookMode in Looks)
                    {
                        IEnumerable<string> markers = string.Equals(lookMode, "bright", StringComparison.OrdinalIgnoreCase)
                            ? new[] { "none" }
                            : Markers;

                        foreach (var marker in markers)
                        {
                            var look = new EspLook
                            {
                                Mode = lookMode,
                                R = 0.1f,
                                G = 1f,
                                B = 0.25f,
                                Alpha = 0.55f,
                                Strength = 1f,
                                ThroughWalls = true,
                                Marker = marker,
                                MarkerHeight = 1.5f,
                                MarkerText = "A",
                                MarkerSpin = true,
                                Icon = "star"
                            };

                            var outcome = EspBuilder.ProcessMesh(mesh, nifBytes, look, work, writtenGlow);

                            if (outcome.BrightTintQueued)
                            {
                                foreach (var mat in outcome.BrightMaterialPaths)
                                {
                                    if (!EspMeshResolver.TryReadMaterial(mat, out var matBytes, out _))
                                    {
                                        // Absolute/dev paths and missing BGEMs are soft — Fill/Outline
                                        // already fall back to the embedded glow template.
                                        NoteSoft(softSkips, "bright_material_missing");
                                        continue;
                                    }
                                    if (EspMaterialWriter.IsJsonMaterial(matBytes))
                                    {
                                        NoteSoft(softSkips, "bright_material_json");
                                        continue;
                                    }
                                    if (!EspMaterialWriter.TryPrepareOriginal(
                                            matBytes, look.R, look.G, look.B, look.Strength,
                                            throughWalls: false, out _, out var tintErr))
                                    {
                                        Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                            "bright_tint_failed", tintErr ?? mat);
                                    }
                                }
                                continue;
                            }

                            if (outcome.Skipped)
                            {
                                string reason = outcome.SkipReason ?? "skipped";
                                // Soft: effect-only / no lighting materials to convert.
                                if (reason.Contains("no material", StringComparison.OrdinalIgnoreCase) ||
                                    reason.Contains("no shaders converted", StringComparison.OrdinalIgnoreCase) ||
                                    reason.Contains("no glow materials", StringComparison.OrdinalIgnoreCase))
                                {
                                    NoteSoft(softSkips, reason);
                                }
                                else
                                {
                                    Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                        "pipeline_skip", reason);
                                }
                                continue;
                            }

                            if (!outcome.Ok || outcome.Bytes == null)
                            {
                                Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                    "pipeline_failed", outcome.SkipReason ?? "ok=false");
                                continue;
                            }

                            if (!EspNifWriter.TryValidate(outcome.Bytes, out var nifErr))
                            {
                                Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                    "validate", nifErr ?? "fail");
                                continue;
                            }
                            if (!EspNifWriter.TryValidateGeometryShaderRefs(outcome.Bytes, out var geoErr))
                            {
                                Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                    "geo_refs", geoErr ?? "fail");
                                continue;
                            }

                            if (lookMode is "outline" or "rim")
                            {
                                // Actor Outline remaps to Rim-style copies.
                                bool actorOutlineAsRim = lookMode == "outline" &&
                                    EspCatalogBuilder.IsActorWorldMesh(mesh);
                                string prefix = (lookMode == "rim" || actorOutlineAsRim)
                                    ? "esp_rim" : "esp_outline";
                                int named = EspNifWriter.CountNamedGeometry(outcome.Bytes, prefix);
                                // Outline may drop tiny shapes; require at least one glow layer when
                                // shaders were converted.
                                if (outcome.ShadersConverted > 0 && named <= 0 &&
                                    (lookMode == "rim" || actorOutlineAsRim))
                                {
                                    Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                        "rim_missing", $"converted={outcome.ShadersConverted} named={named}");
                                }
                            }

                            bool expectMarker = (marker is "arrow" or "icon" or "letter" or "beam")
                                && EspCatalogBuilder.IsActorMarkerHostMesh(mesh);
                            if (expectMarker)
                            {
                                if (!EspNifWriter.TryReadEspMarkerNode(
                                        outcome.Bytes, out float tx, out float ty, out float tz,
                                        out _, out bool hasSpin))
                                {
                                    // Modular hosts skip the arrow when the connect-point
                                    // chain cannot be resolved (intentional — see plan).
                                    if (mesh.Contains("/parts/", StringComparison.OrdinalIgnoreCase) ||
                                        outcome.Warnings.Any(w =>
                                            w.Contains("marker skipped", StringComparison.OrdinalIgnoreCase)))
                                        NoteSoft(softSkips, "marker_frame_unresolved");
                                    else
                                        Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                            "marker_missing", "no esp_marker node");
                                }
                                else if (hasBounds)
                                {
                                    if (marker == "arrow")
                                    {
                                        if (hasSpin)
                                        {
                                            Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                                "arrow_spin", "arrow must not spin");
                                        }
                                        bool modularPart = mesh.Contains("/parts/", StringComparison.OrdinalIgnoreCase);
                                        if (modularPart)
                                        {
                                            // Part-local node is inverse(frame)*upright — check actor-space up.
                                            bool MeshLoad(string path, out byte[] b) =>
                                                EspMeshResolver.TryReadMesh(path, out b, out _);
                                            if (!EspNifWriter.TryReadEspMarkerNode(
                                                    outcome.Bytes, out float mtx, out float mty, out float mtz,
                                                    out float[] mrot, out _, out _) ||
                                                !EspAttachFrame.TryResolve(
                                                    mesh, nifBytes, null, null, MeshLoad, out var frame, out var frameWarn))
                                            {
                                                NoteSoft(softSkips, "marker_frame_unresolved");
                                            }
                                            else
                                            {
                                                var nodeLocal = new EspAttachFrame.Xform
                                                {
                                                    R0 = mrot[0], R1 = mrot[1], R2 = mrot[2],
                                                    R3 = mrot[3], R4 = mrot[4], R5 = mrot[5],
                                                    R6 = mrot[6], R7 = mrot[7], R8 = mrot[8],
                                                    Tx = mtx, Ty = mty, Tz = mtz, Scale = 1f
                                                };
                                                var actor = EspAttachFrame.Mul(frame, nodeLocal);
                                                float up = EspAttachFrame.UpDotWorldZ(actor);
                                                if (up < 0.996f) // cos(5°)
                                                {
                                                    Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                                        "arrow_not_upright",
                                                        $"upDot={up:0.####} frameWarn={frameWarn}");
                                                }
                                                float meshH = Math.Max(Math.Abs(Math.Max(maxZ, posedTop) - minZ), 1f);
                                                float actorTop = frame.Tz + meshH;
                                                float tipClear = EspMarkerFactory.DefaultMarkerGap;
                                                if (actor.Tz + 0.5f < actorTop + tipClear)
                                                {
                                                    Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                                        "arrow_touches_body",
                                                        $"actorTz={actor.Tz:0.###} actorTop={actorTop:0.###} gap={tipClear}");
                                                }
                                            }
                                        }
                                        else
                                        {
                                            // Tip at visual top + gap (allow 4 unit slack for float / bone noise).
                                            if (tz < expectedArrowZ - 4f)
                                            {
                                                Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                                    "arrow_z_low",
                                                    $"tz={tz:0.###} expected>={expectedArrowZ - 4f:0.###} maxZ={maxZ:0.###} posed={posedTop:0.###}");
                                            }
                                            if (tz + 0.5f < expectedArrowZ)
                                            {
                                                Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                                    "arrow_touches_body",
                                                    $"tz={tz:0.###} expected>={expectedArrowZ:0.###}");
                                            }
                                            float xyTol = Math.Max(8f, (Math.Abs(maxZ - minZ) + 1f) * 0.25f);
                                            if (Math.Abs(tx - expectedXyX) > xyTol || Math.Abs(ty - expectedXyY) > xyTol)
                                            {
                                                Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                                    "arrow_xy",
                                                    $"tx={tx:0.###},ty={ty:0.###} expected~({expectedXyX:0.###},{expectedXyY:0.###}) tol={xyTol:0.###}");
                                            }
                                        }
                                    }
                                    else if (marker == "beam")
                                    {
                                        if (tz > minZ + 8f)
                                        {
                                            Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                                "beam_base",
                                                $"tz={tz:0.###} expected~minZ={minZ:0.###}");
                                        }
                                    }
                                    else if (marker == "letter")
                                    {
                                        // Node Z is AABB/visual center minus half glyph height (see EspNifWriter).
                                        float letterH = 34f * EspMarkerFactory.NormalizeMarkerScale(1.5f);
                                        float expectedLetterZ = skinned
                                            ? Math.Max(maxZ, posedTop) - letterH * 0.5f
                                            : (minZ + maxZ) * 0.5f - letterH * 0.5f;
                                        if (Math.Abs(tz - expectedLetterZ) > 4f)
                                        {
                                            Record(failures, csvLock, csvPath, cats, mesh, lookMode, marker,
                                                "letter_mid",
                                                $"tz={tz:0.###} expected={expectedLetterZ:0.###}");
                                        }
                                    }
                                }
                            }
                        }
                    }

                    Checkpoint(checkpointPath, mesh);
                    long n = Interlocked.Increment(ref processed);
                    if (n % 100 == 0)
                        Console.WriteLine($"[ESP AUDIT] {n}/{total} meshes...");
                    return local;
                },
                local =>
                {
                    try { Directory.Delete(local.Work, true); } catch { /* best effort */ }
                });
        }
        finally
        {
            try { Directory.Delete(workDirRoot, true); } catch { }
        }

        // Actor coverage vs All Enemies BA2 (names only — never copy bytes into the repo).
        var coverageLines = new List<string>();
        string? ba2 = Directory.Exists(@"D:\Users\modded\Desktop\ESP")
            ? Directory.GetFiles(@"D:\Users\modded\Desktop\ESP", "Cr_Mrk_AiO.ba2", SearchOption.AllDirectories)
                .FirstOrDefault()
            : null;
        if (ba2 != null)
        {
            var text = Encoding.ASCII.GetString(File.ReadAllBytes(ba2));
            var refPaths = Regex.Matches(text, @"meshes[\\/][A-Za-z0-9_\\/\.\-]+\.nif", RegexOptions.IgnoreCase)
                .Select(m => m.Value.Replace('\\', '/').ToLowerInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var actorMeshes = catalog.Entries.Where(e => e.RecordType == "NPC_")
                .SelectMany(e => e.Parts.Select(p => EspMeshResolver.NormalizeMesh(p.Mesh)))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            int hit = refPaths.Count(p => actorMeshes.Contains(p));
            coverageLines.Add($"All Enemies BA2 overlap: {hit}/{refPaths.Count} ({actorMeshes.Count} actor meshes resolved)");
            var missing = refPaths.Where(p => !actorMeshes.Contains(p)).OrderBy(p => p).Take(40);
            coverageLines.Add("Missing sample:");
            coverageLines.AddRange(missing.Select(m => "- " + m));
            File.WriteAllLines(Path.Combine(outDir, "actor-coverage.md"), coverageLines);
        }

        var sb = new StringBuilder();
        sb.AppendLine("# ESP audit summary");
        sb.AppendLine();
        sb.AppendLine($"Meshes audited: {processed}/{total}");
        sb.AppendLine($"Failure groups: {failures.Count}");
        sb.AppendLine();
        sb.AppendLine("## Soft skips");
        foreach (var kv in softSkips.OrderByDescending(k => k.Value))
            sb.AppendLine($"- {kv.Key}: {kv.Value}");
        sb.AppendLine();
        sb.AppendLine("## Failures by check × category");
        int totalFails = 0;
        foreach (var kv in failures.OrderByDescending(k => k.Value.Count).ThenBy(k => k.Key.Check))
        {
            totalFails += kv.Value.Count;
            sb.AppendLine($"### {kv.Key.Check} / {kv.Key.Category} ({kv.Value.Count})");
            foreach (var ex in kv.Value.Distinct().Take(5))
                sb.AppendLine($"- `{ex}`");
        }
        sb.AppendLine();
        sb.AppendLine("## Actor coverage");
        foreach (var line in coverageLines)
            sb.AppendLine(line);
        File.WriteAllText(summaryPath, sb.ToString());
        Console.WriteLine(sb.ToString());

        Assert.True(totalFails == 0,
            $"ESP audit found {totalFails} failure(s). See {summaryPath}");
    }

    private static bool IsAuditEnabled()
        => string.Equals(Environment.GetEnvironmentVariable("F76_ESP_AUDIT"), "1", StringComparison.OrdinalIgnoreCase);

    private static void NoteSoft(ConcurrentDictionary<string, int> soft, string reason)
        => soft.AddOrUpdate(reason, 1, (_, n) => n + 1);

    private static void Record(
        ConcurrentDictionary<(string Check, string Category), ConcurrentBag<string>> failures,
        object csvLock,
        string csvPath,
        string categories,
        string mesh,
        string look,
        string marker,
        string check,
        string detail)
    {
        string cat = categories.Split('|')[0];
        var bag = failures.GetOrAdd((check, cat), _ => new ConcurrentBag<string>());
        bag.Add(mesh);

        string line = Csv(cat) + "," + Csv(mesh) + "," + Csv(look) + "," + Csv(marker) + "," +
                      Csv(check) + "," + Csv(detail);
        lock (csvLock)
            File.AppendAllText(csvPath, line + "\n");
    }

    private static string Csv(string s)
    {
        s ??= "";
        if (s.Contains(',') || s.Contains('"') || s.Contains('\n'))
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    private static void Checkpoint(string path, string mesh)
    {
        lock (path)
            File.AppendAllText(path, mesh + "\n");
    }

    private static bool TryGameRoot(out string root)
    {
        string[] candidates =
        {
            @"D:\Steam\steamapps\common\Fallout76",
            @"C:\Program Files (x86)\Steam\steamapps\common\Fallout76"
        };
        foreach (var candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "Fallout76.exe")) ||
                Directory.Exists(Path.Combine(candidate, "Data")))
            {
                root = candidate;
                return true;
            }
        }
        root = "";
        return false;
    }
}
