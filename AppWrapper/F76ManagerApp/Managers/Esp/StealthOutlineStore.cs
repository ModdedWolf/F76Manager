using System;
using System.IO;
using System.Text.Json;

namespace F76ManagerApp.Managers.Esp
{
    public sealed class StealthOutlineSettings
    {
        public string Name { get; set; } = "StealthOutline";
        public string Color { get; set; } = "#FF0000";
        public float Intensity { get; set; } = 1f;
        public bool Outline { get; set; } = true;
        public int OutlineWidth { get; set; } = 7;
        public string Pattern { get; set; } = StealthPatterns.Solid;

        public StealthOutlineSettings Clone() => new()
        {
            Name = Name,
            Color = Color,
            Intensity = Intensity,
            Outline = Outline,
            OutlineWidth = OutlineWidth,
            Pattern = Pattern
        };
    }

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

        public static string StemForName(string name) =>
            Path.GetFileNameWithoutExtension(EspBuilder.MakeEspFileName(name));

        public static string StemForBundle(string bundlePathOrKey) =>
            Path.GetFileNameWithoutExtension((bundlePathOrKey ?? "").Replace('\\', '/').Split('/')[^1]);

        public static string PathForStem(string stem) => Path.Combine(FolderPath, stem + ".json");

        public static StealthOutlineSettings LoadGlobal() => Read(GlobalPath) ?? new StealthOutlineSettings();

        public static void SaveGlobal(StealthOutlineSettings settings) => Write(GlobalPath, settings);

        public static StealthOutlineSettings? LoadForStem(string stem) =>
            string.IsNullOrWhiteSpace(stem) ? null : Read(PathForStem(stem));

        public static StealthOutlineSettings LoadForBundle(string bundlePathOrKey, string? displayName = null)
        {
            string stem = StemForBundle(bundlePathOrKey);
            var own = LoadForStem(stem);
            var global = LoadGlobal();
            if (own != null) return own;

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
            catch { }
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
