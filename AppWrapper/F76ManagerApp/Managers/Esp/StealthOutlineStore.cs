using System;
using System.IO;
using System.Text.Json;

namespace F76ManagerApp.Managers.Esp
{
    public sealed class StealthOutlineSettings
    {
        public string? SourcePath { get; set; }
        public string Name { get; set; } = "StealthOutline";
        public string Color { get; set; } = "#FF0000";
        public float Intensity { get; set; } = 1f;

        public StealthOutlineSettings Clone() => new()
        {
            SourcePath = SourcePath,
            Name = Name,
            Color = Color,
            Intensity = Intensity
        };
    }

    /// <summary>
    /// Stores each stealth outline's own color and intensity under
    /// <c>Settings/esp/stealth/&lt;bundle stem&gt;.json</c> (e.g. ESP_StealthOutline1.json), so it
    /// can be reopened and rebuilt without importing the source BA2 again.
    /// <c>Settings/esp/stealth.json</c> keeps the last-used values and the source BA2 path.
    /// </summary>
    public static class StealthOutlineStore
    {
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        public static string GlobalPath => Path.Combine(AppPaths.SettingsFolder, "esp", "stealth.json");
        public static string FolderPath => Path.Combine(AppPaths.SettingsFolder, "esp", "stealth");

        /// <summary>Bundle file stem for an outline name, e.g. "StealthOutline1" → "ESP_StealthOutline1".</summary>
        public static string StemForName(string name) =>
            Path.GetFileNameWithoutExtension(EspBuilder.MakeEspFileName(name));

        /// <summary>Bundle path or metadata key (e.g. "Bundles/ESP_StealthOutline1.ba2") → "ESP_StealthOutline1".</summary>
        public static string StemForBundle(string bundlePathOrKey) =>
            Path.GetFileNameWithoutExtension((bundlePathOrKey ?? "").Replace('\\', '/').Split('/')[^1]);

        public static string PathForStem(string stem) => Path.Combine(FolderPath, stem + ".json");

        public static StealthOutlineSettings LoadGlobal() => Read(GlobalPath) ?? new StealthOutlineSettings();

        public static void SaveGlobal(StealthOutlineSettings settings) => Write(GlobalPath, settings);

        /// <summary>Per-outline settings, or null when this outline has never been saved on its own.</summary>
        public static StealthOutlineSettings? LoadForStem(string stem) =>
            string.IsNullOrWhiteSpace(stem) ? null : Read(PathForStem(stem));

        /// <summary>
        /// Settings for a built outline. Older outlines have no file of their own: they fall back
        /// to the last-used global values (which is what they were built with when only one existed).
        /// </summary>
        public static StealthOutlineSettings LoadForBundle(string bundlePathOrKey, string? displayName = null)
        {
            string stem = StemForBundle(bundlePathOrKey);
            var own = LoadForStem(stem);
            var global = LoadGlobal();
            if (own != null)
            {
                if (string.IsNullOrWhiteSpace(own.SourcePath)) own.SourcePath = global.SourcePath;
                return own;
            }

            var seeded = global.Clone();
            seeded.Name = !string.IsNullOrWhiteSpace(displayName)
                ? displayName!
                : (stem.StartsWith("ESP_", StringComparison.OrdinalIgnoreCase) ? stem.Substring(4) : stem);
            return seeded;
        }

        public static void Save(StealthOutlineSettings settings)
        {
            Write(PathForStem(StemForName(settings.Name)), settings);
        }

        public static void DeleteForBundle(string bundlePathOrKey)
        {
            try
            {
                string p = PathForStem(StemForBundle(bundlePathOrKey));
                if (File.Exists(p)) File.Delete(p);
            }
            catch { /* best effort */ }
        }

        private static StealthOutlineSettings? Read(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                return JsonSerializer.Deserialize<StealthOutlineSettings>(File.ReadAllText(path), JsonOpts);
            }
            catch
            {
                return null;
            }
        }

        private static void Write(string path, StealthOutlineSettings settings)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOpts));
        }
    }
}
