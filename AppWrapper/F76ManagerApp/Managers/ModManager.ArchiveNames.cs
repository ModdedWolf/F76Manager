namespace F76ManagerApp.Managers;

public partial class ModManager
{
    /// <summary>
    /// Gives every archive the game cannot load by name a safe file name and keeps its old name as the display
    /// name. Returns the mod keys that changed so presets and profiles can follow.
    /// </summary>
    public List<(string From, string To)> RepairUnsafeArchiveNames()
    {
        var renamedKeys = new List<(string From, string To)>();
        try
        {
            var dataRenames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var bundleRenames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var modFolders = new List<string> { GetActiveDataPath() };
            if (!string.IsNullOrWhiteSpace(AppPaths.DisabledModsPath))
            {
                modFolders.Add(AppPaths.DisabledModsPath);
                string disabledLoose = Path.Combine(AppPaths.DisabledModsPath, "Loose");
                if (Directory.Exists(disabledLoose)) modFolders.AddRange(Directory.GetDirectories(disabledLoose));
            }
            MoveToSafeArchiveNames(modFolders, dataRenames);
            MoveToSafeArchiveNames(AppPaths.CreationBundleDirectories(), bundleRenames);
            if (dataRenames.Count == 0 && bundleRenames.Count == 0) return renamedKeys;

            var metadata = LoadMetadata();
            ApplyArchiveRenames(metadata, dataRenames, bundleRenames);
            foreach (var (oldFile, newFile) in dataRenames)
                EnsureRenamedArchiveEntry(metadata, File.Exists(Path.Combine(AppPaths.DisabledModsPath ?? "", newFile))
                    ? $"Disabled/{newFile}"
                    : newFile, oldFile);

            string otherPath = AppPaths.IsXbox ? "" : AppPaths.GetModsMetadataFile(!AppPaths.IsPts);
            var other = bundleRenames.Count > 0 && File.Exists(otherPath) ? ReadMetadataFile(otherPath) : null;
            if (other != null)
            {
                ApplyArchiveRenames(other, new Dictionary<string, string>(), bundleRenames);
                WriteMetadataFile(otherPath, other);
            }
            foreach (var (oldFile, newFile) in bundleRenames)
            {
                if (ShouldListCreation(metadata, other, $"Bundles/{newFile}"))
                    EnsureRenamedArchiveEntry(metadata, $"Bundles/{newFile}", oldFile);
            }

            SaveMetadata(metadata);
            InvalidateModsListCache();

            renamedKeys.AddRange(dataRenames.Select(r => (r.Key, r.Value)));
            renamedKeys.AddRange(bundleRenames.Select(r => ($"Bundles/{r.Key}", $"Bundles/{r.Value}")));
            SyncArchiveListToCustomIni();
        }
        catch (Exception ex)
        {
            _logger($"[MODS] Repairing archive names failed: {ex.Message}");
        }
        return renamedKeys;
    }

    private void MoveToSafeArchiveNames(IEnumerable<string> folders, Dictionary<string, string> renames)
    {
        var groups = folders
            .Where(dir => !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(dir => Directory.GetFiles(dir, "*.ba2"))
            .Where(path => !ArchiveNaming.IsSafe(Path.GetFileName(path)))
            .GroupBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            string safeFile = ArchiveNaming.ToSafeFileName(group.Key);
            string newFile = safeFile;
            for (int i = 2; group.Any(path => File.Exists(Path.Combine(Path.GetDirectoryName(path)!, newFile))); i++)
                newFile = $"{Path.GetFileNameWithoutExtension(safeFile)}_{i}.ba2";
            var moved = new List<(string From, string To)>();
            try
            {
                foreach (string path in group)
                {
                    string target = Path.Combine(Path.GetDirectoryName(path)!, newFile);
                    File.Move(path, target);
                    moved.Add((path, target));
                }
                renames[group.Key] = newFile;
                _logger($"[MODS] The game cannot load '{group.Key}' by that name; stored it as '{newFile}' and kept the old name in the list.");
            }
            catch (Exception ex)
            {
                _logger($"[MODS] Could not give '{group.Key}' a name the game can load: {ex.Message}");
                foreach (var (from, to) in moved)
                {
                    try { File.Move(to, from); }
                    catch (Exception undoEx) { _logger($"[MODS] Could not restore '{from}': {undoEx.Message}"); }
                }
            }
        }
    }

    internal static void ApplyArchiveRenames(
        Dictionary<string, ModMetadata> metadata,
        IReadOnlyDictionary<string, string> dataRenames,
        IReadOnlyDictionary<string, string> bundleRenames)
    {
        string Map(string raw, bool isCreation)
        {
            string key = NormalizeMetadataKey(raw);
            string file = Path.GetFileName(key);
            var renames = isCreation ? bundleRenames : dataRenames;
            return renames.TryGetValue(file, out var renamed)
                ? key.Substring(0, key.Length - file.Length) + renamed
                : raw;
        }

        foreach (string key in metadata.Keys.ToList())
        {
            var meta = metadata[key];
            if (meta == null) continue;
            bool isCreation = NormalizeMetadataKey(key).StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase);

            if (meta.Files != null)
                meta.Files = meta.Files
                    .Select(f => Map(f ?? "", isCreation || NormalizeMetadataKey(f ?? "").StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase)))
                    .ToList();

            string newKey = Map(key, isCreation);
            if (string.Equals(newKey, key, StringComparison.Ordinal)) continue;
            if (string.IsNullOrWhiteSpace(meta.Name) || meta.Name == "Unknown Mod")
                meta.Name = Path.GetFileNameWithoutExtension(key);
            metadata.Remove(key);
            metadata[newKey] = meta;
        }
    }

    /// <summary>True when the archive already sits in one of the manager's own mod folders.</summary>
    private static bool IsStoredModArchive(string path)
    {
        string folder = Path.GetFullPath(Path.GetDirectoryName(Path.GetFullPath(path)) ?? "");
        return new[] { AppPaths.DataPath, AppPaths.ManagedStagingDataPath, AppPaths.DisabledModsPath }
            .Concat(AppPaths.CreationBundleDirectories())
            .Any(dir => !string.IsNullOrWhiteSpace(dir) &&
                        string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
    }

    private void EnsureRenamedArchiveEntry(Dictionary<string, ModMetadata> metadata, string key, string oldFile)
    {
        if (MetadataReferencesCreationFile(metadata, key)) return;
        bool isCreation = key.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase);
        metadata[key] = new ModMetadata
        {
            Name = Path.GetFileNameWithoutExtension(oldFile),
            Files = new List<string> { key },
            IsBundle = isCreation,
            IsEnabled = !isCreation && !key.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
        };
    }

    /// <summary>Changes only the name shown in the list; the archive keeps its file name.</summary>
    private void SetArchiveDisplayName(Dictionary<string, ModMetadata> metadata, string key, string displayName, string details)
    {
        if (!metadata.TryGetValue(key, out var meta) || meta == null)
        {
            bool isCreation = key.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase);
            meta = new ModMetadata
            {
                Files = new List<string> { key },
                IsBundle = isCreation,
                IsEnabled = !isCreation && !key.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
            };
            metadata[key] = meta;
        }
        meta.Name = displayName;
        meta.Details = details ?? "";
        SaveMetadata(metadata);
        _logger($"[MODS] Renamed {key} to '{displayName}' in the list; the file keeps its name.");
        _statusReporter("success", $"Renamed to {displayName}");
    }
}
