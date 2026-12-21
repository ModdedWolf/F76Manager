using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace F76ManagerApp.Managers
{
    /// <summary>
    /// Indexes Fallout 76's built-in animation BA2 archives into beginner-friendly actors and categories,
    /// and packs custom/replaced animations into ready-to-use Fallout 76 .ba2 mods.
    /// </summary>
    public static class AnimationStudioService
    {
        public sealed class AnimationEntry
        {
            public string Archive { get; init; } = "";
            public string Path { get; init; } = "";
            public string ActorId { get; init; } = "";
            public string ActorLabel { get; init; } = "";
            public string Name { get; init; } = "";
            public string FriendlyName { get; init; } = "";
            public string Category { get; init; } = "";
        }

        public sealed class ActorSummary
        {
            public string Id { get; init; } = "";
            public string Label { get; init; } = "";
            public int Count { get; init; }
        }

        public sealed class Catalog
        {
            public string DataPath { get; init; } = "";
            public List<ActorSummary> Actors { get; init; } = new List<ActorSummary>();
            public List<AnimationEntry> Entries { get; init; } = new List<AnimationEntry>();
        }

        private static readonly object CacheGate = new object();
        private static string _cachedDataPath = "";
        private static Catalog _cachedCatalog;

        private static readonly Dictionary<string, string> FriendlyActorNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["character"] = "Player & Humans",
            ["powerarmor"] = "Power Armor",
            ["deathclawpet"] = "Deathclaw (Camp Pet)",
            ["deathclaw"] = "Deathclaw",
            ["supermutant"] = "Super Mutant",
            ["supermutantbehemoth"] = "Super Mutant Behemoth",
            ["feralghoul"] = "Feral Ghoul",
            ["scorched"] = "Scorched",
            ["scorchbeast"] = "Scorchbeast",
            ["dogmeat"] = "Dog (Companion)",
            ["viciousdog"] = "Dog / Hound",
            ["mutant hound"] = "Mutant Hound",
            ["mutanthound"] = "Mutant Hound",
            ["cat"] = "Cat",
            ["brahmin"] = "Brahmin",
            ["radstag"] = "Radstag",
            ["yaoguai"] = "Yao Guai",
            ["mirelurk"] = "Mirelurk",
            ["mirelurkking"] = "Mirelurk King",
            ["mirelurkqueen"] = "Mirelurk Queen",
            ["protectron"] = "Protectron",
            ["assaultron"] = "Assaultron",
            ["handy"] = "Mr. Handy / Gutsy",
            ["sentrybot"] = "Sentry Bot",
            ["eyebot"] = "Eyebot",
            ["libertyprime"] = "Liberty Prime",
            ["molerat"] = "Mole Rat",
            ["radscorpion"] = "Radscorpion",
            ["bloatfly"] = "Bloatfly",
            ["bloodbug"] = "Bloodbug",
            ["stingwing"] = "Stingwing",
            ["radroach"] = "Radroach",
            ["mothman"] = "Mothman",
            ["wendigo"] = "Wendigo",
            ["graftonmonster"] = "Grafton Monster",
            ["snallygaster"] = "Snallygaster",
            ["megaSloth"] = "Mega Sloth",
            ["sheepsquatch"] = "Sheepsquatch",
            ["gulper"] = "Gulper",
            ["angler"] = "Angler",
            ["fogcrawler"] = "Fog Crawler",
            ["hermitcrab"] = "Hermit Crab",
            ["wolf"] = "Wolf",
            ["fox"] = "Fox",
            ["opossum"] = "Opossum",
            ["rabbit"] = "Rabbit",
            ["squirrel"] = "Squirrel",
            ["chicken"] = "Chicken",
            ["frog"] = "Frog",
            ["alien"] = "Alien",
            ["floater"] = "Floater",
            ["turret"] = "Turret",
            ["vertibird"] = "Vertibird",
            ["robot"] = "Mr. Handy / Gutsy",
            ["createabot"] = "Protectron / Assaultron / Sentry Bot / Robobrain",
            ["handycreateabot"] = "Mr. Handy (Custom Robot)",
            ["robotdog"] = "Robot Dog",
            ["redrocketrobot"] = "Red Rocket Robot",
            ["supermutant_rustking"] = "Super Mutant (Rust King)",
            ["supermutantshield"] = "Super Mutant (Shield)",
            ["hermit"] = "Hermit Crab",
            ["cavecricket"] = "Cave Cricket",
            ["radchicken"] = "Rad Chicken",
            ["radrabbit"] = "Rad Rabbit",
            ["bloodworm"] = "Bloodworm",
            ["zetandrone"] = "Zetan Drone",
            ["antiairturret"] = "Anti-Air Turret"
        };

        public static Catalog GetCatalog(Action<string> logger = null, bool forceRefresh = false)
        {
            string dataPath = AppPaths.DataPath ?? "";
            lock (CacheGate)
            {
                if (!forceRefresh && _cachedCatalog != null &&
                    string.Equals(_cachedDataPath, dataPath, StringComparison.OrdinalIgnoreCase))
                {
                    return _cachedCatalog;
                }
            }

            var entries = new List<AnimationEntry>();
            if (!string.IsNullOrWhiteSpace(dataPath) && Directory.Exists(dataPath))
            {
                var archives = new List<string>();
                string mainAnim = Path.Combine(dataPath, "SeventySix - Animations.ba2");
                if (File.Exists(mainAnim)) archives.Add(mainAnim);

                foreach (string file in Directory.GetFiles(dataPath, "*Animation*.ba2", SearchOption.TopDirectoryOnly))
                {
                    if (!archives.Contains(file, StringComparer.OrdinalIgnoreCase))
                        archives.Add(file);
                }

                var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string archive in archives)
                {
                    try
                    {
                        var listed = BA2Utility.ListEntries(archive, logger);
                        foreach (var item in listed.Entries)
                        {
                            string p = (item.Path ?? "").Replace('\\', '/').TrimStart('/');
                            if (!IsPlayableAnimationPath(p)) continue;
                            if (!seenPaths.Add(p)) continue;

                            string actorId = ExtractActorId(p);
                            if (string.IsNullOrEmpty(actorId)) continue;

                            string fileName = Path.GetFileName(p);
                            entries.Add(new AnimationEntry
                            {
                                Archive = archive,
                                Path = p,
                                ActorId = actorId,
                                ActorLabel = FormatActorLabel(actorId),
                                Name = fileName,
                                FriendlyName = FormatFriendlyName(fileName),
                                Category = ClassifyCategory(p)
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        logger?.Invoke($"[ANIM] Could not index '{archive}': {ex.Message}");
                    }
                }
            }

            // Sort actors with Player & popular creatures first, then alphabetically
            var actorCounts = entries
                .GroupBy(e => e.ActorId, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ActorSummary
                {
                    Id = g.Key.ToLowerInvariant(),
                    Label = FormatActorLabel(g.Key),
                    Count = g.Count()
                })
                .OrderBy(a => ActorSortRank(a.Id))
                .ThenBy(a => a.Label, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var catalog = new Catalog
            {
                DataPath = dataPath,
                Actors = actorCounts,
                Entries = entries
            };

            lock (CacheGate)
            {
                _cachedDataPath = dataPath;
                _cachedCatalog = catalog;
            }
            return catalog;
        }

        public static bool IsPlayableAnimationPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string lower = path.Replace('\\', '/').ToLowerInvariant();
            if (!lower.EndsWith(".hkx", StringComparison.Ordinal)) return false;
            if (!lower.Contains("/animations/", StringComparison.Ordinal)) return false;
            if (lower.Contains("/behaviors/", StringComparison.Ordinal)) return false;
            if (lower.Contains("/characterassets/", StringComparison.Ordinal)) return false;
            if (lower.Contains("/character assets/", StringComparison.Ordinal)) return false;
            string file = Path.GetFileName(lower);
            if (file.StartsWith("skeleton", StringComparison.Ordinal)) return false;
            if (file.Contains("behavior", StringComparison.Ordinal)) return false;
            if (file.Contains("project", StringComparison.Ordinal)) return false;
            return true;
        }

        public static string ExtractActorId(string path)
        {
            string lower = (path ?? "").Replace('\\', '/').ToLowerInvariant();
            const string marker = "meshes/actors/";
            int at = lower.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return "";
            string[] seg = lower.Substring(at + marker.Length).Split('/');
            if (seg.Length < 2 || seg[0].Length == 0) return "";
            // DLC and ATX folders bundle many creatures (dlc03/angler, atx/robotdog): list them by creature.
            bool group = seg[0] == "atx" || (seg[0].Length > 3 && seg[0].StartsWith("dlc", StringComparison.Ordinal) && seg[0].Substring(3).All(char.IsDigit));
            if (group && seg.Length > 2 && seg[1] != "animations" && seg[1] != "characterassets") return seg[1];
            return seg[0];
        }

        public static string FormatActorLabel(string actorId)
        {
            if (string.IsNullOrWhiteSpace(actorId)) return "Other";
            if (FriendlyActorNames.TryGetValue(actorId, out string nice)) return nice;
            return SplitCamelAndUnderscores(actorId);
        }

        public static string FormatFriendlyName(string fileName)
        {
            string stem = Path.GetFileNameWithoutExtension(fileName ?? "");
            if (string.IsNullOrEmpty(stem)) return fileName ?? "";
            return SplitCamelAndUnderscores(stem);
        }

        public static string ClassifyCategory(string path)
        {
            string lower = (path ?? "").Replace('\\', '/').ToLowerInvariant();
            if (lower.Contains("emote") || lower.Contains("dance") || lower.Contains("wave") || lower.Contains("cheer") || lower.Contains("taunt"))
                return "emote";
            if (lower.Contains("reload") || lower.Contains("equip") || lower.Contains("unequip") || lower.Contains("fire") || lower.Contains("shoot") || lower.Contains("aim") || lower.Contains("attack") || lower.Contains("melee") || lower.Contains("bash") || lower.Contains("grenade") || lower.Contains("combat"))
                return "combat";
            if (lower.Contains("walk") || lower.Contains("run") || lower.Contains("sprint") || lower.Contains("jump") || lower.Contains("sneak") || lower.Contains("swim") || lower.Contains("turn") || lower.Contains("locomotion") || lower.Contains("mt_"))
                return "movement";
            if (lower.Contains("chair") || lower.Contains("sit") || lower.Contains("sleep") || lower.Contains("bed") || lower.Contains("workbench") || lower.Contains("terminal") || lower.Contains("furniture") || lower.Contains("craft") || lower.Contains("instrument"))
                return "furniture";
            if (lower.Contains("idle") || lower.Contains("flavor") || lower.Contains("dialogue") || lower.Contains("pose") || lower.Contains("stand"))
                return "idle";
            return "other";
        }

        private static int ActorSortRank(string actorId) => actorId switch
        {
            "character" => 0,
            "powerarmor" => 1,
            "deathclawpet" => 2,
            "deathclaw" => 3,
            "supermutant" => 4,
            "feralghoul" => 5,
            "scorched" => 6,
            "dogmeat" => 7,
            "cat" => 8,
            _ => 50
        };

        private static string SplitCamelAndUnderscores(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var sb = new StringBuilder(raw.Length + 8);
            char prev = '\0';
            foreach (char c in raw)
            {
                if (c == '_' || c == '-')
                {
                    if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
                    prev = ' ';
                    continue;
                }
                if (sb.Length > 0 && char.IsUpper(c) && char.IsLower(prev))
                    sb.Append(' ');
                else if (sb.Length > 0 && char.IsDigit(c) && char.IsLetter(prev))
                    sb.Append(' ');
                sb.Append(c);
                prev = c;
            }
            string spaced = sb.ToString().Trim();
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(spaced.ToLowerInvariant());
        }

        /// <summary>
        /// Packs a single .hkx animation (at its exact game internal path) into a valid Fallout 76 General .ba2 mod.
        /// </summary>
        public static string BuildStandaloneBa2(
            byte[] hkxBytes,
            string internalPath,
            string modDisplayName,
            string outputDirectory,
            Action<string> logger = null)
        {
            if (hkxBytes == null || hkxBytes.Length < 64)
                throw new InvalidDataException("Encoded HKX data is empty.");

            string normalized = (internalPath ?? "").Replace('\\', '/').Trim().TrimStart('/');
            if (string.IsNullOrWhiteSpace(normalized))
                throw new InvalidDataException("Target animation path is missing.");

            string safeStem = MakeSafeModStem(modDisplayName);
            string fileName = safeStem.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) ? safeStem : safeStem + ".ba2";
            Directory.CreateDirectory(outputDirectory);
            string destPath = Path.Combine(outputDirectory, fileName);

            string tempWork = Path.Combine(Path.GetTempPath(), "f76_anim_pack_" + Guid.NewGuid().ToString("N")[..10]);
            try
            {
                string fileOut = Path.Combine(tempWork, normalized.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(fileOut)!);
                File.WriteAllBytes(fileOut, hkxBytes);

                BA2Utility.Pack(tempWork, destPath, logger, type: "GNRL", compression: "None");
                if (!File.Exists(destPath))
                    throw new IOException("BA2 packing completed without creating the output archive.");
                return destPath;
            }
            finally
            {
                try { if (Directory.Exists(tempWork)) Directory.Delete(tempWork, recursive: true); } catch { }
            }
        }

        public static string MakeSafeModStem(string name)
        {
            string raw = (name ?? "").Trim();
            if (raw.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase))
                raw = raw[..^4];
            var sb = new StringBuilder();
            foreach (char c in raw)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == ' ')
                    sb.Append(c);
            }
            string cleaned = sb.ToString().Trim();
            while (cleaned.Contains("  ", StringComparison.Ordinal))
                cleaned = cleaned.Replace("  ", " ", StringComparison.Ordinal);
            return string.IsNullOrWhiteSpace(cleaned) ? "CustomAnimation" : cleaned;
        }
    }
}
