using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace F76ManagerApp.Managers.Esp
{
    /// <summary>
    /// Catalog search: plain case-insensitive substring, plus a match that ignores spaces,
    /// underscores and dashes so "ghost boy" finds both "Ghost Boy" and "SDOW_SlasherGhostBoy".
    /// </summary>
    public static class EspSearch
    {
        public static string Normalize(string? s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c == ' ' || c == '_' || c == '-' || c == '\t') continue;
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        public static bool Matches(string? field, string query, string normalizedQuery)
        {
            if (string.IsNullOrEmpty(field) || string.IsNullOrEmpty(query)) return false;
            if (field.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
            return normalizedQuery.Length > 0 && Normalize(field).Contains(normalizedQuery, StringComparison.Ordinal);
        }

        public static string[] Words(string? query)
        {
            if (string.IsNullOrWhiteSpace(query)) return Array.Empty<string>();
            return query
                .Split(new[] { ' ', '_', '-', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => Singular(Normalize(w)))
                .Where(w => w.Length > 0)
                .Distinct()
                .ToArray();
        }

        public static bool MatchesWords(string[] words, params string?[] fields)
        {
            if (words.Length == 0) return false;
            string haystack = string.Concat(fields.Select(Normalize));
            return haystack.Length > 0 && words.All(w => haystack.Contains(w, StringComparison.Ordinal));
        }

        /// <summary>True when the entry has a real in-game name and is not cut or test content.</summary>
        public static bool IsNamedItem(string? name, string? editorId)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Contains('_')) return false;
            if (name.Equals("Invalid Item", StringComparison.OrdinalIgnoreCase)) return false;
            if (Normalize(name) == Normalize(editorId)) return false;
            return !CutPrefixes.Any(p => (editorId ?? "").StartsWith(p, StringComparison.OrdinalIgnoreCase));
        }

        private static readonly string[] CutPrefixes = { "zzz", "cut_", "del_", "debug", "test" };

        public static bool MatchesName(EspQuery query, string? name) =>
            Matches(name, query.Text, query.Normalized) || MatchesWords(query.Words, name);

        public static bool IsExactName(EspQuery query, string? name) =>
            query.Words.Length > 0 && Words(name).SequenceEqual(query.Words);

        /// <summary>Sort key for search results: lower is a better match.</summary>
        public static int Rank(EspQuery query, string? name, bool named)
        {
            if (!MatchesName(query, name)) return named ? 10 : 11;
            int rank =
                IsExactName(query, name) ? 0 :
                name!.StartsWith(query.Text, StringComparison.OrdinalIgnoreCase) ? 1 :
                (" " + name).Contains(" " + query.Text, StringComparison.OrdinalIgnoreCase) ? 2 : 3;
            return named ? rank : rank + 5;
        }

        private static string Singular(string word)
        {
            if (word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal)) return word[..^3] + "y";
            if (word.Length > 4 && (word.EndsWith("ches", StringComparison.Ordinal) || word.EndsWith("shes", StringComparison.Ordinal) ||
                                    word.EndsWith("xes", StringComparison.Ordinal) || word.EndsWith("sses", StringComparison.Ordinal)))
                return word[..^2];
            if (word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal)) return word[..^1];
            return word;
        }
    }

    /// <summary>A search text prepared once and matched against many entries.</summary>
    public sealed class EspQuery
    {
        public EspQuery(string? text)
        {
            Text = (text ?? "").Trim();
            Normalized = EspSearch.Normalize(Text);
            Words = EspSearch.Words(Text);
        }

        public string Text { get; }
        public string Normalized { get; }
        public string[] Words { get; }
        public bool IsEmpty => Text.Length == 0;
    }

    /// <summary>One search split into the name filters, best matches first.</summary>
    public sealed class EspSearchResults
    {
        public List<EspEntry> All { get; }
        public List<EspEntry> Named { get; }
        public List<EspEntry> NameMatches { get; }
        public List<EspEntry> Exact { get; }

        public EspSearchResults(IEnumerable<EspEntry> entries, string? search)
        {
            var query = new EspQuery(search);
            var rows = entries.Select(e => (Entry: e, Named: EspSearch.IsNamedItem(e.Name, e.EditorId))).ToList();
            if (!query.IsEmpty)
            {
                // Shorter names are closer to the search text, so they win within a rank.
                rows = rows
                    .Select(r => (Row: r, Rank: EspSearch.Rank(query, r.Entry.Name, r.Named)))
                    .OrderBy(x => x.Rank)
                    .ThenBy(x => x.Rank < 10 ? x.Row.Entry.Name.Length : 0)
                    .Select(x => x.Row)
                    .ToList();
            }

            All = rows.Select(r => r.Entry).ToList();
            Named = rows.Where(r => r.Named).Select(r => r.Entry).ToList();
            NameMatches = query.IsEmpty ? Named : Named.Where(e => EspSearch.MatchesName(query, e.Name)).ToList();
            Exact = query.IsEmpty ? Named : Named.Where(e => EspSearch.IsExactName(query, e.Name)).ToList();
        }

        public List<EspEntry> For(string? filter) => filter switch
        {
            "named" => Named,
            "name" => NameMatches,
            "exact" => Exact,
            _ => All
        };
    }

    public sealed class EspCatalog
    {
        public const string CurrentVersion = "16";
        public string Version { get; set; } = CurrentVersion;
        public string SourceEsm { get; set; } = "";
        public long SourceEsmTicks { get; set; }
        public long SourceStringsTicks { get; set; }
        public List<EspCategory> Categories { get; set; } = new();
        public List<EspEntry> Entries { get; set; } = new();

        [JsonIgnore]
        public Dictionary<string, List<string>> MeshUsers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Body/skin meshes belonging to the player human (or player-ghoul) race.
        /// Editing these would tint every player; the builder refuses them.
        /// </summary>
        [JsonIgnore]
        public HashSet<string> PlayerBodyMeshes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Worn meshes from playable ARMO records. Editing these would outline
        /// any player wearing that armor; the builder refuses them.
        /// </summary>
        [JsonIgnore]
        public HashSet<string> PlayerWearableMeshes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class EspCategory
    {
        public string Id { get; set; } = "";
        public string Label { get; set; } = "";
        public int Count { get; set; }
    }

    public sealed class EspEntry
    {
        public string Id { get; set; } = "";
        public uint FormId { get; set; }
        public string EditorId { get; set; } = "";
        public string Name { get; set; } = "";
        public string RecordType { get; set; } = "";
        public string Category { get; set; } = "";
        /// <summary>Race skeleton nif for modular robot attach-frame resolution.</summary>
        public string? SkeletonMesh { get; set; }
        public List<EspPart> Parts { get; set; } = new();
        public List<string> Components { get; set; } = new();
        public List<string> SharesMeshWith { get; set; } = new();
        public List<string> Tags { get; set; } = new();
        public List<EspRecipeIngredient>? Recipe { get; set; }
    }

    public sealed class EspRecipeIngredient
    {
        public string Name { get; set; } = "";
        public int Count { get; set; } = 1;
        public string? EntryId { get; set; }
        public string? Category { get; set; }
        public string? RecordType { get; set; }
        public string? Component { get; set; }
    }

    public sealed class EspPart
    {
        public string Id { get; set; } = "";
        public string Label { get; set; } = "";
        public string Mesh { get; set; } = "";
        public bool Shared { get; set; }
    }

    public static class EspCatalogBuilder
    {
        private static readonly HashSet<string> WantedTypes = new(StringComparer.Ordinal)
        {
            "MISC", "ALCH", "WEAP", "BOOK", "NOTE", "KEYM", "AMMO",
            "FLOR", "TREE", "CONT", "FURN", "ACTI", "MSTT", "STAT",
            "NPC_", "ARMO", "ARMA", "OMOD", "CMPO", "HDPT", "OTFT", "INGR",
            // Link-only: never become catalog entries.
            "RACE", "LVLN", "COBJ"
        };

        /// <summary>Races whose body/skin meshes are shared with the player avatar.</summary>
        private static readonly HashSet<string> PlayerSharedRaceEditorIds = new(StringComparer.OrdinalIgnoreCase)
        {
            "HumanRace",
            "HumanChildRace",
            "GhoulRace",
            "GHL_PlayerGhoulRace",
            "SCORE_S5_Inspector_HumanChildRace"
        };

        // FO4/FO76 NPC ACBS template flag bits (uint16 at offset 16).
        private const ushort TemplateUseTraits = 0x0001;
        private const ushort TemplateUseModel = 0x0040;
        private const ushort TemplateUseInventory = 0x0100;
        private const uint AcbsFemale = 0x00000001;

        /// <summary>FO4/FO76 ARMO record-header flag: armor is not player-wearable.</summary>
        private const uint ArmoNonPlayable = 0x00000004;

        /// <summary>
        /// Robot races whose body is assembled from Object Mods (no ARMA MOD2).
        /// When skin resolution yields nothing, pull part meshes under these folders.
        /// </summary>
        private static readonly Dictionary<string, string[]> ModularRobotMeshFolders =
            new(StringComparer.OrdinalIgnoreCase)
            {
                // Exact paths for Assaultron match All Enemies' proven core parts
                // (no DLC01 wasteland/construction variants — those crash packs).
                ["AssaultronRace"] = new[]
                {
                    "meshes/actors/robot/parts/headassaultron.nif",
                    "meshes/actors/robot/parts/armleftassaultron.nif",
                    "meshes/actors/robot/parts/armrightassaultron.nif",
                    "meshes/actors/robot/parts/frontarmorassaultron.nif",
                    "meshes/actors/robot/parts/reararmorassaultron.nif",
                    "meshes/actors/robot/parts/handleftassaultronblade.nif",
                    "meshes/actors/robot/parts/handleftassaultronclaw.nif",
                    "meshes/actors/robot/parts/handrightassaultronblade.nif",
                    "meshes/actors/robot/parts/handrightassaultronclaw.nif",
                    "meshes/actors/robot/parts/legleftarmorassaultronlow.nif",
                    "meshes/actors/robot/parts/legleftarmorassaultronupper.nif",
                    "meshes/actors/robot/parts/legrightarmorassaultronlow.nif",
                    "meshes/actors/robot/parts/legrightarmorassaultronupper.nif"
                },
                // Prefix match OR filename must contain the race token (shared robot/parts tree).
                ["ProtectronRace"] = new[]
                {
                    "meshes/actors/dlc01/robot/parts/protectron/",
                    "meshes/actors/robot/parts/*protectron*"
                },
                ["SentryBotRace"] = new[]
                {
                    "meshes/actors/dlc01/robot/parts/sentrybot/",
                    "meshes/actors/dlc04/spacebots/",
                    "meshes/actors/robot/parts/*sentry*"
                },
                ["RoboBrainRace"] = new[]
                {
                    "meshes/actors/dlc01/robot/parts/robobrain/",
                    "meshes/actors/robot/parts/*robobrain*"
                },
                ["HandyRace"] = new[]
                {
                    "meshes/actors/dlc01/robot/parts/mistergutsy/",
                    "meshes/actors/dlc01/robot/parts/mrshandy/",
                    "meshes/actors/robot/parts/*handy*",
                    "meshes/actors/robot/parts/*gutsy*"
                }
            };

        private static readonly Dictionary<string, string> ModularRobotSkeletons =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["AssaultronRace"] = "meshes/actors/robot/characterassets/skeleton.nif",
                ["ProtectronRace"] = "meshes/actors/robot/characterassets/skeleton.nif",
                ["SentryBotRace"] = "meshes/actors/robot/characterassets/skeleton.nif",
                ["RoboBrainRace"] = "meshes/actors/dlc01/createabot/characterassets/skeletonrobobrain.nif",
                ["HandyRace"] = "meshes/actors/dlc01/handycreateabot/characterassets/skeleton.nif"
            };

        public static string? SkeletonForRace(string? raceEditorId)
        {
            if (string.IsNullOrWhiteSpace(raceEditorId)) return null;
            return ModularRobotSkeletons.TryGetValue(raceEditorId, out var path) ? path : null;
        }

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            WriteIndented = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public static string CachePath => Path.Combine(AppPaths.SettingsFolder, "esp",
            AppPaths.IsXbox ? "catalog-xbox.json" : AppPaths.IsPts ? "catalog-pts.json" : "catalog.json");
        public static string ProjectsFolder => Path.Combine(AppPaths.SettingsFolder, "esp", "projects");

        public static EspCatalog LoadOrBuild(Action<string>? progress = null, bool force = false)
        {
            string dataPath = AppPaths.DataPath;
            if (string.IsNullOrWhiteSpace(dataPath) || !Directory.Exists(dataPath))
                throw new InvalidOperationException("Game Data path is not set.");

            string esm = FindEsm(dataPath);
            if (string.IsNullOrEmpty(esm) || !File.Exists(esm))
                throw new FileNotFoundException("SeventySix.esm not found in Data.");

            long esmTicks = File.GetLastWriteTimeUtc(esm).Ticks;
            long stringsTicks = GetStringsTicks(dataPath);
            string cachePath = CachePath;

            if (!force && File.Exists(cachePath))
            {
                try
                {
                    var cached = JsonSerializer.Deserialize<EspCatalog>(File.ReadAllText(cachePath), JsonOpts);
                    if (cached != null &&
                        string.Equals(cached.Version, EspCatalog.CurrentVersion, StringComparison.Ordinal) &&
                        string.Equals(cached.SourceEsm, esm, StringComparison.OrdinalIgnoreCase) &&
                        cached.SourceEsmTicks == esmTicks &&
                        cached.SourceStringsTicks == stringsTicks &&
                        cached.Entries.Count > 0)
                    {
                        FinalizeMeshSharing(cached);
                        progress?.Invoke($"Loaded ESP catalog ({cached.Entries.Count} entries).");
                        return cached;
                    }
                }
                catch { /* rebuild */ }
            }

            progress?.Invoke("Reading game strings...");
            var strings = LoadStrings(dataPath);
            progress?.Invoke("Scanning SeventySix.esm...");
            var catalog = ScanEsm(esm, strings, progress);
            progress?.Invoke("Checking game meshes...");
            PruneMissingMeshes(catalog, dataPath);
            catalog.Version = EspCatalog.CurrentVersion;
            catalog.SourceEsm = esm;
            catalog.SourceEsmTicks = esmTicks;
            catalog.SourceStringsTicks = stringsTicks;
            FinalizeMeshSharing(catalog);
            BuildCategories(catalog);

            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            string json = JsonSerializer.Serialize(catalog, JsonOpts);
            // Parallel tests may race on catalog.json — retry a few times.
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.WriteAllText(cachePath, json);
                    break;
                }
                catch (IOException) when (attempt < 8)
                {
                    System.Threading.Thread.Sleep(40 * (attempt + 1));
                }
            }
            progress?.Invoke($"ESP catalog ready ({catalog.Entries.Count} entries).");
            return catalog;
        }

        public static string FindEsm(string dataPath)
        {
            string primary = Path.Combine(dataPath, "SeventySix.esm");
            if (File.Exists(primary)) return primary;
            return Directory.GetFiles(dataPath, "*.esm")
                .OrderByDescending(f => f.IndexOf("SeventySix", StringComparison.OrdinalIgnoreCase) >= 0)
                .ThenBy(f => f)
                .FirstOrDefault() ?? "";
        }

        public const string LocalizationArchiveName = "SeventySix - Localization.ba2";
        public const string LocalizationStringsEntry = "strings/seventysix_en.strings";

        private static long GetStringsTicks(string dataPath)
        {
            long max = 0;
            string loc = Path.Combine(dataPath, LocalizationArchiveName);
            try { if (File.Exists(loc)) max = File.GetLastWriteTimeUtc(loc).Ticks; } catch { }
            foreach (var path in EnumerateStringSources(dataPath))
            {
                try
                {
                    long t = File.GetLastWriteTimeUtc(path).Ticks;
                    if (t > max) max = t;
                }
                catch { }
            }
            return max;
        }

        private static IEnumerable<string> EnumerateStringSources(string dataPath)
        {
            string[] names =
            {
                "SeventySix_en.STRINGS.json",
                "SeventySix_en.strings",
                "SeventySix_en.STRINGS",
                Path.Combine("Strings", "SeventySix_en.strings"),
                Path.Combine("Strings", "SeventySix_en.STRINGS"),
                Path.Combine("Strings", "SeventySix_en.strings.disabled")
            };
            foreach (var n in names)
            {
                string p = Path.Combine(dataPath, n);
                if (File.Exists(p)) yield return p;
            }
        }

        public static Dictionary<uint, string> LoadStrings(string dataPath)
        {
            var map = new Dictionary<uint, string>();

            // The game's own Localization.ba2 is updated with every patch. Loose extracted
            // strings files go stale, so newer items (e.g. Ghost Boy) would lose their names.
            // Prefer the archive unless a loose source is newer (a deliberate override).
            if (TryLoadArchiveStrings(dataPath, map)) return map;

            string json = Path.Combine(dataPath, "SeventySix_en.STRINGS.json");
            if (File.Exists(json))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(json));
                    if (doc.RootElement.TryGetProperty("entries", out var entries))
                    {
                        foreach (var e in entries.EnumerateArray())
                        {
                            if (!e.TryGetProperty("id", out var idEl)) continue;
                            uint id = idEl.ValueKind == JsonValueKind.Number ? idEl.GetUInt32() : 0;
                            string text = e.TryGetProperty("text", out var t) ? (t.GetString() ?? "") : "";
                            if (id != 0 && !string.IsNullOrWhiteSpace(text))
                                map[id] = text;
                        }
                        if (map.Count > 0) return map;
                    }
                }
                catch { }
            }

            foreach (var path in EnumerateStringSources(dataPath))
            {
                if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    LoadBinaryStrings(path, map);
                    if (map.Count > 0) return map;
                }
                catch { }
            }
            return map;
        }

        private static bool TryLoadArchiveStrings(string dataPath, Dictionary<uint, string> map)
        {
            string loc = Path.Combine(dataPath, LocalizationArchiveName);
            if (!File.Exists(loc)) return false;
            try
            {
                long archiveTicks = File.GetLastWriteTimeUtc(loc).Ticks;
                foreach (var loose in EnumerateStringSources(dataPath).Append(Path.Combine(dataPath, "SeventySix_en.STRINGS.json")))
                {
                    if (File.Exists(loose) && File.GetLastWriteTimeUtc(loose).Ticks > archiveTicks)
                        return false;
                }

                byte[] bytes = BA2Utility.ReadEntryBytes(loc, LocalizationStringsEntry);
                var fromArchive = new Dictionary<uint, string>();
                using (var ms = new MemoryStream(bytes, writable: false))
                    LoadBinaryStrings(ms, isDl: false, fromArchive);
                if (fromArchive.Count == 0) return false;
                foreach (var kv in fromArchive) map[kv.Key] = kv.Value;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void LoadBinaryStrings(string path, Dictionary<uint, string> map)
        {
            using var fs = File.OpenRead(path);
            bool isDl = path.Contains("dlstrings", StringComparison.OrdinalIgnoreCase) ||
                        path.Contains("ilstrings", StringComparison.OrdinalIgnoreCase);
            LoadBinaryStrings(fs, isDl, map);
        }

        private static void LoadBinaryStrings(Stream fs, bool isDl, Dictionary<uint, string> map)
        {
            using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
            uint count = br.ReadUInt32();
            uint dataSize = br.ReadUInt32();
            if (count > 5_000_000) return;
            var dir = new (uint Id, uint Offset)[count];
            for (uint i = 0; i < count; i++)
                dir[i] = (br.ReadUInt32(), br.ReadUInt32());
            long dataStart = fs.Position;
            foreach (var (id, offset) in dir)
            {
                if (id == 0) continue;
                long at = dataStart + offset;
                if (at < 0 || at >= fs.Length) continue;
                fs.Position = at;
                string text;
                if (isDl)
                {
                    uint len = br.ReadUInt32();
                    if (len == 0 || len > 100000) continue;
                    var bytes = br.ReadBytes((int)len);
                    int n = bytes.Length;
                    if (n > 0 && bytes[n - 1] == 0) n--;
                    text = Encoding.UTF8.GetString(bytes, 0, n);
                }
                else
                {
                    var bytes = new List<byte>();
                    while (fs.Position < fs.Length)
                    {
                        byte b = br.ReadByte();
                        if (b == 0) break;
                        bytes.Add(b);
                        if (bytes.Count > 100000) break;
                    }
                    text = Encoding.UTF8.GetString(bytes.ToArray());
                }
                if (!string.IsNullOrWhiteSpace(text))
                    map[id] = text;
            }
        }

        private static EspCatalog ScanEsm(string esmPath, Dictionary<uint, string> strings, Action<string>? progress)
        {
            var catalog = new EspCatalog();
            var cmpoNames = new Dictionary<uint, string>();
            var scratch = new List<RawRecord>();

            using var fs = File.OpenRead(esmPath);
            using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);

            // Skip TES4
            if (!TryReadRecordHeader(br, out var recType, out var dataSize, out _, out _)) return catalog;
            if (recType == "TES4") fs.Position += dataSize;
            else fs.Position = 0;

            long length = fs.Length;
            int processed = 0;
            while (fs.Position + 24 <= length)
            {
                long start = fs.Position;
                if (!TryReadRecordHeader(br, out recType, out dataSize, out uint flags, out uint formId))
                    break;

                if (recType == "GRUP")
                {
                    // GRUP header: type(4) + groupSize(4) + label(4) + groupType(4) + stamp(4) + unknown(4) = 24
                    // dataSize field is total group size including header
                    long groupEnd = start + dataSize;
                    if (groupEnd < fs.Position || groupEnd > length)
                    {
                        fs.Position = Math.Min(length, start + 24);
                        continue;
                    }
                    // Stay inside group; records follow. Do not skip the whole group.
                    continue;
                }

                byte[] payload;
                try
                {
                    payload = br.ReadBytes((int)dataSize);
                    if (payload.Length != dataSize) break;
                    if ((flags & 0x00040000) != 0)
                        payload = DecompressRecord(payload);
                }
                catch
                {
                    break;
                }

                processed++;
                if (processed % 50000 == 0)
                    progress?.Invoke($"Scanning records... {processed:N0}");

                if (!WantedTypes.Contains(recType)) continue;

                var fields = ParseFields(payload);
                string edid = GetZString(fields, "EDID");
                string name = ResolveFull(fields, strings);
                var meshes = ExtractMeshes(fields, recType);
                var meshRefs = ExtractMeshFormIds(fields);

                if (recType == "CMPO")
                {
                    if (!string.IsNullOrWhiteSpace(name))
                        cmpoNames[formId] = name;
                    else if (!string.IsNullOrWhiteSpace(edid))
                        cmpoNames[formId] = edid;
                    continue;
                }

                scratch.Add(new RawRecord
                {
                    FormId = formId,
                    Type = recType,
                    Flags = flags,
                    EditorId = edid,
                    Name = string.IsNullOrWhiteSpace(name) ? edid : name,
                    Meshes = meshes,
                    MeshFormIds = meshRefs,
                    Fields = fields
                });
            }

            progress?.Invoke("Building catalog entries...");
            var meshByForm = new Dictionary<uint, List<string>>();
            var refsByForm = new Dictionary<uint, List<uint>>();
            var byForm = new Dictionary<uint, RawRecord>();
            foreach (var raw in scratch)
            {
                meshByForm[raw.FormId] = raw.Meshes;
                refsByForm[raw.FormId] = raw.MeshFormIds;
                byForm[raw.FormId] = raw;
            }

            // Built once — ResolveActorMeshes skips these so NPC outfits don't
            // glow armor the player can wear.
            var playerWearables = CollectPlayerWearableMeshes(byForm);
            var actorIndex = new ActorResolveIndex(byForm, playerWearables);

            var entries = new List<EspEntry>();
            foreach (var raw in scratch)
            {
                // Link-only or head-part records: used while resolving actors/recipes, never listed.
                if (raw.Type is "RACE" or "LVLN" or "HDPT" or "OTFT" or "COBJ")
                    continue;

                if (raw.Type == "NPC_")
                    raw.Meshes = ResolveActorMeshes(raw, byForm, actorIndex);
                else
                    raw.Meshes = ResolveMeshPaths(raw, meshByForm, refsByForm);

                string category = Categorize(raw);
                var parts = new List<EspPart>();
                for (int i = 0; i < raw.Meshes.Count; i++)
                {
                    string mesh = NormalizeMesh(raw.Meshes[i]);
                    if (string.IsNullOrWhiteSpace(mesh)) continue;
                    parts.Add(new EspPart
                    {
                        Id = $"{raw.EditorId}|{i}",
                        Label = raw.Meshes.Count == 1 ? "Model" : $"Part {i + 1}",
                        Mesh = mesh
                    });
                }

                if (parts.Count == 0 && raw.Type is not "NPC_")
                {
                    // Still include named records without meshes? Skip.
                    if (raw.Type is "MISC" or "ALCH" or "WEAP" or "BOOK" or "FLOR" or "CONT" or "ACTI" or "FURN" or "NOTE" or "AMMO" or "KEYM" or "INGR" or "MSTT" or "STAT" or "ARMO" or "ARMA" or "OMOD")
                        continue;
                }

                var components = new List<string>();
                if (raw.Type == "MISC" && raw.Fields.TryGetValue("CVPA", out var cvpaList))
                {
                    foreach (var cvpa in cvpaList)
                    {
                        if (cvpa.Length < 8) continue;
                        // list of {int count, formId component}
                        for (int o = 0; o + 8 <= cvpa.Length; o += 8)
                        {
                            uint compId = BitConverter.ToUInt32(cvpa, o + 4);
                            if (cmpoNames.TryGetValue(compId, out var cname))
                                components.Add(cname);
                        }
                    }
                }

                string? skeletonMesh = null;
                if (raw.Type == "NPC_")
                {
                    uint raceId = GetFormId(raw.Fields, "RNAM");
                    if (raceId != 0 && byForm.TryGetValue(raceId, out var raceRec))
                        skeletonMesh = SkeletonForRace(raceRec.EditorId);
                }

                string id = string.IsNullOrWhiteSpace(raw.EditorId) ? $"0x{raw.FormId:X8}" : raw.EditorId;
                entries.Add(new EspEntry
                {
                    Id = id,
                    FormId = raw.FormId,
                    EditorId = raw.EditorId,
                    Name = string.IsNullOrWhiteSpace(raw.Name) ? id : raw.Name,
                    RecordType = raw.Type,
                    Category = category,
                    SkeletonMesh = skeletonMesh,
                    Parts = parts,
                    Components = components.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    Tags = BuildTags(raw, category, components)
                });
            }

            // Expand junk-by-component as virtual category membership via tags already set.
            catalog.Entries = entries
                .GroupBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            AttachCraftingRecipes(catalog, scratch, byForm, cmpoNames);
            catalog.PlayerBodyMeshes = CollectPlayerBodyMeshes(byForm);
            catalog.PlayerWearableMeshes = CollectPlayerWearableMeshes(byForm);
            return catalog;
        }

        private static void AttachCraftingRecipes(
            EspCatalog catalog,
            List<RawRecord> scratch,
            Dictionary<uint, RawRecord> byForm,
            Dictionary<uint, string> cmpoNames)
        {
            var entryByForm = new Dictionary<uint, EspEntry>();
            foreach (var e in catalog.Entries)
            {
                if (e.FormId != 0 && !entryByForm.ContainsKey(e.FormId))
                    entryByForm[e.FormId] = e;
            }

            // Map harvested item FormID (FLOR.PFIG) -> collectible world plant EspEntry.
            var floraByHarvestForm = new Dictionary<uint, EspEntry>();
            foreach (var raw in scratch)
            {
                if (raw.Type != "FLOR") continue;
                if (!entryByForm.TryGetValue(raw.FormId, out var floraEntry)) continue;
                uint pfig = GetFormId(raw.Fields, "PFIG");
                if (pfig == 0) continue;
                if (!floraByHarvestForm.TryGetValue(pfig, out var existing) ||
                    (EspSearch.IsNamedItem(floraEntry.Name, floraEntry.EditorId) && !EspSearch.IsNamedItem(existing.Name, existing.EditorId)) ||
                    (floraEntry.EditorId.Length < existing.EditorId.Length && EspSearch.IsNamedItem(floraEntry.Name, floraEntry.EditorId)))
                {
                    floraByHarvestForm[pfig] = floraEntry;
                }
            }

            // Parse COBJ records: CNAM = created item FormID, FVPA = { uint32 itemFormId, uint32 count } pairs.
            var recipeByCreatedForm = new Dictionary<uint, (List<EspRecipeIngredient> Ingredients, bool IsCut)>();
            foreach (var raw in scratch)
            {
                if (raw.Type != "COBJ") continue;
                uint createdFormId = GetFormId(raw.Fields, "CNAM");
                if (createdFormId == 0) continue;
                if (!raw.Fields.TryGetValue("FVPA", out var fvpaList)) continue;

                var list = new List<EspRecipeIngredient>();
                var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var fvpa in fvpaList)
                {
                    if (fvpa.Length < 8) continue;
                    for (int o = 0; o + 8 <= fvpa.Length; o += 8)
                    {
                        uint u0 = BitConverter.ToUInt32(fvpa, o);
                        uint u1 = BitConverter.ToUInt32(fvpa, o + 4);
                        uint ingFormId = u0;
                        int count = (int)Math.Clamp(u1, 1u, 9999u);
                        if (!byForm.ContainsKey(u0) && !cmpoNames.ContainsKey(u0) &&
                            (byForm.ContainsKey(u1) || cmpoNames.ContainsKey(u1)))
                        {
                            ingFormId = u1;
                            count = (int)Math.Clamp(u0, 1u, 9999u);
                        }
                        if (ingFormId == 0) continue;

                        EspRecipeIngredient? ing = null;
                        if (floraByHarvestForm.TryGetValue(ingFormId, out var flora))
                        {
                            ing = new EspRecipeIngredient
                            {
                                Name = flora.Name,
                                Count = count,
                                EntryId = flora.Id,
                                Category = flora.Category,
                                RecordType = flora.RecordType
                            };
                        }
                        else if (entryByForm.TryGetValue(ingFormId, out var direct))
                        {
                            ing = new EspRecipeIngredient
                            {
                                Name = direct.Name,
                                Count = count,
                                EntryId = direct.Id,
                                Category = direct.Category,
                                RecordType = direct.RecordType
                            };
                        }
                        else if (cmpoNames.TryGetValue(ingFormId, out var compName))
                        {
                            ing = new EspRecipeIngredient
                            {
                                Name = compName,
                                Count = count,
                                RecordType = "CMPO",
                                Component = compName
                            };
                        }
                        else if (byForm.TryGetValue(ingFormId, out var rawIng) && !string.IsNullOrWhiteSpace(rawIng.Name))
                        {
                            ing = new EspRecipeIngredient
                            {
                                Name = rawIng.Name,
                                Count = count,
                                RecordType = rawIng.Type
                            };
                        }

                        if (ing != null && seenKeys.Add($"{ing.EntryId ?? ing.Component ?? ing.Name}"))
                            list.Add(ing);
                    }
                }

                if (list.Count == 0) continue;
                bool isCut = raw.EditorId.StartsWith("zzz", StringComparison.OrdinalIgnoreCase) ||
                             raw.EditorId.StartsWith("cut_", StringComparison.OrdinalIgnoreCase) ||
                             raw.EditorId.StartsWith("del_", StringComparison.OrdinalIgnoreCase);

                if (!recipeByCreatedForm.TryGetValue(createdFormId, out var prev) ||
                    (prev.IsCut && !isCut) ||
                    (prev.IsCut == isCut && list.Count > prev.Ingredients.Count))
                {
                    recipeByCreatedForm[createdFormId] = (list, isCut);
                }
            }

            var recipeByItemName = new Dictionary<string, List<EspRecipeIngredient>>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in catalog.Entries)
            {
                if (recipeByCreatedForm.TryGetValue(e.FormId, out var rec))
                {
                    e.Recipe = rec.Ingredients;
                    if (!string.IsNullOrWhiteSpace(e.Name) && !recipeByItemName.ContainsKey(e.Name))
                        recipeByItemName[e.Name] = rec.Ingredients;
                }
            }

            // Also attach recipes to matching "Recipe: X" / "Plan: X" entries so looking up either works.
            foreach (var e in catalog.Entries)
            {
                if (e.Recipe != null || string.IsNullOrWhiteSpace(e.Name)) continue;
                string itemName = "";
                if (e.Name.StartsWith("Recipe: ", StringComparison.OrdinalIgnoreCase))
                    itemName = e.Name.Substring("Recipe: ".Length).Trim();
                else if (e.Name.StartsWith("Plan: ", StringComparison.OrdinalIgnoreCase))
                    itemName = e.Name.Substring("Plan: ".Length).Trim();

                if (!string.IsNullOrEmpty(itemName) && recipeByItemName.TryGetValue(itemName, out var rec))
                    e.Recipe = rec;
            }
        }

        private static HashSet<string> CollectPlayerBodyMeshes(Dictionary<uint, RawRecord> byForm)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in byForm.Values)
            {
                if (raw.Type != "RACE") continue;
                if (!IsPlayerSharedRace(raw.FormId, byForm)) continue;
                uint skinId = GetFormId(raw.Fields, "WNAM");
                if (skinId == 0) continue;
                foreach (var mesh in EnumerateArmoWornMeshes(skinId, raw.FormId, female: false, byForm))
                {
                    string n = NormalizeMesh(mesh);
                    if (!string.IsNullOrWhiteSpace(n)) set.Add(n);
                }
                foreach (var mesh in EnumerateArmoWornMeshes(skinId, raw.FormId, female: true, byForm))
                {
                    string n = NormalizeMesh(mesh);
                    if (!string.IsNullOrWhiteSpace(n)) set.Add(n);
                }
            }
            // Always refuse the standard characterassets tree even if race skin
            // parsing missed a part (hands, head, body).
            foreach (var entry in byForm.Values)
            {
                if (entry.Type is not ("ARMA" or "ARMO" or "HDPT")) continue;
                foreach (var mesh in entry.Meshes)
                {
                    string n = NormalizeMesh(mesh);
                    if (IsPlayerBodyMeshPath(n)) set.Add(n);
                }
                foreach (var key in new[] { "MOD2", "MOD3", "MODL" })
                {
                    string s = GetMeshString(entry.Fields, key);
                    if (string.IsNullOrWhiteSpace(s)) continue;
                    string n = NormalizeMesh(s);
                    if (IsPlayerBodyMeshPath(n)) set.Add(n);
                }
            }
            return set;
        }

        /// <summary>
        /// Every worn mesh belonging to an ARMO the player can equip. Glowing these
        /// would outline players in the same armor as NPC outfits.
        /// </summary>
        private static HashSet<string> CollectPlayerWearableMeshes(Dictionary<uint, RawRecord> byForm)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in byForm.Values)
            {
                if (raw.Type != "ARMO") continue;
                if ((raw.Flags & ArmoNonPlayable) != 0) continue;

                // Collect for both sexes and every race the ARMA lists — a mesh
                // shared with any player-wearable piece must stay untinted.
                foreach (var armaId in GetFormIds(raw.Fields, "MODL"))
                {
                    if (!byForm.TryGetValue(armaId, out var arma) || arma.Type != "ARMA")
                        continue;
                    foreach (var key in new[] { "MOD2", "MOD3" })
                    {
                        string s = GetMeshString(arma.Fields, key);
                        if (string.IsNullOrWhiteSpace(s)) continue;
                        string n = NormalizeMesh(s);
                        if (!string.IsNullOrWhiteSpace(n)) set.Add(n);
                    }
                }
            }
            return set;
        }

        private sealed class RawRecord
        {
            public uint FormId;
            public string Type = "";
            public uint Flags;
            public string EditorId = "";
            public string Name = "";
            public List<string> Meshes = new();
            public List<uint> MeshFormIds = new();
            public Dictionary<string, List<byte[]>> Fields = new();
        }

        private static bool TryReadRecordHeader(BinaryReader br, out string type, out uint dataSize, out uint flags, out uint formId)
        {
            type = ""; dataSize = 0; flags = 0; formId = 0;
            if (br.BaseStream.Position + 24 > br.BaseStream.Length) return false;
            var typeBytes = br.ReadBytes(4);
            type = Encoding.ASCII.GetString(typeBytes);
            dataSize = br.ReadUInt32();
            flags = br.ReadUInt32();
            formId = br.ReadUInt32();
            br.ReadUInt32(); // version control
            // FO4/FO76 records have an extra uint16 unknown / version after VC info in some versions.
            // Actually TES5/FO4 header is 24 bytes: type4 + size4 + flags4 + id4 + vc4 = 20... 
            // FO4 adds uint16 form version + uint16 = 24 total.
            br.ReadUInt16();
            br.ReadUInt16();
            return true;
        }

        private static byte[] DecompressRecord(byte[] payload)
        {
            if (payload.Length < 4) return payload;
            uint uncompressed = BitConverter.ToUInt32(payload, 0);
            using var input = new MemoryStream(payload, 4, payload.Length - 4);
            // Bethesda uses zlib (sometimes with 2-byte zlib header)
            try
            {
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream((int)Math.Min(uncompressed, 64 * 1024 * 1024));
                zlib.CopyTo(output);
                return output.ToArray();
            }
            catch
            {
                input.Position = 0;
                // Deflate without zlib header
                using var deflate = new DeflateStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                deflate.CopyTo(output);
                return output.ToArray();
            }
        }

        private static Dictionary<string, List<byte[]>> ParseFields(byte[] payload)
        {
            var map = new Dictionary<string, List<byte[]>>(StringComparer.Ordinal);
            int pos = 0;
            while (pos + 6 <= payload.Length)
            {
                string type = Encoding.ASCII.GetString(payload, pos, 4);
                pos += 4;
                ushort size = BitConverter.ToUInt16(payload, pos);
                pos += 2;
                if (type == "XXXX" && size == 4 && pos + 4 <= payload.Length)
                {
                    uint realSize = BitConverter.ToUInt32(payload, pos);
                    pos += 4;
                    if (pos + 6 > payload.Length) break;
                    type = Encoding.ASCII.GetString(payload, pos, 4);
                    pos += 4;
                    pos += 2; // dummy size
                    size = (ushort)Math.Min(realSize, int.MaxValue);
                    // real size may exceed ushort; use realSize
                    if (pos + realSize > payload.Length) break;
                    var big = new byte[realSize];
                    Buffer.BlockCopy(payload, pos, big, 0, (int)realSize);
                    pos += (int)realSize;
                    if (!map.TryGetValue(type, out var listBig))
                        map[type] = listBig = new List<byte[]>();
                    listBig.Add(big);
                    continue;
                }
                if (pos + size > payload.Length) break;
                var data = new byte[size];
                Buffer.BlockCopy(payload, pos, data, 0, size);
                pos += size;
                if (!map.TryGetValue(type, out var list))
                    map[type] = list = new List<byte[]>();
                list.Add(data);
            }
            return map;
        }

        private static string GetZString(Dictionary<string, List<byte[]>> fields, string key)
        {
            if (!fields.TryGetValue(key, out var list) || list.Count == 0) return "";
            var data = list[0];
            int n = data.Length;
            if (n > 0 && data[n - 1] == 0) n--;
            return Encoding.UTF8.GetString(data, 0, Math.Max(0, n));
        }

        private static string ResolveFull(Dictionary<string, List<byte[]>> fields, Dictionary<uint, string> strings)
        {
            if (!fields.TryGetValue("FULL", out var list) || list.Count == 0) return "";
            var data = list[0];
            if (data.Length == 4)
            {
                uint id = BitConverter.ToUInt32(data, 0);
                if (strings.TryGetValue(id, out var text)) return text;
                return "";
            }
            int n = data.Length;
            if (n > 0 && data[n - 1] == 0) n--;
            return Encoding.UTF8.GetString(data, 0, Math.Max(0, n));
        }

        private static readonly string[] ModelFieldKeys = { "MODL", "MOD2", "MOD3", "MOD4", "MOD5" };

        private static List<string> ExtractMeshes(Dictionary<string, List<byte[]>> fields, string recordType)
        {
            var meshes = new List<string>();
            foreach (var key in ModelFieldKeys)
            {
                if (!fields.TryGetValue(key, out var list)) continue;
                foreach (var data in list)
                {
                    int n = data.Length;
                    if (n > 0 && data[n - 1] == 0) n--;
                    if (n <= 0) continue;
                    // 4-byte form ids are resolved after the full scan.
                    if (n == 4) continue;
                    string s = Encoding.UTF8.GetString(data, 0, n);
                    if (s.EndsWith(".nif", StringComparison.OrdinalIgnoreCase) &&
                        (s.Contains('\\') || s.Contains('/') || s.Contains('.')))
                        meshes.Add(s);
                }
            }
            return meshes;
        }

        private static List<uint> ExtractMeshFormIds(Dictionary<string, List<byte[]>> fields)
        {
            var ids = new List<uint>();
            foreach (var key in ModelFieldKeys)
            {
                if (!fields.TryGetValue(key, out var list)) continue;
                foreach (var data in list)
                {
                    if (data.Length != 4) continue;
                    uint id = BitConverter.ToUInt32(data, 0);
                    if (id == 0) continue;
                    ids.Add(id);
                }
            }
            return ids;
        }

        /// <summary>
        /// Follow MODL form-id references up to one further hop so CAMP vendor
        /// furniture that points at a skin static still gets that static's nif.
        /// </summary>
        private static List<string> ResolveMeshPaths(
            RawRecord raw,
            Dictionary<uint, List<string>> meshByForm,
            Dictionary<uint, List<uint>> refsByForm)
        {
            var result = new List<string>();
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenForms = new HashSet<uint> { raw.FormId };

            void AddPaths(IEnumerable<string>? paths)
            {
                if (paths == null) return;
                foreach (var p in paths)
                {
                    if (string.IsNullOrWhiteSpace(p)) continue;
                    if (seenPaths.Add(p)) result.Add(p);
                }
            }

            void Follow(uint formId, int hopsLeft)
            {
                if (!seenForms.Add(formId)) return;
                if (meshByForm.TryGetValue(formId, out var paths))
                    AddPaths(paths);
                if (hopsLeft <= 0) return;
                if (!refsByForm.TryGetValue(formId, out var refs)) return;
                foreach (var next in refs)
                    Follow(next, hopsLeft - 1);
            }

            AddPaths(raw.Meshes);
            foreach (var id in raw.MeshFormIds)
                Follow(id, hopsLeft: 1);
            return result;
        }

        /// <summary>
        /// NPC_ body comes from race skin + outfit armor addons, not MODL.
        /// Follows templates / leveled lists when traits, model, or inventory are inherited.
        /// </summary>
        /// <summary>Lookups shared by every NPC during one catalog build.</summary>
        private sealed class ActorResolveIndex
        {
            private readonly Dictionary<uint, RawRecord> _byForm;
            private readonly Dictionary<string, List<string>> _modularParts = new(StringComparer.OrdinalIgnoreCase);
            private List<string>? _partMeshes;

            public HashSet<string> PlayerWearables { get; }
            public Dictionary<uint, List<RawRecord>> HeadPartsByRace { get; } = new();

            public ActorResolveIndex(Dictionary<uint, RawRecord> byForm, HashSet<string> playerWearables)
            {
                _byForm = byForm;
                PlayerWearables = playerWearables;
                foreach (var rec in byForm.Values)
                {
                    if (rec.Type != "HDPT") continue;
                    uint race = GetFormId(rec.Fields, "RNAM");
                    if (race == 0) continue;
                    if (!HeadPartsByRace.TryGetValue(race, out var list))
                        HeadPartsByRace[race] = list = new List<RawRecord>();
                    list.Add(rec);
                }
            }

            public List<string> ModularParts(string raceEditorId, string[] rules)
            {
                if (_modularParts.TryGetValue(raceEditorId, out var cached))
                    return cached;

                if (_partMeshes == null)
                {
                    var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    _partMeshes = new List<string>();
                    foreach (var rec in _byForm.Values)
                    {
                        if (rec.Type is not ("ARMO" or "ARMA" or "OMOD" or "HDPT")) continue;
                        foreach (var mesh in EnumerateRecordMeshCandidates(rec))
                        {
                            string n = NormalizeMesh(mesh);
                            if (n.StartsWith("meshes/actors/", StringComparison.OrdinalIgnoreCase) && all.Add(n))
                                _partMeshes.Add(n);
                        }
                    }
                }

                var parts = _partMeshes
                    .Where(n => !PlayerWearables.Contains(n) && MatchesModularFolder(n, rules))
                    .ToList();
                _modularParts[raceEditorId] = parts;
                return parts;
            }
        }

        private static List<string> ResolveActorMeshes(
            RawRecord npc,
            Dictionary<uint, RawRecord> byForm,
            ActorResolveIndex index)
        {
            var result = new List<string>();
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenNpcs = new HashSet<uint>();
            var playerWearables = index.PlayerWearables;

            void AddPath(string? path)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                if (!path.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) return;
                if (seenPaths.Add(path)) result.Add(path);
            }

            void CollectNpc(RawRecord actor, int depth)
            {
                if (actor == null || depth > 8) return;
                if (!seenNpcs.Add(actor.FormId)) return;

                uint raceId = GetFormId(actor.Fields, "RNAM");
                uint skinId = GetFormId(actor.Fields, "WNAM");
                uint outfitId = GetFormId(actor.Fields, "DOFT");
                uint templateId = GetFormId(actor.Fields, "TPLT");
                bool female = (GetAcbsFlags(actor.Fields) & AcbsFemale) != 0;
                ushort templateFlags = GetAcbsTemplateFlags(actor.Fields);

                // Leveled templates: union meshes from member NPCs.
                if (templateId != 0 && byForm.TryGetValue(templateId, out var template) && template.Type == "LVLN")
                {
                    foreach (var memberId in GetLevelListMembers(template.Fields))
                    {
                        if (!byForm.TryGetValue(memberId, out var member)) continue;
                        if (member.Type == "NPC_")
                            CollectNpc(member, depth + 1);
                        else if (member.Type == "LVLN")
                        {
                            foreach (var nestedId in GetLevelListMembers(member.Fields))
                            {
                                if (byForm.TryGetValue(nestedId, out var nested) && nested.Type == "NPC_")
                                    CollectNpc(nested, depth + 2);
                            }
                        }
                    }
                }

                // Walk the NPC template chain to fill missing race / skin / outfit.
                if (templateId != 0)
                {
                    var walk = new HashSet<uint> { actor.FormId };
                    uint cursor = templateId;
                    int hops = 0;
                    while (cursor != 0 && hops++ < 8 && walk.Add(cursor) && byForm.TryGetValue(cursor, out var chain))
                    {
                        if (chain.Type == "LVLN")
                            break;
                        if (chain.Type != "NPC_")
                            break;

                        ushort chainFlags = hops == 1 ? templateFlags : GetAcbsTemplateFlags(chain.Fields);
                        bool useTraits = (chainFlags & TemplateUseTraits) != 0 || raceId == 0;
                        bool useModel = (chainFlags & TemplateUseModel) != 0 || skinId == 0;
                        bool useInv = (chainFlags & TemplateUseInventory) != 0 || outfitId == 0;

                        if (useTraits && raceId == 0)
                            raceId = GetFormId(chain.Fields, "RNAM");
                        if (useModel && skinId == 0)
                            skinId = GetFormId(chain.Fields, "WNAM");
                        if (useInv && outfitId == 0)
                            outfitId = GetFormId(chain.Fields, "DOFT");

                        if (raceId != 0 && skinId != 0 && outfitId != 0)
                            break;

                        cursor = GetFormId(chain.Fields, "TPLT");
                    }
                }

                if (skinId == 0 && raceId != 0 && byForm.TryGetValue(raceId, out var raceRec))
                    skinId = GetFormId(raceRec.Fields, "WNAM");

                bool skipSkin = IsPlayerSharedRace(raceId, byForm);
                var skinFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (skinId != 0 && !skipSkin)
                {
                    foreach (var mesh in EnumerateArmoWornMeshes(skinId, raceId, female, byForm))
                    {
                        string n = NormalizeMesh(mesh);
                        if (playerWearables.Contains(n)) continue;
                        AddPath(mesh);
                        string folder = ActorMeshFolder(mesh);
                        if (!string.IsNullOrEmpty(folder))
                            skinFolders.Add(folder);
                    }
                }

                void AddWornArmo(uint armoId)
                {
                    foreach (var mesh in EnumerateArmoWornMeshes(armoId, raceId, female, byForm))
                    {
                        if (skipSkin && IsPlayerBodyMeshPath(mesh))
                            continue;
                        string n = NormalizeMesh(mesh);
                        if (playerWearables.Contains(n))
                            continue;
                        AddPath(mesh);
                    }
                }

                if (outfitId != 0 && byForm.TryGetValue(outfitId, out var otft) && otft.Type == "OTFT")
                {
                    foreach (var armoId in GetOutfitArmorIds(otft.Fields))
                        AddWornArmo(armoId);
                }

                // Robots (Assaultron, Protectron, …) wear body parts as inventory
                // ARMO items, not an OTFT outfit. Pull those worn meshes too.
                foreach (var itemId in GetInventoryItemIds(actor.Fields))
                {
                    if (!byForm.TryGetValue(itemId, out var item)) continue;
                    if (item.Type == "ARMO")
                        AddWornArmo(itemId);
                }

                // Creature head-part / variant meshes (bubbles, tails, etc.) that
                // share the race and live under the same actors/... folder as the skin.
                if (!skipSkin && raceId != 0 && skinFolders.Count > 0 &&
                    index.HeadPartsByRace.TryGetValue(raceId, out var raceHeadParts))
                {
                    foreach (var hdpt in raceHeadParts)
                    {
                        foreach (var mesh in hdpt.Meshes)
                        {
                            string folder = ActorMeshFolder(mesh);
                            if (folder.Length == 0 || !skinFolders.Contains(folder))
                                continue;
                            AddPath(mesh);
                        }
                        string modl = GetMeshString(hdpt.Fields, "MODL");
                        if (!string.IsNullOrWhiteSpace(modl))
                        {
                            string folder = ActorMeshFolder(modl);
                            if (folder.Length > 0 && skinFolders.Contains(folder))
                                AddPath(modl);
                        }
                    }
                }

                // Assaultron / Protectron / etc.: skin ARMA has no MOD2 — body parts
                // live as OMOD/ARMO meshes under actors/robot. Pull those folders.
                if (seenPaths.Count == 0 && raceId != 0 &&
                    byForm.TryGetValue(raceId, out var raceForParts) &&
                    ModularRobotMeshFolders.TryGetValue(raceForParts.EditorId, out var folders))
                {
                    foreach (var part in index.ModularParts(raceForParts.EditorId, folders))
                        AddPath(part);
                }
            }

            CollectNpc(npc, 0);
            return result;
        }

        private static IEnumerable<string> EnumerateRecordMeshCandidates(RawRecord rec)
        {
            foreach (var mesh in rec.Meshes)
                yield return mesh;
            foreach (var key in new[] { "MOD2", "MOD3", "MODL" })
            {
                string s = GetMeshString(rec.Fields, key);
                if (!string.IsNullOrWhiteSpace(s) && s.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
                    yield return s;
            }
        }

        /// <summary>
        /// Folder rules: exact <c>.nif</c> path, plain prefix, or <c>path/*token*</c>
        /// meaning under that directory and the file name contains the token.
        /// </summary>
        private static bool MatchesModularFolder(string normalizedMesh, string[] rules)
        {
            foreach (var rule in rules)
            {
                if (rule.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.Equals(normalizedMesh, NormalizeMesh(rule), StringComparison.OrdinalIgnoreCase))
                        return true;
                    continue;
                }
                int star = rule.IndexOf('*');
                if (star < 0)
                {
                    if (normalizedMesh.StartsWith(rule, StringComparison.OrdinalIgnoreCase))
                        return true;
                    continue;
                }
                string prefix = rule[..star];
                string token = rule[(star + 1)..].Trim('*');
                if (!normalizedMesh.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                string file = Path.GetFileNameWithoutExtension(normalizedMesh);
                if (file.Contains(token, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>True for creature/NPC meshes under <c>meshes/actors/</c>.</summary>
        public static bool IsActorWorldMesh(string? meshPath)
        {
            string n = NormalizeMesh(meshPath ?? "");
            return n.StartsWith("meshes/actors/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Marker host for actors: full creature bodies, or modular robot head/torso.
        /// Attachable limb/armor parts must not grow an <c>esp_marker</c> (crashes).
        /// </summary>
        public static bool IsActorMarkerHostMesh(string? meshPath)
        {
            string n = NormalizeMesh(meshPath ?? "");
            if (!IsActorWorldMesh(n)) return true;
            // Modular robot / bot part trees — only core head/torso carry the arrow
            // (not headarmor*, torsobackarmor*, satchels, etc.).
            if (n.Contains("/parts/", StringComparison.OrdinalIgnoreCase) ||
                n.Contains("/robot/", StringComparison.OrdinalIgnoreCase))
            {
                string file = Path.GetFileNameWithoutExtension(n);
                bool head = file.StartsWith("head", StringComparison.OrdinalIgnoreCase)
                    && !file.Contains("armor", StringComparison.OrdinalIgnoreCase)
                    && !file.Contains("hat", StringComparison.OrdinalIgnoreCase);
                bool torso = file.StartsWith("torso", StringComparison.OrdinalIgnoreCase)
                    && !file.Contains("armor", StringComparison.OrdinalIgnoreCase)
                    && !file.Contains("satchel", StringComparison.OrdinalIgnoreCase);
                return head || torso;
            }
            // Deathclaw / Trogg / etc. full-body NIFs.
            return true;
        }

        private static bool IsPlayerSharedRace(uint raceId, Dictionary<uint, RawRecord> byForm)
        {
            if (raceId == 0) return false;
            // Fallout 76 HumanRace
            if (raceId == 0x00013746) return true;
            if (!byForm.TryGetValue(raceId, out var race)) return false;
            if (PlayerSharedRaceEditorIds.Contains(race.EditorId)) return true;
            // SubGraph / variant races that reuse the human skin form.
            uint skin = GetFormId(race.Fields, "WNAM");
            return skin == 0x00000D64;
        }

        /// <summary>True for naked player body/head/hand meshes under actors/character.</summary>
        public static bool IsPlayerBodyMeshPath(string? meshPath)
        {
            string n = (meshPath ?? "").Replace('\\', '/').Trim().TrimStart('/').ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(n)) return false;
            if (!n.StartsWith("meshes/", StringComparison.Ordinal))
                n = "meshes/" + n;
            return n.StartsWith("meshes/actors/character/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// <c>meshes/actors/feralghoul</c> style folder used to attach race HDPT variants
        /// to the same creature family as the skin mesh.
        /// </summary>
        private static string ActorMeshFolder(string? meshPath)
        {
            string n = NormalizeMesh(meshPath ?? "");
            if (!n.StartsWith("meshes/actors/", StringComparison.OrdinalIgnoreCase))
                return "";
            string[] parts = n.Split('/', StringSplitOptions.RemoveEmptyEntries);
            // meshes / actors / {name} / ...
            if (parts.Length < 3) return "";
            return $"meshes/actors/{parts[2]}".ToLowerInvariant();
        }

        private static IEnumerable<string> EnumerateArmoWornMeshes(
            uint armoId,
            uint actorRaceId,
            bool female,
            Dictionary<uint, RawRecord> byForm)
        {
            if (armoId == 0 || !byForm.TryGetValue(armoId, out var armo) || armo.Type != "ARMO")
                yield break;

            bool anyArma = false;
            foreach (var armaId in GetFormIds(armo.Fields, "MODL"))
            {
                if (!byForm.TryGetValue(armaId, out var arma) || arma.Type != "ARMA")
                    continue;
                anyArma = true;
                if (!ArmaMatchesRace(arma, actorRaceId, byForm))
                    continue;

                string mod2 = GetMeshString(arma.Fields, "MOD2");
                string mod3 = GetMeshString(arma.Fields, "MOD3");
                // MOD4/MOD5 are 1st-person — skip for world ESP.
                if (female)
                {
                    if (!string.IsNullOrWhiteSpace(mod3)) yield return mod3;
                    else if (!string.IsNullOrWhiteSpace(mod2)) yield return mod2;
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(mod2)) yield return mod2;
                    else if (!string.IsNullOrWhiteSpace(mod3)) yield return mod3;
                }
            }

            // No armor-addon link: do not fall back to ARMO ground-object MOD2.
            _ = anyArma;
        }

        private static bool ArmaMatchesRace(RawRecord arma, uint actorRaceId, Dictionary<uint, RawRecord> byForm)
        {
            if (actorRaceId == 0) return true;
            uint primary = GetFormId(arma.Fields, "RNAM");
            if (primary == 0 || primary == actorRaceId) return true;
            foreach (var id in GetFormIds(arma.Fields, "MODL"))
            {
                if (id == actorRaceId) return true;
                if (byForm.TryGetValue(id, out var rec) && rec.Type == "RACE" && id == actorRaceId)
                    return true;
            }
            return false;
        }

        private static uint GetFormId(Dictionary<string, List<byte[]>> fields, string key)
        {
            if (!fields.TryGetValue(key, out var list) || list.Count == 0) return 0;
            var data = list[0];
            if (data.Length < 4) return 0;
            return BitConverter.ToUInt32(data, 0);
        }

        private static IEnumerable<uint> GetFormIds(Dictionary<string, List<byte[]>> fields, string key)
        {
            if (!fields.TryGetValue(key, out var list)) yield break;
            foreach (var data in list)
            {
                if (data.Length == 4)
                {
                    uint id = BitConverter.ToUInt32(data, 0);
                    if (id != 0) yield return id;
                }
                else if (data.Length > 4 && (data.Length % 4) == 0)
                {
                    for (int i = 0; i + 4 <= data.Length; i += 4)
                    {
                        uint id = BitConverter.ToUInt32(data, i);
                        if (id != 0) yield return id;
                    }
                }
            }
        }

        private static IEnumerable<uint> GetOutfitArmorIds(Dictionary<string, List<byte[]>> fields)
            => GetFormIds(fields, "INAM");

        /// <summary>CNTO inventory entries: count(i32) + formId(u32), optionally repeated.</summary>
        private static IEnumerable<uint> GetInventoryItemIds(Dictionary<string, List<byte[]>> fields)
        {
            if (!fields.TryGetValue("CNTO", out var list)) yield break;
            foreach (var data in list)
            {
                if (data.Length >= 8)
                {
                    uint id = BitConverter.ToUInt32(data, 4);
                    if (id != 0) yield return id;
                }
                else if (data.Length == 4)
                {
                    uint id = BitConverter.ToUInt32(data, 0);
                    if (id != 0) yield return id;
                }
            }
        }

        private static IEnumerable<uint> GetLevelListMembers(Dictionary<string, List<byte[]>> fields)
        {
            if (!fields.TryGetValue("LVLO", out var list)) yield break;
            foreach (var data in list)
            {
                // FO4/FO76 LVLO: level(2) + unk(2) + formId(4) + count(2) + unk(2) = 12
                // Some truncated variants still place formId at offset 4.
                if (data.Length >= 8)
                {
                    uint id = BitConverter.ToUInt32(data, 4);
                    if (id != 0) yield return id;
                }
                else if (data.Length == 4)
                {
                    uint id = BitConverter.ToUInt32(data, 0);
                    if (id != 0) yield return id;
                }
            }
        }

        private static uint GetAcbsFlags(Dictionary<string, List<byte[]>> fields)
        {
            if (!fields.TryGetValue("ACBS", out var list) || list.Count == 0) return 0;
            var data = list[0];
            if (data.Length < 4) return 0;
            return BitConverter.ToUInt32(data, 0);
        }

        private static ushort GetAcbsTemplateFlags(Dictionary<string, List<byte[]>> fields)
        {
            if (!fields.TryGetValue("ACBS", out var list) || list.Count == 0) return 0;
            var data = list[0];
            if (data.Length < 18) return 0;
            return BitConverter.ToUInt16(data, 16);
        }

        private static string GetMeshString(Dictionary<string, List<byte[]>> fields, string key)
        {
            if (!fields.TryGetValue(key, out var list) || list.Count == 0) return "";
            var data = list[0];
            int n = data.Length;
            if (n > 0 && data[n - 1] == 0) n--;
            if (n <= 4) return "";
            string s = Encoding.UTF8.GetString(data, 0, n);
            if (!s.Contains('.') || !(s.Contains('\\') || s.Contains('/') || s.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)))
                return "";
            return s;
        }

        private static string NormalizeMesh(string path)
        {
            string n = EspMeshResolver.NormalizeMesh(path);
            return n.EndsWith(".nif", StringComparison.Ordinal) ? n : "";
        }

        private static void PruneMissingMeshes(EspCatalog catalog, string dataPath)
        {
            var known = EspMeshResolver.MeshNamesFor(dataPath);
            if (known.Count == 0) return;
            bool hasLoose = Directory.Exists(Path.Combine(dataPath, "meshes"));
            bool Exists(string mesh) =>
                known.Contains(mesh) ||
                (hasLoose && File.Exists(Path.Combine(dataPath, mesh.Replace('/', Path.DirectorySeparatorChar))));
            catalog.Entries.RemoveAll(e =>
            {
                if (e.RecordType == "NPC_") return false;
                e.Parts.RemoveAll(p => !Exists(p.Mesh));
                return e.Parts.Count == 0;
            });
        }

        private static string Categorize(RawRecord raw)
        {
            string edid = (raw.EditorId ?? "").ToLowerInvariant();
            string name = (raw.Name ?? "").ToLowerInvariant();

            if (raw.Type == "NPC_") return CategorizeNpc(edid, name);
            if (raw.Type == "WEAP") return "weapons";
            if (raw.Type == "BOOK")
            {
                if (edid.Contains("bobble") || name.Contains("bobblehead")) return "bobbleheads";
                if (edid.Contains("magazine") || name.Contains("magazine")) return "magazines";
                if (edid.Contains("plan") || name.Contains("plan:") || name.StartsWith("plan ")) return "plans";
                return "notes_holotapes";
            }
            if (raw.Type == "NOTE") return "notes_holotapes";
            if (raw.Type is "FLOR" or "TREE" or "INGR") return "plants";
            if (raw.Type == "ALCH")
            {
                if (edid.Contains("nuka") || name.Contains("nuka")) return "aid_food";
                return "aid_food";
            }
            // CAMP stash vendors other players buy from. Match editor id only —
            // display names and Atom Shop "GoldVendor" suffixes are not enough.
            if (raw.Type is "FURN" or "STAT" or "MSTT" or "CONT" or "ACTI" or "OMOD")
            {
                if (IsPlayerVendorEditorId(edid))
                    return "vending";
            }
            if (raw.Type == "CONT")
            {
                if (edid.Contains("stash") || edid.Contains("ammobox") || edid.Contains("aidbox") ||
                    edid.Contains("scrapbox") || name.Contains("stash") || name.Contains("storage"))
                    return "camp_storage";
                if (edid.Contains("duffel") || edid.Contains("saf") || edid.Contains("firstaid") ||
                    edid.Contains("ammocan") || edid.Contains("toolbox") || edid.Contains("cooler"))
                    return "loot_spots";
                return "loot_spots";
            }
            if (raw.Type == "FURN")
            {
                if (edid.Contains("workbench") || edid.Contains("workshop") || name.Contains("workbench") ||
                    name.Contains("crafting") || edid.Contains("powerarmor"))
                    return "workbenches";
                return "world_objects";
            }
            if (raw.Type == "ACTI")
            {
                if (IsEventEdid(edid)) return "events";
                return "world_objects";
            }
            if (raw.Type == "MISC")
            {
                if (edid.Contains("bobble") || name.Contains("bobblehead")) return "bobbleheads";
                if (edid.Contains("plan") || name.Contains("plan")) return "plans";
                if (edid.Contains("lootbag") || edid.Contains("meatpile") || edid.Contains("scrappile") ||
                    name.Contains("loot bag"))
                    return "loot_bags";
                return "junk";
            }
            if (raw.Type is "MSTT" or "STAT")
            {
                if (IsEventEdid(edid)) return "events";
                return "world_objects";
            }
            if (raw.Type is "ARMO" or "ARMA") return "clothes";
            if (raw.Type == "OMOD") return "weapons";
            if (raw.Type == "AMMO") return "aid_food";
            if (raw.Type == "KEYM") return "world_objects";
            return "world_objects";
        }

        /// <summary>
        /// Editor ids for CAMP machines that sell from a player's stash.
        /// </summary>
        public static bool IsPlayerVendorEditorId(string? editorId)
        {
            string edid = (editorId ?? "").ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(edid)) return false;
            return edid.Contains("workshopplayervending") ||
                   edid.Contains("playervendingstation");
        }

        /// <summary>
        /// Atom Shop / ATX CAMP workshop buildables. Sharing a mesh with these
        /// only affects player CAMPs, not world objects across Appalachia.
        /// </summary>
        public static bool IsCampBuildableEditorId(string? editorId)
        {
            string edid = (editorId ?? "").Trim();
            if (string.IsNullOrWhiteSpace(edid)) return false;
            return edid.StartsWith("atx_workshop", StringComparison.OrdinalIgnoreCase);
        }

        private static string CategorizeNpc(string edid, string name)
        {
            if (edid.Contains("boss") || name.Contains("queen") || name.Contains("titan") ||
                edid.Contains("sbq") || edid.Contains("earle") || edid.Contains("ultracite"))
                return "bosses";
            if (edid.Contains("legendary") || name.Contains("legendary") || edid.Contains("bounty"))
                return "legendary_enemies";
            if (edid.Contains("settler") || edid.Contains("responder") || edid.Contains("raider") && edid.Contains("vendor") ||
                edid.Contains("ally") || name.Contains("vendor"))
                return "humans";
            if (IsEventEdid(edid)) return "event_enemies";
            if (edid.Contains("player") || edid.Contains("human") || edid.Contains("settler") ||
                edid.Contains("bloodeagle") || edid.Contains("cultist") || edid.Contains("fanatic") ||
                edid.Contains("communist") || edid.Contains("raider"))
                return "humans";
            return "enemies";
        }

        private static bool IsEventEdid(string edid)
        {
            string[] keys =
            {
                "fasnacht", "mothman", "meatweek", "slasher", "mischief", "invaders",
                "equinox", "raid", "gleaming", "encryptid", "eviction", "uranium",
                "radiationrumble", "mostwanted", "campfire", "distinguished", "tunneloflove",
                "luckystrike", "dangerouspastimes", "atlantic", "pitt", "expedition"
            };
            foreach (var k in keys)
                if (edid.Contains(k)) return true;
            return false;
        }

        private static List<string> BuildTags(RawRecord raw, string category, List<string> components)
        {
            var tags = new List<string> { category, raw.Type.ToLowerInvariant() };
            foreach (var c in components)
                tags.Add("component:" + c);
            string edid = (raw.EditorId ?? "").ToLowerInvariant();
            if (edid.Contains("legendary")) tags.Add("legendary");
            if (edid.Contains("boss")) tags.Add("boss");
            return tags;
        }

        private static void FinalizeMeshSharing(EspCatalog catalog)
        {
            var meshUsers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            catalog.PlayerBodyMeshes ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in catalog.Entries)
            {
                foreach (var part in entry.Parts)
                {
                    if (string.IsNullOrWhiteSpace(part.Mesh)) continue;
                    if (!meshUsers.TryGetValue(part.Mesh, out var list))
                        meshUsers[part.Mesh] = list = new List<string>();
                    if (!list.Contains(entry.Id, StringComparer.OrdinalIgnoreCase))
                        list.Add(entry.Id);
                    if (IsPlayerBodyMeshPath(part.Mesh))
                        catalog.PlayerBodyMeshes.Add(NormalizeMesh(part.Mesh));
                }
            }

            foreach (var entry in catalog.Entries)
            {
                var shares = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var part in entry.Parts)
                {
                    if (!meshUsers.TryGetValue(part.Mesh, out var users)) continue;
                    part.Shared = users.Count > 1;
                    foreach (var u in users)
                    {
                        if (!string.Equals(u, entry.Id, StringComparison.OrdinalIgnoreCase))
                            shares.Add(u);
                    }
                }
                entry.SharesMeshWith = shares.Take(40).ToList();
            }
            catalog.MeshUsers = meshUsers;
        }

        private static void BuildCategories(EspCatalog catalog)
        {
            var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["bobbleheads"] = "Bobbleheads",
                ["magazines"] = "Magazines",
                ["plans"] = "Plans",
                ["plants"] = "Plants",
                ["aid_food"] = "Aid & Food",
                ["junk"] = "Junk & Misc",
                ["weapons"] = "Weapons",
                ["loot_spots"] = "Loot Spots",
                ["loot_bags"] = "Loot Bags",
                ["camp_storage"] = "CAMP Storage",
                ["notes_holotapes"] = "Notes & Holotapes",
                ["clothes"] = "Clothes",
                ["vending"] = "Vending Machines",
                ["workbenches"] = "Workbenches",
                ["events"] = "Events",
                ["enemies"] = "Enemies",
                ["bosses"] = "Bosses",
                ["humans"] = "Human Enemies",
                ["event_enemies"] = "Event Enemies",
                ["legendary_enemies"] = "Legendary Enemies",
                ["world_objects"] = "World Objects"
            };

            var cats = catalog.Entries
                .GroupBy(e => e.Category, StringComparer.OrdinalIgnoreCase)
                .Select(g => new EspCategory
                {
                    Id = g.Key,
                    Label = labels.TryGetValue(g.Key, out var l) ? l : g.Key,
                    Count = g.Count()
                })
                .ToList();

            // Junk-by-component virtual categories (Steel, Screws, Adhesive...).
            var byComponent = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in catalog.Entries)
            {
                foreach (var c in e.Components)
                {
                    if (string.IsNullOrWhiteSpace(c)) continue;
                    byComponent[c] = byComponent.GetValueOrDefault(c) + 1;
                }
            }
            foreach (var kv in byComponent.OrderByDescending(k => k.Value).Take(40))
            {
                cats.Add(new EspCategory
                {
                    Id = "component:" + kv.Key,
                    Label = "Junk: " + kv.Key,
                    Count = kv.Value
                });
            }

            catalog.Categories = cats.OrderBy(c => c.Label, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
