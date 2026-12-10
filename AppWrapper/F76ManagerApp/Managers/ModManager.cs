using System.Diagnostics;
using System.Text.Json;
using F76ManagerApp.Managers.Esp;
using Microsoft.Win32;

namespace F76ManagerApp.Managers;

public partial class ModManager
{
    private GameConfigManager _configManager;
    private Action<string> _logger;
    private Action<string, string> _statusReporter;
    private Action<string, string, string?, object[]?>? _keyedStatus;

    public string ArchiveKeyPreference { get; set; } = "auto";
    public bool VirtualModMode { get; set; } = false;
    public bool IgnoreArchiveIniFiles { get; set; } = false;

    public string SevenZipPath { get; set; } = "";

    public string RarExtractorPath { get; set; } = "";

    private static string ConfigMergeBackupRoot =>
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Backups", "ConfigMerges");

    public sealed class ModListItem
    {
        public string originalName { get; set; } = "";
        public string name { get; set; } = "";
        public string author { get; set; } = "";
        public string version { get; set; } = "";
        public string details { get; set; } = "";
        public string status { get; set; } = "";
        public string type { get; set; } = "";
        public bool isBundle { get; set; }
        public bool isLoose { get; set; }
        public int loadOrder { get; set; }
        public string url { get; set; } = "";
        public long? nexusModId { get; set; }
        public long? nexusFileId { get; set; }
        public string nexusFileVersion { get; set; } = "";
        public long? nexusFileUploaded { get; set; }
        public List<string> files { get; set; } = new();
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? bundlePartners { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public bool? hasUpdate { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public bool? isUnverifiedLink { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public long? latestFileId { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? latestVersion { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? latestFileName { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public long? latestUploaded { get; set; }
    }

    private readonly object _modsListCacheLock = new();
    private List<ModListItem>? _modsListCache;
    private string? _modsListCacheKey;

    public bool LastImportReportedIssue { get; private set; }

    private string GetActiveDataPath() => VirtualModMode ? AppPaths.ManagedStagingDataPath : AppPaths.DataPath;
    private string GetActiveStringsPath() => VirtualModMode ? AppPaths.ManagedStagingStringsPath : AppPaths.StringsPath;

    private void EnsureActiveDataFolders()
    {
        string dataPath = GetActiveDataPath();
        string stringsPath = GetActiveStringsPath();
        if (!string.IsNullOrEmpty(dataPath) && !Directory.Exists(dataPath)) Directory.CreateDirectory(dataPath);
        if (!string.IsNullOrEmpty(stringsPath) && !Directory.Exists(stringsPath)) Directory.CreateDirectory(stringsPath);
        if (VirtualModMode && !string.IsNullOrEmpty(AppPaths.ManagedStagingGameRootPath) && !Directory.Exists(AppPaths.ManagedStagingGameRootPath))
            Directory.CreateDirectory(AppPaths.ManagedStagingGameRootPath);
    }

    private static readonly string[] GameRootInjectorBaseNames = { "dxgi.dll", "d3d11.dll" };

    internal static bool IsGameRootInjectorName(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return false;
        return GameRootInjectorBaseNames.Contains(Path.GetFileName(fileName), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True for a game-root DLL mod row key: <c>GameRoot/x.dll</c> or <c>Disabled/GameRoot/x.dll</c>
    /// with any DLL name (dxgi.dll / d3d11.dll injectors included).
    /// </summary>
    internal static bool IsGameRootModListPath(string? path)
    {
        string n = (path ?? "").Replace("\\", "/").Trim().TrimStart('/');
        if (n.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
            n = n.Substring("Disabled/".Length);
        if (!n.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase)) return false;
        string rest = n.Substring("GameRoot/".Length);
        return !string.IsNullOrWhiteSpace(rest) &&
               !rest.Contains('/') &&
               Path.GetExtension(rest).Equals(".dll", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True for any file entry that lives beside Fallout76.exe (DLL or companion config).</summary>
    internal static bool IsGameRootListEntry(string? path)
    {
        string n = (path ?? "").Replace("\\", "/").Trim().TrimStart('/');
        return n.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase) ||
               n.StartsWith("Disabled/GameRoot/", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetGameRootEntryFileName(string? entry) =>
        Path.GetFileName((entry ?? "").Replace("\\", "/"));

    /// <summary>
    /// Where a disabled game-root file is kept. dxgi.dll / d3d11.dll keep their original
    /// flat Disabled Mods location; everything else goes under Disabled Mods\GameRoot so
    /// names cannot clash with Data mods and companion configs are not listed as config mods.
    /// </summary>
    internal static string GetDisabledGameRootFilePath(string? fileName)
    {
        string fn = Path.GetFileName(fileName ?? "");
        if (IsGameRootInjectorName(fn))
            return Path.Combine(AppPaths.DisabledModsPath, fn);
        return Path.Combine(AppPaths.DisabledModsPath, "GameRoot", fn);
    }

    private string GetEnabledGameRootDir() =>
        VirtualModMode ? AppPaths.ManagedStagingGameRootPath : AppPaths.GameInstallRoot;

    /// <summary>File names (primary first) that belong to a game-root DLL mod.</summary>
    private static List<string> GetGameRootModFileNames(ModMetadata? meta, string? primaryName)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string primary = Path.GetFileName(primaryName ?? "");
        if (!string.IsNullOrWhiteSpace(primary) && seen.Add(primary)) names.Add(primary);
        if (meta?.Files != null)
        {
            foreach (var f in meta.Files)
            {
                if (!IsGameRootListEntry(f)) continue;
                string fn = GetGameRootEntryFileName(f);
                if (!string.IsNullOrWhiteSpace(fn) && seen.Add(fn)) names.Add(fn);
            }
        }
        return names;
    }

    private static bool IsTrackedGameRootFile(Dictionary<string, ModMetadata> metadata, string fileName)
    {
        string fn = Path.GetFileName(fileName ?? "");
        if (string.IsNullOrWhiteSpace(fn)) return false;
        foreach (var kvp in metadata)
        {
            if (IsGameRootListEntry(kvp.Key) &&
                string.Equals(GetGameRootEntryFileName(kvp.Key), fn, StringComparison.OrdinalIgnoreCase))
                return true;
            if (kvp.Value?.Files == null) continue;
            foreach (var f in kvp.Value.Files)
            {
                if (IsGameRootListEntry(f) &&
                    string.Equals(GetGameRootEntryFileName(f), fn, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// File names that metadata tracks as game-root files (DLLs and companions).
    /// With <paramref name="enabledOnly"/>, only enabled mods (key <c>GameRoot/x.dll</c>) count.
    /// </summary>
    private static HashSet<string> CollectTrackedGameRootFileNames(
        Dictionary<string, ModMetadata>? metadata,
        bool enabledOnly = false)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (metadata == null) return names;

        bool Matches(string? entry) => enabledOnly
            ? (entry ?? "").Replace("\\", "/").TrimStart('/').StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase)
            : IsGameRootListEntry(entry);

        foreach (var kvp in metadata)
        {
            if (!Matches(kvp.Key))
            {
                if (enabledOnly) continue;
            }
            else
            {
                string fn = GetGameRootEntryFileName(kvp.Key);
                if (!string.IsNullOrWhiteSpace(fn)) names.Add(fn);
            }
            if (kvp.Value?.Files == null) continue;
            foreach (var f in kvp.Value.Files)
            {
                if (!Matches(f)) continue;
                string fn = GetGameRootEntryFileName(f);
                if (!string.IsNullOrWhiteSpace(fn)) names.Add(fn);
            }
        }
        return names;
    }

    private IEnumerable<string> DiscoverGameRootInjectorListPaths(Dictionary<string, ModMetadata>? metadata = null)
    {
        string installRoot = AppPaths.GameInstallRoot;
        string stagingRoot = AppPaths.ManagedStagingGameRootPath;
        foreach (string name in GameRootInjectorBaseNames)
        {
            string pathInstall = string.IsNullOrEmpty(installRoot) ? "" : Path.Combine(installRoot, name);
            string pathDisabled = Path.Combine(AppPaths.DisabledModsPath, name);
            string pathStaging = Path.Combine(stagingRoot, name);

            bool onInstall = !string.IsNullOrEmpty(pathInstall) && File.Exists(pathInstall);
            bool onDisabled = File.Exists(pathDisabled);
            bool onStaging = VirtualModMode && File.Exists(pathStaging);

            if (onInstall && (onDisabled || onStaging))
                _logger($"[WARN] Injector {name} exists in multiple locations; preferring game install folder.");

            if (onInstall)
            {
                yield return $"GameRoot/{name}";
                continue;
            }

            if (VirtualModMode && onStaging)
            {
                yield return $"GameRoot/{name}";
                continue;
            }

            if (onDisabled)
                yield return $"Disabled/GameRoot/{name}";
        }

        if (metadata == null) yield break;

        // Any other game-root DLL mod is discovered through its metadata entry.
        var seen = new HashSet<string>(GameRootInjectorBaseNames, StringComparer.OrdinalIgnoreCase);
        foreach (string key in metadata.Keys.ToList())
        {
            if (!IsGameRootModListPath(key)) continue;
            string name = GetGameRootEntryFileName(key);
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) continue;

            bool onInstall = !string.IsNullOrEmpty(installRoot) && File.Exists(Path.Combine(installRoot, name));
            bool onStaging = VirtualModMode && File.Exists(Path.Combine(stagingRoot, name));
            bool onDisabled = File.Exists(GetDisabledGameRootFilePath(name));

            if (onInstall || onStaging)
                yield return $"GameRoot/{name}";
            else if (onDisabled)
                yield return $"Disabled/GameRoot/{name}";
        }
    }

    /// <summary>
    /// Moves every file of a game-root DLL mod (the DLL plus companion files listed in
    /// <paramref name="meta"/>) between the game folder (or managed staging GameRoot) and Disabled Mods.
    /// </summary>
    private bool TryMoveGameRootMod(ModMetadata? meta, string primaryName, bool enable, out string error)
    {
        error = string.Empty;
        try
        {
            string primary = Path.GetFileName(primaryName ?? "");
            if (!Path.GetExtension(primary).Equals(".dll", StringComparison.OrdinalIgnoreCase))
            {
                error = "Not a game-root DLL mod.";
                return false;
            }

            string enabledDir = GetEnabledGameRootDir();
            if (string.IsNullOrEmpty(enabledDir))
            {
                error = "Game install path is not configured.";
                return false;
            }

            if (VirtualModMode && !Directory.Exists(enabledDir))
                Directory.CreateDirectory(enabledDir);

            foreach (string fn in GetGameRootModFileNames(meta, primary))
            {
                string enabledPath = Path.Combine(enabledDir, fn);
                string disabledPath = GetDisabledGameRootFilePath(fn);
                string? disabledDir = Path.GetDirectoryName(disabledPath);
                if (!string.IsNullOrEmpty(disabledDir) && !Directory.Exists(disabledDir))
                    Directory.CreateDirectory(disabledDir);

                if (enable)
                {
                    if (File.Exists(disabledPath))
                    {
                        File.Move(disabledPath, enabledPath, true);
                        _logger($"[MODS] Enabled game-root file: moved {fn} to {(VirtualModMode ? "managed staging GameRoot" : "game folder")}");
                    }
                }
                else
                {
                    if (File.Exists(enabledPath))
                    {
                        File.Move(enabledPath, disabledPath, true);
                        _logger($"[MODS] Disabled game-root file: moved {fn} to Disabled Mods");
                    }
                    if (!VirtualModMode && !string.IsNullOrEmpty(AppPaths.GameInstallRoot))
                    {
                        string livePath = Path.Combine(AppPaths.GameInstallRoot, fn);
                        if (File.Exists(livePath))
                        {
                            File.Move(livePath, disabledPath, true);
                            _logger($"[MODS] Disabled game-root file: moved {fn} from game folder to Disabled Mods");
                        }
                    }
                }
            }

            if (enable) TryDeleteEmptyDisabledGameRootFolder();
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Deletes every on-disk copy of a game-root file entry (<c>GameRoot/x</c> or <c>Disabled/GameRoot/x</c>):
    /// game folder, managed staging GameRoot and Disabled Mods. Returns true when a file was deleted.
    /// </summary>
    private bool TryDeleteGameRootModFile(string entry, string logTag)
    {
        string name = GetGameRootEntryFileName(entry);
        if (string.IsNullOrWhiteSpace(name)) return false;

        var candidates = new List<string>
        {
            GetFullPath(NormalizeMetadataKey(entry)),
            GetDisabledGameRootFilePath(name),
            Path.Combine(AppPaths.ManagedStagingGameRootPath, name)
        };
        if (!string.IsNullOrEmpty(AppPaths.GameInstallRoot))
            candidates.Add(Path.Combine(AppPaths.GameInstallRoot, name));

        bool deleted = false;
        foreach (var path in candidates.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path)) continue;
            try
            {
                File.Delete(path);
                deleted = true;
                _logger($"{logTag} Physically deleted file: {path}");
            }
            catch (Exception ex)
            {
                _logger($"[ERROR] Failed to delete {path}: {ex.Message}");
            }
        }
        return deleted;
    }

    private static void TryDeleteEmptyDisabledGameRootFolder()
    {
        try
        {
            string dir = Path.Combine(AppPaths.DisabledModsPath, "GameRoot");
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch
        {
            // Best effort only.
        }
    }

    /// <summary>
    /// Installs a game-root DLL mod: the DLL plus any companion files (configs, extra DLLs)
    /// go beside Fallout76.exe (or the managed staging GameRoot in Virtual Mod Mode).
    /// Returns the mod's metadata key, or null when nothing was installed.
    /// </summary>
    private string? InstallGameRootMod(
        string primarySourcePath,
        string primaryName,
        IReadOnlyList<(string AbsolutePath, string FileName)>? companions,
        Dictionary<string, ModMetadata> metadata,
        List<string> importedKeys,
        bool enable = true)
    {
        string fileName = Path.GetFileName(primaryName ?? "");
        if (!Path.GetExtension(fileName).Equals(".dll", StringComparison.OrdinalIgnoreCase)) return null;

        var allFiles = new List<(string AbsolutePath, string FileName)> { (primarySourcePath, fileName) };
        if (companions != null)
        {
            foreach (var (abs, name) in companions)
            {
                string fn = Path.GetFileName(name ?? "");
                if (string.IsNullOrWhiteSpace(fn) ||
                    allFiles.Any(x => string.Equals(x.FileName, fn, StringComparison.OrdinalIgnoreCase)))
                    continue;
                allFiles.Add((abs, fn));
            }
        }

        // Never overwrite a DLL that is already in the game folder but not managed by us:
        // it may be a game file or a manual install.
        string installRoot = AppPaths.GameInstallRoot;
        if (!string.IsNullOrEmpty(installRoot))
        {
            foreach (var (_, fn) in allFiles)
            {
                if (IsGameRootInjectorName(fn)) continue;
                if (!Path.GetExtension(fn).Equals(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                if (!File.Exists(Path.Combine(installRoot, fn))) continue;
                if (IsTrackedGameRootFile(metadata, fn)) continue;

                _logger($"[IMPORT] Skipped {fileName}: {fn} is already in the game folder and is not managed by F76 Manager.");
                ReportStatus(
                    "warning",
                    $"'{fn}' is already in your game folder and isn't managed by F76 Manager, so it was not replaced.",
                    "dll_conflicts_game_file",
                    new object[] { fn });
                LastImportReportedIssue = true;
                return null;
            }
        }

        string enabledDir = GetEnabledGameRootDir();
        if (enable && string.IsNullOrEmpty(enabledDir))
        {
            _logger($"[IMPORT] Game install path is not configured; {fileName} imported as disabled.");
            enable = false;
        }

        foreach (var (abs, fn) in allFiles)
        {
            string dest = enable ? Path.Combine(enabledDir, fn) : GetDisabledGameRootFilePath(fn);
            string other = enable
                ? GetDisabledGameRootFilePath(fn)
                : (string.IsNullOrEmpty(enabledDir) ? "" : Path.Combine(enabledDir, fn));

            string? destDir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                Directory.CreateDirectory(destDir);

            bool isConfig = ConfigFileMerger.IsLooseConfigExtension(Path.GetExtension(fn));
            bool otherExists = !string.IsNullOrEmpty(other) && File.Exists(other) &&
                               !string.Equals(Path.GetFullPath(other), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase);

            // Keep the user's existing settings: bring a config from the other side over before merging.
            if (isConfig && otherExists && !File.Exists(dest))
            {
                File.Move(other, dest);
                otherExists = false;
            }

            if (!string.Equals(Path.GetFullPath(abs), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
            {
                if (isConfig && File.Exists(dest))
                {
                    if (ConfigFileMerger.MergeIntoFile(dest, abs, ConfigMergeBackupRoot, out var mergeSummary, out bool mergeChanged, out string? mergeBackup))
                        _logger($"[IMPORT] Merged config {fn}: {mergeSummary}" + (mergeChanged && mergeBackup != null ? $" (backup: {mergeBackup})" : ""));
                    else
                        _logger($"[IMPORT] Config merge failed for {fn}; kept existing file.");
                }
                else
                {
                    File.Copy(abs, dest, true);
                }
            }

            if (otherExists)
            {
                try { File.Delete(other); }
                catch (Exception ex) { _logger($"[WARN] Could not remove old {fn} copy '{other}': {ex.Message}"); }
            }
        }
        if (enable) TryDeleteEmptyDisabledGameRootFolder();

        MigrateInjectorMetadataKey(metadata, fileName, enable);
        string prefix = enable ? "GameRoot/" : "Disabled/GameRoot/";
        string key = prefix + fileName;

        var files = new List<string> { key };
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fileName };
        if (metadata.TryGetValue(key, out var existingMeta) && existingMeta?.Files != null)
        {
            foreach (var f in existingMeta.Files)
            {
                if (!IsGameRootListEntry(f)) continue;
                string fn = GetGameRootEntryFileName(f);
                if (!string.IsNullOrWhiteSpace(fn) && seenNames.Add(fn)) files.Add(prefix + fn);
            }
        }
        foreach (var (_, fn) in allFiles)
        {
            if (seenNames.Add(fn)) files.Add(prefix + fn);
        }

        if (existingMeta == null)
        {
            metadata[key] = new ModMetadata
            {
                Name = Path.GetFileNameWithoutExtension(fileName),
                Files = files,
                IsEnabled = enable
            };
        }
        else
        {
            existingMeta.IsEnabled = enable;
            existingMeta.Files = files;
        }

        importedKeys.Add(key);
        string where = enable ? (VirtualModMode ? "managed staging GameRoot" : "game folder") : "Disabled Mods";
        _logger(allFiles.Count > 1
            ? $"[IMPORT] Game-root mod {fileName} (+{allFiles.Count - 1} file(s)) installed to {where}."
            : $"[IMPORT] Game-root mod {fileName} installed to {where}.");
        return key;
    }

    /// <summary>
    /// Re-keys a game-root DLL mod between <c>GameRoot/x</c> and <c>Disabled/GameRoot/x</c>,
    /// re-prefixing every game-root entry in its file list.
    /// </summary>
    private void MigrateInjectorMetadataKey(Dictionary<string, ModMetadata> metadata, string baseName, bool nowEnabled)
    {
        string enabledKey = $"GameRoot/{baseName}";
        string disabledKey = $"Disabled/GameRoot/{baseName}";
        string oldKey = nowEnabled ? disabledKey : enabledKey;
        string newKey = nowEnabled ? enabledKey : disabledKey;
        string newPrefix = nowEnabled ? "GameRoot/" : "Disabled/GameRoot/";

        List<string> Reprefix(List<string>? files)
        {
            if (files == null || files.Count == 0) return new List<string> { newKey };
            return files.Select(f => IsGameRootListEntry(f) ? newPrefix + GetGameRootEntryFileName(f) : f)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        if (metadata.TryGetValue(oldKey, out var meta) && meta != null)
        {
            metadata.Remove(oldKey);
            meta.IsEnabled = nowEnabled;
            meta.Files = Reprefix(meta.Files);
            metadata[newKey] = meta;
        }
        else if (metadata.TryGetValue(newKey, out var existing) && existing != null)
        {
            existing.IsEnabled = nowEnabled;
            existing.Files = Reprefix(existing.Files);
        }
    }

    private void MigrateDataModMetadataKey(Dictionary<string, ModMetadata> metadata, string fileNameOnly, bool nowEnabled)
    {
        string bareKey = NormalizeMetadataKey(fileNameOnly);
        if (string.IsNullOrWhiteSpace(bareKey) ||
            bareKey.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase) ||
            bareKey.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase) ||
            bareKey.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase) ||
            bareKey.StartsWith("CoreIni/", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string enabledKey = bareKey;
        string disabledKey = $"Disabled/{bareKey}";
        string oldKey = nowEnabled ? disabledKey : enabledKey;
        string newKey = nowEnabled ? enabledKey : disabledKey;

        if (metadata.TryGetValue(oldKey, out var meta) && meta != null)
        {
            metadata.Remove(oldKey);
            meta.IsEnabled = nowEnabled;
            if (meta.Files == null || meta.Files.Count == 0)
                meta.Files = new List<string> { newKey };
            else
                meta.Files = meta.Files.Select(f =>
                    string.Equals(NormalizeMetadataKey(f), oldKey, StringComparison.OrdinalIgnoreCase) ? newKey : f).ToList();

            if (metadata.TryGetValue(newKey, out var existingAtNew) && existingAtNew != null)
                metadata[newKey] = MergeMetadataEntries(meta, existingAtNew);
            else
                metadata[newKey] = meta;
        }
        else if (metadata.TryGetValue(newKey, out var existing) && existing != null)
        {
            existing.IsEnabled = nowEnabled;
        }
    }

    private static IEnumerable<string> EnumerateDataModSiblingKeys(string relativeOrFileName)
    {
        string bare = NormalizeStaticRel(relativeOrFileName ?? "");
        if (bare.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
            bare = bare.Substring("Disabled/".Length);
        if (string.IsNullOrWhiteSpace(bare)) yield break;
        yield return bare;
        yield return $"Disabled/{bare}";
        string leaf = Path.GetFileName(bare);
        if (!string.IsNullOrWhiteSpace(leaf) &&
            !string.Equals(leaf, bare, StringComparison.OrdinalIgnoreCase))
        {
            yield return leaf;
            yield return $"Disabled/{leaf}";
        }
    }

    private ModMetadata MergeMissingFieldsFromSiblings(
        Dictionary<string, ModMetadata> metadata,
        ModMetadata meta,
        string normalizedFile,
        string fileNameOnly)
    {
        if (meta == null) meta = new ModMetadata();
        bool needsNexus = !meta.NexusModId.HasValue;
        bool needsAuthor = string.IsNullOrWhiteSpace(meta.Author) || meta.Author == "Unknown";
        bool needsVersion = string.IsNullOrWhiteSpace(meta.Version) || meta.Version == "1.0";
        bool needsUrl = string.IsNullOrWhiteSpace(meta.URL);
        bool needsDetails = string.IsNullOrWhiteSpace(meta.Details);
        bool needsName = string.IsNullOrWhiteSpace(meta.Name) || meta.Name == "Unknown Mod";
        if (!needsNexus && !needsAuthor && !needsVersion && !needsUrl && !needsDetails && !needsName)
            return meta;

        var siblingKeys = new List<string>(EnumerateDataModSiblingKeys(fileNameOnly))
        {
            $"Bundles/{fileNameOnly}",
            $"Strings/{fileNameOnly}"
        };
        if (Path.GetExtension(fileNameOnly).Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            siblingKeys.Add($"GameRoot/{fileNameOnly}");
            siblingKeys.Add($"Disabled/GameRoot/{fileNameOnly}");
        }

        var ownFiles = meta.Files;
        var ownDirectories = meta.Directories;
        bool ownEnabled = meta.IsEnabled;
        bool ownBundle = meta.IsBundle;
        bool ownLoose = meta.IsLoose;
        int ownLoadOrder = meta.LoadOrder;

        string currentKey = NormalizeMetadataKey(normalizedFile);
        foreach (var sibling in siblingKeys.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(sibling, currentKey, StringComparison.OrdinalIgnoreCase)) continue;
            if (!metadata.TryGetValue(sibling, out var siblingMeta) || siblingMeta == null) continue;
            meta = MergeMetadataEntries(meta, siblingMeta);
        }

        meta.Files = ownFiles ?? new List<string>();
        meta.Directories = ownDirectories ?? new List<string>();
        meta.IsEnabled = ownEnabled;
        meta.IsBundle = ownBundle;
        meta.IsLoose = ownLoose;
        if (ownLoadOrder != UnassignedLoadOrder) meta.LoadOrder = ownLoadOrder;
        return meta;
    }

    private bool IsManagedStagingEmpty()
    {
        string stagingData = AppPaths.ManagedStagingDataPath;
        string stagingStrings = AppPaths.ManagedStagingStringsPath;

        bool hasMainMods = Directory.Exists(stagingData) && Directory.GetFiles(stagingData, "*.*", SearchOption.TopDirectoryOnly)
            .Any(f => f.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) ||
                      f.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
                      f.EndsWith(".esp", StringComparison.OrdinalIgnoreCase));

        bool hasStrings = Directory.Exists(stagingStrings) && Directory.GetFiles(stagingStrings, "*.*", SearchOption.TopDirectoryOnly)
            .Any(f => f.EndsWith(".strings", StringComparison.OrdinalIgnoreCase) ||
                      f.EndsWith(".dlstrings", StringComparison.OrdinalIgnoreCase) ||
                      f.EndsWith(".ilstrings", StringComparison.OrdinalIgnoreCase));

        string stagingGameRoot = AppPaths.ManagedStagingGameRootPath;
        bool hasGameRootInjectors = Directory.Exists(stagingGameRoot) &&
            Directory.GetFiles(stagingGameRoot, "*.*", SearchOption.TopDirectoryOnly)
                .Any();

        return !hasMainMods && !hasStrings && !hasGameRootInjectors;
    }

    private int SyncLiveLooseConfigsIntoStaging()
    {
        if (!VirtualModMode) return 0;

        string liveDataPath = AppPaths.DataPath;
        string stagingData = AppPaths.ManagedStagingDataPath;
        if (string.IsNullOrWhiteSpace(liveDataPath) || !Directory.Exists(liveDataPath) ||
            string.IsNullOrWhiteSpace(stagingData))
            return 0;

        int copied = 0;
        try
        {
            if (!Directory.Exists(stagingData))
                Directory.CreateDirectory(stagingData);

            foreach (var rel in EnumerateLooseConfigListKeys(liveDataPath))
            {
                string key = NormalizeMetadataKey(rel);
                if (string.IsNullOrWhiteSpace(key) || IsVanillaFile(key)) continue;
                if (key.StartsWith("CoreIni/", StringComparison.OrdinalIgnoreCase)) continue;

                string livePath = Path.Combine(liveDataPath, key.Replace("/", "\\"));
                if (!File.Exists(livePath)) continue;

                string disabledPath = Path.Combine(AppPaths.DisabledModsPath, key.Replace("/", "\\"));
                if (File.Exists(disabledPath)) continue;

                string stagingPath = Path.Combine(stagingData, key.Replace("/", "\\"));
                if (File.Exists(stagingPath)) continue;

                string? stagingDir = Path.GetDirectoryName(stagingPath);
                if (!string.IsNullOrEmpty(stagingDir) && !Directory.Exists(stagingDir))
                    Directory.CreateDirectory(stagingDir);

                File.Copy(livePath, stagingPath, false);
                copied++;
                _logger($"[MANAGED] Synced live loose config into staging: {key}");
            }
        }
        catch (Exception ex)
        {
            _logger($"[MANAGED] Failed to sync live loose configs into staging: {ex.Message}");
        }

        return copied;
    }

    public int EnsureManagedStagingHydrated()
    {
        if (!VirtualModMode) return 0;

        EnsureActiveDataFolders();
        LogLegacyManagedStagingPresence();

        int copied = SyncLiveLooseConfigsIntoStaging();

        if (!IsManagedStagingEmpty())
        {
            if (copied > 0)
                _logger($"[MANAGED] Synced {copied} live loose config(s) into existing staging.");
            return copied;
        }

        string liveDataPath = AppPaths.DataPath;
        string liveStringsPath = AppPaths.StringsPath;

        try
        {
            if (Directory.Exists(liveDataPath))
            {
                foreach (var file in Directory.GetFiles(liveDataPath, "*.*", SearchOption.TopDirectoryOnly))
                {
                    string fileName = Path.GetFileName(file);
                    string ext = Path.GetExtension(fileName).ToLowerInvariant();
                    bool isModFile = ext == ".ba2" || ext == ".esm" || ext == ".esp" || ext == ".ini";
                    if (!isModFile || IsVanillaFile(fileName)) continue;

                    string destination = Path.Combine(AppPaths.ManagedStagingDataPath, fileName);
                    if (!File.Exists(destination))
                    {
                        File.Copy(file, destination, true);
                        copied++;
                    }
                }
            }

            if (Directory.Exists(liveStringsPath))
            {
                foreach (var file in Directory.GetFiles(liveStringsPath, "*.*", SearchOption.TopDirectoryOnly))
                {
                    string fileName = Path.GetFileName(file);
                    if (!TryParseStringModDiskName(fileName, out _, out _)) continue;

                    string destination = Path.Combine(AppPaths.ManagedStagingStringsPath, fileName);
                    if (!File.Exists(destination))
                    {
                        File.Copy(file, destination, true);
                        copied++;
                    }
                }
            }

            string liveInstallRoot = AppPaths.GameInstallRoot;
            if (!string.IsNullOrEmpty(liveInstallRoot) && Directory.Exists(liveInstallRoot))
            {
                if (!Directory.Exists(AppPaths.ManagedStagingGameRootPath))
                    Directory.CreateDirectory(AppPaths.ManagedStagingGameRootPath);
                var gameRootNames = CollectTrackedGameRootFileNames(LoadMetadata(), enabledOnly: true);
                gameRootNames.UnionWith(GameRootInjectorBaseNames);
                foreach (string name in gameRootNames)
                {
                    string src = Path.Combine(liveInstallRoot, name);
                    string destination = Path.Combine(AppPaths.ManagedStagingGameRootPath, name);
                    if (!File.Exists(src) || File.Exists(destination)) continue;
                    File.Copy(src, destination, true);
                    copied++;
                }
            }
        }
        catch (Exception ex)
        {
            _logger($"[MANAGED] Failed to hydrate staging: {ex.Message}");
        }

        if (copied > 0)
        {
            _logger($"[MANAGED] Hydrated managed staging with {copied} existing mod files.");
        }

        return copied;
    }

    public bool IsVanillaModFile(string relativePath) => IsVanillaFile(relativePath);

    public static bool HasStealthShaderTag(ModMetadata? meta) =>
        meta != null &&
        !string.IsNullOrWhiteSpace(meta.Details) &&
        meta.Details.IndexOf(StealthShaderPatcher.CreationMarker, StringComparison.OrdinalIgnoreCase) >= 0;

    public bool IsStealthShaderCreation(string? modKey, ModMetadata? meta)
    {
        if (HasStealthShaderTag(meta)) return true;
        string file = Path.GetFileName((modKey ?? "").Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(file)) return false;
        bool maybeStealth =
            file.StartsWith("ESP_", StringComparison.OrdinalIgnoreCase) ||
            file.Contains("Stealth", StringComparison.OrdinalIgnoreCase);
        if (!maybeStealth) return false;
        string? path = ResolveCreationBundlePath(modKey ?? "");
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
        return StealthShaderPatcher.IsStealthShaderArchive(path);
    }

    public static bool IsStealthShaderCreation(ModMetadata? meta) => HasStealthShaderTag(meta);

    private static void EnsureStealthShaderTag(ModMetadata meta)
    {
        if (meta == null || HasStealthShaderTag(meta)) return;
        meta.Details = string.IsNullOrWhiteSpace(meta.Details)
            ? StealthShaderPatcher.CreationMarker
            : meta.Details.TrimEnd() + "\n" + StealthShaderPatcher.CreationMarker;
    }

    private string? ResolveCreationBundlePath(string modKey)
    {
        string fileName = Path.GetFileName((modKey ?? "").Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        foreach (var dir in AppPaths.CreationBundleDirectories())
        {
            if (string.IsNullOrEmpty(dir)) continue;
            string path = Path.Combine(dir, fileName);
            if (File.Exists(path)) return path;
        }
        string fallback = Path.Combine(AppPaths.LiveBundlesPath, fileName);
        return File.Exists(fallback) ? fallback : null;
    }

    public bool ApplyStealthShaderFromCreation(string modKey, out string? error)
    {
        error = null;
        try
        {
            string? src = ResolveCreationBundlePath(modKey);
            if (string.IsNullOrEmpty(src) || !File.Exists(src))
            {
                error = "Stealth outline creation file was not found in BA2 Studio.";
                return false;
            }

            string dataPath = GetActiveDataPath();
            if (string.IsNullOrWhiteSpace(dataPath))
            {
                error = "Game Data folder is not configured.";
                return false;
            }

            TryRebuildStealthCreationBundle(src);

            string live = Path.Combine(dataPath, StealthShaderPatcher.ArchiveName);
            if (SameFileFingerprint(src, live))
                return true;

            if (File.Exists(live))
                BackUpVanillaIfNeeded(live, StealthShaderPatcher.ArchiveName);

            string? liveDir = Path.GetDirectoryName(live);
            if (!string.IsNullOrEmpty(liveDir)) Directory.CreateDirectory(liveDir);
            File.Copy(src, live, overwrite: true);
            try { File.SetLastWriteTimeUtc(live, File.GetLastWriteTimeUtc(src)); } catch { }
            _logger($"[STEALTH] Applied '{modKey}' -> {live}");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            _logger($"[STEALTH] Apply failed: {ex.Message}");
            return false;
        }
    }

    private void TryRebuildStealthCreationBundle(string bundlePath)
    {
        try
        {
            var saved = StealthOutlineStore.LoadForBundle(bundlePath);
            string color = string.IsNullOrWhiteSpace(saved.Color) ? "#FF0000" : saved.Color;
            if (!TryParseCssColorRgb(color, out float r, out float g, out float b))
                return;
            var options = new StealthShaderOptions
            {
                R = r,
                G = g,
                B = b,
                Intensity = Math.Clamp(saved.Intensity <= 0 ? 1f : saved.Intensity, 0.25f, 8f),
                Outline = saved.Outline,
                OutlineWidth = saved.OutlineWidth,
                Pattern = saved.Pattern
            };

            if (!StealthShaderPatcher.TryResolveVanillaSource(out string vanilla, out var vanillaError))
            {
                _logger($"[STEALTH] Rebuild skipped: {vanillaError}");
                return;
            }

            if (File.Exists(bundlePath) &&
                File.GetLastWriteTimeUtc(vanilla) <= File.GetLastWriteTimeUtc(bundlePath) &&
                StealthShaderPatcher.IsCurrentBuild(bundlePath, vanilla, options))
                return;

            var built = StealthShaderPatcher.Build(vanilla, options, bundlePath);
            if (!built.Ok)
                _logger($"[STEALTH] Rebuild skipped: {built.Error}");
            else
                _logger($"[STEALTH] Rebuilt {Path.GetFileName(bundlePath)} from the game's shaders ({color}).");
        }
        catch (Exception ex)
        {
            _logger($"[STEALTH] Rebuild from saved color failed: {ex.Message}");
        }
    }

    private static bool TryParseCssColorRgb(string? css, out float r, out float g, out float b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(css)) return false;
        string s = css.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length == 3)
            s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
        if (s.Length != 6) return false;
        if (!int.TryParse(s[0..2], System.Globalization.NumberStyles.HexNumber, null, out int ri)) return false;
        if (!int.TryParse(s[2..4], System.Globalization.NumberStyles.HexNumber, null, out int gi)) return false;
        if (!int.TryParse(s[4..6], System.Globalization.NumberStyles.HexNumber, null, out int bi)) return false;
        r = ri / 255f;
        g = gi / 255f;
        b = bi / 255f;
        return true;
    }

    private static bool SameFileFingerprint(string a, string b)
    {
        try
        {
            var fa = new FileInfo(a);
            var fb = new FileInfo(b);
            return fa.Exists && fb.Exists &&
                   fa.Length == fb.Length &&
                   fa.LastWriteTimeUtc == fb.LastWriteTimeUtc;
        }
        catch { return false; }
    }

    public void SyncEnabledStealthShader()
    {
        try
        {
            var metadata = LoadMetadata();
            bool metaDirty = false;
            foreach (var kv in metadata)
            {
                if (kv.Value == null || !kv.Value.IsEnabled) continue;
                if (!IsStealthShaderCreation(kv.Key, kv.Value)) continue;
                if (!HasStealthShaderTag(kv.Value))
                {
                    EnsureStealthShaderTag(kv.Value);
                    metaDirty = true;
                }
            }

            if (metaDirty) SaveMetadata(metadata);
        }
        catch (Exception ex)
        {
            _logger($"[STEALTH] Sync failed: {ex.Message}");
        }
    }

    public bool ClearStealthShaderReplacement(out string? error)
    {
        error = null;
        try
        {
            string dataPath = GetActiveDataPath();
            if (string.IsNullOrWhiteSpace(dataPath))
            {
                error = "Game Data folder is not configured.";
                return false;
            }

            string live = Path.Combine(dataPath, StealthShaderPatcher.ArchiveName);
            string backup = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "Backups", "Vanilla", AppPaths.PlatformFolderName,
                StealthShaderPatcher.ArchiveName);

            if (File.Exists(live))
            {
                try { File.Delete(live); }
                catch (Exception ex)
                {
                    error = "Could not remove the replaced shader archive: " + ex.Message;
                    return false;
                }
            }

            if (RestoreVanillaIfBackedUp(live, StealthShaderPatcher.ArchiveName))
                return true;

            if (File.Exists(backup))
            {
                string? liveDir = Path.GetDirectoryName(live);
                if (!string.IsNullOrEmpty(liveDir)) Directory.CreateDirectory(liveDir);
                File.Copy(backup, live, overwrite: true);
                _logger($"[STEALTH] Restored shader archive from {backup}");
                return true;
            }

            error = "No original shader backup was found.";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            _logger($"[STEALTH] Restore failed: {ex.Message}");
            return false;
        }
    }

    private static readonly HashSet<string> TransferSkipDataFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Terrain",
        "Video",
        "Strings",
        "FO76Edit Backups",
        "FO76Edit Cache",
    };

    public int TransferModsToPlatform(
        string sourceDataDir, string sourceStringsDir, string sourceGameRootDir,
        string destDataDir, string destStringsDir, string destGameRootDir,
        bool overwrite)
    {
        return TransferModsToPlatform(
            sourceDataDir, sourceStringsDir, sourceGameRootDir,
            destDataDir, destStringsDir, destGameRootDir,
            overwrite, out _);
    }

    public int TransferModsToPlatform(
        string sourceDataDir, string sourceStringsDir, string sourceGameRootDir,
        string destDataDir, string destStringsDir, string destGameRootDir,
        bool overwrite,
        out List<string> copiedRelativeKeys,
        Func<string, bool>? includeRelative = null,
        bool includeGameRoot = true)
    {
        int copied = 0;
        copiedRelativeKeys = new List<string>();

        if (string.IsNullOrWhiteSpace(sourceDataDir) || !Directory.Exists(sourceDataDir))
        {
            _logger($"[TRANSFER] Source data folder not found: '{sourceDataDir}'");
            return 0;
        }

        try
        {
            Directory.CreateDirectory(destDataDir);

            foreach (var file in Directory.GetFiles(sourceDataDir, "*.*", SearchOption.TopDirectoryOnly))
            {
                string fileName = Path.GetFileName(file);
                if (IsVanillaFile(fileName)) continue;
                if (includeRelative != null && !includeRelative(fileName)) continue;
                string dest = Path.Combine(destDataDir, fileName);
                if (File.Exists(dest))
                {
                    if (!overwrite) continue;
                    if (IsVanillaFile(Path.GetFileName(dest))) continue;
                }
                CopyFileOrThrow(file, dest, true);
                copied++;
                copiedRelativeKeys.Add(fileName);
            }

            foreach (var dir in Directory.GetDirectories(sourceDataDir))
            {
                string folderName = Path.GetFileName(dir);
                if (TransferSkipDataFolders.Contains(folderName)) continue;
                if (folderName.StartsWith("FO76Edit", StringComparison.OrdinalIgnoreCase)) continue;
                copied += CopyDirectoryRecursive(
                    dir,
                    Path.Combine(destDataDir, folderName),
                    overwrite,
                    folderName,
                    copiedRelativeKeys,
                    includeRelative);
            }

            if (!string.IsNullOrWhiteSpace(sourceStringsDir) && Directory.Exists(sourceStringsDir))
            {
            }

            if (includeGameRoot &&
                !string.IsNullOrWhiteSpace(sourceGameRootDir) && Directory.Exists(sourceGameRootDir) &&
                !string.IsNullOrWhiteSpace(destGameRootDir))
            {
                var gameRootNames = CollectTrackedGameRootFileNames(LoadMetadata(), enabledOnly: true);
                gameRootNames.UnionWith(GameRootInjectorBaseNames);
                foreach (string name in gameRootNames)
                {
                    string src = Path.Combine(sourceGameRootDir, name);
                    if (!File.Exists(src)) continue;
                    Directory.CreateDirectory(destGameRootDir);
                    string dest = Path.Combine(destGameRootDir, name);
                    if (File.Exists(dest) && !overwrite) continue;
                    CopyFileOrThrow(src, dest, true);
                    copied++;
                    copiedRelativeKeys.Add($"GameRoot/{name}");
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            throw;
        }
        catch (IOException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger($"[TRANSFER] Failed copying mods: {ex.Message}");
            throw;
        }

        _logger($"[TRANSFER] Copied {copied} item(s) from '{sourceDataDir}' to '{destDataDir}'.");
        return copied;
    }

    public int MergeMetadataKeysFromFile(string sourceMetadataPath, IEnumerable<string> relativeKeys, string? destMetadataPath = null)
    {
        if (string.IsNullOrWhiteSpace(sourceMetadataPath) || !File.Exists(sourceMetadataPath) || relativeKeys == null)
            return 0;
        string destPath = string.IsNullOrWhiteSpace(destMetadataPath) ? AppPaths.ModsMetadataFile : destMetadataPath;
        if (string.Equals(Path.GetFullPath(sourceMetadataPath), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
            return 0;

        try
        {
            string json = File.ReadAllText(sourceMetadataPath);
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var source = JsonSerializer.Deserialize<Dictionary<string, ModMetadata>>(json, options)
                         ?? new Dictionary<string, ModMetadata>(StringComparer.OrdinalIgnoreCase);

            var keySet = new HashSet<string>(
                relativeKeys.Select(k => NormalizeMetadataKey(k ?? "")).Where(k => !string.IsNullOrWhiteSpace(k)),
                StringComparer.OrdinalIgnoreCase);

            if (keySet.Count == 0) return 0;

            var dest = LoadMetadataFrom(destPath);
            int merged = 0;
            foreach (var kv in source)
            {
                string key = NormalizeMetadataKey(kv.Key);
                if (string.IsNullOrWhiteSpace(key)) continue;
                bool matchedDirect = keySet.Contains(key);
                bool matchedFile = kv.Value?.Files?.Any(f => keySet.Contains(NormalizeMetadataKey(f ?? ""))) ?? false;
                if (!matchedDirect && !matchedFile)
                    continue;

                // Avoid creating a duplicate when dest already tracks this archive under a different prefix
                // (e.g. "Bundles/Griddy.ba2" vs "Griddy.ba2" or "Disabled/Foo.ba2" vs "Foo.ba2").
                string targetKey = key;
                if (!dest.ContainsKey(targetKey))
                {
                    string fileName = Path.GetFileName(targetKey);
                    if (!string.IsNullOrEmpty(fileName) && fileName.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase))
                    {
                        var existingAlt = dest.Keys.FirstOrDefault(dk =>
                            string.Equals(Path.GetFileName(dk.Replace('\\', '/')), fileName, StringComparison.OrdinalIgnoreCase));
                        if (!string.IsNullOrEmpty(existingAlt))
                            targetKey = existingAlt;
                    }
                }

                // Remove any stale "Disabled/<key>" duplicate in dest if we just copied the enabled file.
                string disabledKey = "Disabled/" + key.TrimStart('/');
                if (!string.Equals(disabledKey, targetKey, StringComparison.OrdinalIgnoreCase) && dest.ContainsKey(disabledKey))
                    dest.Remove(disabledKey);

                var entryToWrite = dest.TryGetValue(targetKey, out var existing) && existing != null
                    ? MergeMetadataEntries(existing, kv.Value)
                    : kv.Value;
                if (entryToWrite != null)
                    entryToWrite.IsEnabled = true;
                dest[targetKey] = entryToWrite;
                merged++;
            }

            if (merged > 0)
                SaveMetadataTo(destPath, dest);
            return merged;
        }
        catch (Exception ex)
        {
            _logger($"[TRANSFER] MergeMetadataKeysFromFile failed: {ex.Message}");
            return 0;
        }
    }

    private int CopyDirectoryRecursive(string sourceDir, string destDir, bool overwrite)
    {
        return CopyDirectoryRecursive(sourceDir, destDir, overwrite, relativePrefix: "", copiedRelativeKeys: null);
    }

    private int CopyDirectoryRecursive(
        string sourceDir,
        string destDir,
        bool overwrite,
        string relativePrefix,
        List<string>? copiedRelativeKeys,
        Func<string, bool>? includeRelative = null)
    {
        int count = 0;
        if (includeRelative == null) Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            string fileName = Path.GetFileName(file);
            if (IsVanillaFile(fileName)) continue;
            string rel = string.IsNullOrWhiteSpace(relativePrefix)
                ? fileName
                : $"{relativePrefix.Replace('\\', '/')}/{fileName}";
            if (includeRelative != null && !includeRelative(rel)) continue;
            string dest = Path.Combine(destDir, fileName);
            if (File.Exists(dest))
            {
                if (!overwrite) continue;
                if (IsVanillaFile(Path.GetFileName(dest))) continue;
            }
            Directory.CreateDirectory(destDir);
            CopyFileOrThrow(file, dest, true);
            count++;
            copiedRelativeKeys?.Add(rel);
        }
        foreach (var sub in Directory.GetDirectories(sourceDir))
        {
            string subName = Path.GetFileName(sub);
            if (TransferSkipDataFolders.Contains(subName)) continue;
            if (subName.StartsWith("FO76Edit", StringComparison.OrdinalIgnoreCase)) continue;
            string nextPrefix = string.IsNullOrWhiteSpace(relativePrefix)
                ? subName
                : $"{relativePrefix.Replace('\\', '/')}/{subName}";
            count += CopyDirectoryRecursive(sub, Path.Combine(destDir, subName), overwrite, nextPrefix, copiedRelativeKeys, includeRelative);
        }
        return count;
    }

    private static void CopyFileOrThrow(string sourcePath, string destPath, bool overwrite)
    {
        try
        {
            File.Copy(sourcePath, destPath, overwrite);
        }
        catch (IOException ex)
        {
            throw new IOException($"Unable to copy '{Path.GetFileName(sourcePath)}': {ex.Message}", ex);
        }
    }

    private void LogLegacyManagedStagingPresence()
    {
        try
        {
            string legacyRoot = AppPaths.LegacyManagedStagingPath;
            if (!Directory.Exists(legacyRoot)) return;

            bool hasLegacyMods = Directory.GetFiles(legacyRoot, "*.*", SearchOption.TopDirectoryOnly)
                .Any(f => f.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) ||
                          f.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
                          f.EndsWith(".esp", StringComparison.OrdinalIgnoreCase));

            string legacyStrings = Path.Combine(legacyRoot, "Strings");
            bool hasLegacyStrings = Directory.Exists(legacyStrings) && Directory.GetFiles(legacyStrings, "*.*", SearchOption.TopDirectoryOnly)
                .Any(f => f.EndsWith(".strings", StringComparison.OrdinalIgnoreCase) ||
                          f.EndsWith(".dlstrings", StringComparison.OrdinalIgnoreCase) ||
                          f.EndsWith(".ilstrings", StringComparison.OrdinalIgnoreCase));

            if (hasLegacyMods || hasLegacyStrings)
            {
                _logger($"[MANAGED] Legacy shared staging detected at '{legacyRoot}'. It is intentionally ignored to prevent cross-platform contamination.");
            }
        }
        catch (Exception ex)
        {
            _logger($"[MANAGED] Failed while checking legacy managed staging: {ex.Message}");
        }
    }

    public ModManager(GameConfigManager configManager, Action<string> logger, Action<string, string> statusReporter, Action<string, string, string?, object[]?>? keyedStatus = null)
    {
        _configManager = configManager;
        _logger = logger;
        _statusReporter = statusReporter;
        _keyedStatus = keyedStatus;
#if DEBUG
        _logger($"[DEBUG] ModManager initialized.");
#endif
        
        if (!string.IsNullOrEmpty(AppPaths.LiveBundlesPath) && !Directory.Exists(AppPaths.LiveBundlesPath)) {
            Directory.CreateDirectory(AppPaths.LiveBundlesPath);
            _logger($"[DEBUG] Created Bundles folder.");
        }
        
        if (!string.IsNullOrEmpty(AppPaths.DisabledModsPath) && !Directory.Exists(AppPaths.DisabledModsPath)) {
            Directory.CreateDirectory(AppPaths.DisabledModsPath);
            _logger($"[DEBUG] Created Disabled Mods folder.");
        }

        EnsureActiveDataFolders();
    }

    private void ReportStatus(string type, string text, string? key = null, object[]? args = null)
    {
        if (key != null && _keyedStatus != null)
            _keyedStatus(type, text, key, args);
        else
            _statusReporter?.Invoke(type, text);
    }

    public void InvalidateModsListCache()
    {
        lock (_modsListCacheLock)
        {
            _modsListCache = null;
            _modsListCacheKey = null;
        }
    }

    private string GetModsListCacheKey() =>
        $"{VirtualModMode}|{GetActiveDataPath()}|{GetActiveStringsPath()}|{AppPaths.BundlesPath}|{AppPaths.DisabledModsPath}";

    public const int UnassignedLoadOrder = 9999;

    public static string NormalizeImportModPlacement(string? value)
    {
        string mode = (value ?? "").Trim().ToLowerInvariant();
        return mode is "bottom" or "random" ? mode : "top";
    }

    /// <summary>
    /// Puts these mods at the front of the list. Mods that already have an order shift down.
    /// Mods still at <see cref="UnassignedLoadOrder"/> stay at the bottom.
    /// Prefer <see cref="PlaceImportedMods"/> when the user placement setting is available.
    /// </summary>
    public void InsertModsAtTopOfLoadOrder(IEnumerable<string> keys)
        => PlaceImportedMods(keys, "top");

    /// <summary>
    /// Places newly imported mods as one contiguous block. Keys that already have a
    /// <see cref="ModMetadata.LoadOrder"/> keep their slot (overwrite / replace stays put).
    /// <paramref name="placement"/> is top, bottom, or random.
    /// </summary>
    public void PlaceImportedMods(IEnumerable<string> keys, string? placement = "top")
    {
        if (keys == null) return;
        string mode = NormalizeImportModPlacement(placement);
        var metadata = LoadMetadata();
        var incoming = new List<string>();
        foreach (var raw in keys)
        {
            string resolved = ResolveMetadataKey(metadata, raw ?? "");
            if (string.IsNullOrEmpty(resolved))
                resolved = NormalizeMetadataKey(raw ?? "");
            if (string.IsNullOrEmpty(resolved) || !metadata.ContainsKey(resolved)) continue;
            if (IsConfigListKey(resolved)) continue;
            if (incoming.Contains(resolved, StringComparer.OrdinalIgnoreCase)) continue;
            incoming.Add(resolved);
        }
        if (incoming.Count == 0) return;

        var toPlace = incoming
            .Where(k => metadata.TryGetValue(k, out var m) && m != null && m.LoadOrder == UnassignedLoadOrder)
            .ToList();
        if (toPlace.Count == 0)
        {
            _logger($"[ORDER] Skipped placement for {incoming.Count} mod(s); they already have a load order.");
            return;
        }

        var placeSet = new HashSet<string>(toPlace, StringComparer.OrdinalIgnoreCase);
        var ordered = metadata
            .Where(kvp => kvp.Value != null && !IsConfigListKey(kvp.Key) && !placeSet.Contains(kvp.Key))
            .OrderBy(kvp => kvp.Value!.LoadOrder)
            .ThenBy(kvp => kvp.Value!.Name ?? kvp.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kvp => kvp.Key)
            .ToList();

        int insertAt = mode switch
        {
            "bottom" => ordered.Count,
            "random" => Random.Shared.Next(0, ordered.Count + 1),
            _ => 0
        };
        ordered.InsertRange(insertAt, toPlace);

        for (int i = 0; i < ordered.Count; i++)
        {
            if (metadata.TryGetValue(ordered[i], out var meta) && meta != null)
                meta.LoadOrder = i;
        }

        SaveMetadata(metadata);
        _logger($"[ORDER] Placed {toPlace.Count} new mod(s) at {mode} (index {insertAt}).");
    }

    /// <summary>
    /// List keys for a creation and its texture partner. Empty when <paramref name="originalName"/> is not a bundle.
    /// </summary>
    public List<string> GetBundlePresetKeys(string originalName)
    {
        var keys = new List<string>();
        var metadata = LoadMetadata();
        string normalized = NormalizeMetadataKey(originalName ?? "");
        if (string.IsNullOrEmpty(normalized)) return keys;
        if (!IsBundleModKey(metadata, normalized) &&
            !normalized.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
            return keys;

        string resolved = ResolveMetadataKey(metadata, normalized);
        ModMetadata? meta = null;
        if (!string.IsNullOrEmpty(resolved))
            metadata.TryGetValue(resolved, out meta);

        void AddKey(string raw)
        {
            string fileName = Path.GetFileName(NormalizeMetadataKey(raw ?? ""));
            if (string.IsNullOrWhiteSpace(fileName)) return;
            string listKey = $"Bundles/{fileName}";
            if (!keys.Contains(listKey, StringComparer.OrdinalIgnoreCase))
                keys.Add(listKey);
        }

        if (meta?.Files != null && meta.Files.Count > 0)
        {
            foreach (var file in meta.Files)
                AddKey(file);
        }
        else
        {
            AddKey(normalized);
        }
        return keys;
    }

        public class ModMetadata
        {
            public string Name { get; set; } = "Unknown Mod";
            public string Author { get; set; } = "Unknown";
            public string Version { get; set; } = "1.0";
            public string URL { get; set; } = "";
            public string Category { get; set; } = "General";
            public string Details { get; set; } = "";
            public bool IsEnabled { get; set; } = false;
            public bool IsBundle { get; set; } = false;
            public bool IsLoose { get; set; } = false;
            public int LoadOrder { get; set; } = UnassignedLoadOrder;
            public List<string> Files { get; set; } = new List<string>();
            public List<string> Directories { get; set; } = new List<string>();
            public long? NexusModId { get; set; }
            public long? NexusFileId { get; set; }
            public string NexusFileVersion { get; set; } = "";
            public long? NexusFileUploaded { get; set; }
        }



    private static string NormalizeMetadataKey(string raw)
    {
        string key = (raw ?? "").Replace("\\", "/").Trim();
        while (key.Contains("  ")) key = key.Replace("  ", " ");
        while (key.Contains(" .")) key = key.Replace(" .", ".");
        return key;
    }

    private string NormalizeLooseMetadataKey(string raw)
    {
        return NormalizeMetadataKey(raw).ToLowerInvariant();
    }

    private ModMetadata MergeMetadataEntries(ModMetadata existing, ModMetadata incoming)
    {
        var result = existing ?? new ModMetadata();
        var source = incoming ?? new ModMetadata();

        if (string.IsNullOrWhiteSpace(result.Name) || result.Name == "Unknown Mod")
        {
            if (!string.IsNullOrWhiteSpace(source.Name) && source.Name != "Unknown Mod")
            {
                result.Name = source.Name;
            }
        }
        if ((string.IsNullOrWhiteSpace(result.Author) || result.Author == "Unknown") &&
            !string.IsNullOrWhiteSpace(source.Author) && source.Author != "Unknown")
        {
            result.Author = source.Author;
        }
        if ((string.IsNullOrWhiteSpace(result.Version) || result.Version == "1.0") &&
            !string.IsNullOrWhiteSpace(source.Version) && source.Version != "1.0")
        {
            result.Version = source.Version;
        }
        if (string.IsNullOrWhiteSpace(result.URL) && !string.IsNullOrWhiteSpace(source.URL)) result.URL = source.URL;
        if (!result.NexusModId.HasValue && source.NexusModId.HasValue) result.NexusModId = source.NexusModId;
        if (!result.NexusFileId.HasValue && source.NexusFileId.HasValue) result.NexusFileId = source.NexusFileId;
        if (string.IsNullOrWhiteSpace(result.NexusFileVersion) && !string.IsNullOrWhiteSpace(source.NexusFileVersion))
            result.NexusFileVersion = source.NexusFileVersion;
        if (!result.NexusFileUploaded.HasValue && source.NexusFileUploaded.HasValue)
            result.NexusFileUploaded = source.NexusFileUploaded;
        if ((string.IsNullOrWhiteSpace(result.Category) || result.Category == "General") &&
            !string.IsNullOrWhiteSpace(source.Category) && source.Category != "General")
        {
            result.Category = source.Category;
        }
        if (string.IsNullOrWhiteSpace(result.Details) && !string.IsNullOrWhiteSpace(source.Details))
        {
            result.Details = source.Details;
        }

        result.IsEnabled = result.IsEnabled || source.IsEnabled;
        result.IsBundle = result.IsBundle || source.IsBundle;
        result.IsLoose = result.IsLoose || source.IsLoose;

        if (result.LoadOrder == UnassignedLoadOrder && source.LoadOrder != UnassignedLoadOrder)
        {
            result.LoadOrder = source.LoadOrder;
        }

        var mergedFiles = new List<string>();
        if (result.Files != null) mergedFiles.AddRange(result.Files);
        if (source.Files != null) mergedFiles.AddRange(source.Files);
        result.Files = mergedFiles
            .Select(NormalizeMetadataKey)
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        result.Directories = (result.Directories ?? new List<string>())
            .Concat(source.Directories ?? new List<string>())
            .Select(NormalizeMetadataKey)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return result;
    }

    private Dictionary<string, ModMetadata> CanonicalizeMetadata(Dictionary<string, ModMetadata> source)
    {
        var canonical = new Dictionary<string, ModMetadata>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in source ?? new Dictionary<string, ModMetadata>(StringComparer.OrdinalIgnoreCase))
        {
            string key = NormalizeMetadataKey(kvp.Key);
            if (string.IsNullOrWhiteSpace(key)) continue;

            var value = kvp.Value ?? new ModMetadata();
            if (key.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
            {
                value.IsBundle = true;
            }
            if (key.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))
            {
                value.IsLoose = true;
            }

            if (canonical.TryGetValue(key, out var existing))
            {
                canonical[key] = MergeMetadataEntries(existing, value);
            }
            else
            {
                canonical[key] = MergeMetadataEntries(new ModMetadata(), value);
            }
        }
        return canonical;
    }

    private string ResolveMetadataKey(Dictionary<string, ModMetadata> metadata, string rawName)
    {
        string normalizedName = NormalizeMetadataKey(rawName);
        if (string.IsNullOrWhiteSpace(normalizedName)) return "";

        string fileName = NormalizeMetadataKey(Path.GetFileName(normalizedName));
        bool inputIsPrefixed =
            normalizedName.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase) ||
            normalizedName.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase) ||
            normalizedName.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase) ||
            normalizedName.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase) ||
            normalizedName.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase);

        var candidates = new List<string> { normalizedName };
        if (IsGameRootInjectorName(fileName) || IsGameRootModListPath(normalizedName))
        {
            candidates.Add($"GameRoot/{fileName}");
            candidates.Add($"Disabled/GameRoot/{fileName}");
        }

        if (inputIsPrefixed)
        {
            candidates.Add($"Disabled/{fileName}");
            candidates.Add($"Bundles/{fileName}");
            candidates.Add($"Strings/{fileName}");
            candidates.Add($"Loose/{fileName}");
            candidates.Add(fileName);
        }
        else
        {
            candidates.Add(fileName);
            candidates.Add($"Bundles/{fileName}");
            candidates.Add($"Disabled/{fileName}");
            candidates.Add($"Strings/{fileName}");
            candidates.Add($"Loose/{fileName}");
        }

        foreach (var c in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (metadata.ContainsKey(c)) return c;
        }

        string looseInput = NormalizeLooseMetadataKey(normalizedName);
        string looseFile = NormalizeLooseMetadataKey(fileName);
        return metadata.Keys.FirstOrDefault(k => {
            string full = NormalizeLooseMetadataKey(k);
            string file = NormalizeLooseMetadataKey(Path.GetFileName(k));
            return full == looseInput || file == looseInput || full == looseFile || file == looseFile;
        }) ?? "";
    }

    public ModMetadata? GetMetadataForMod(string originalName)
    {
        var metadata = LoadMetadata();
        string key = ResolveMetadataKey(metadata, NormalizeMetadataKey(originalName));
        if (string.IsNullOrEmpty(key)) return null;
        return metadata.TryGetValue(key, out var meta) ? meta : null;
    }

    public Dictionary<string, ModMetadata> LoadMetadataPublic() => LoadMetadata();
    public void SaveMetadataPublic(Dictionary<string, ModMetadata> metadata) => SaveMetadata(metadata);

    public List<string> GetOrderedModKeys()
    {
        var metadata = LoadMetadata();
        return metadata
            .Where(kvp => kvp.Value != null && !IsConfigListKey(kvp.Key))
            .OrderBy(kvp => kvp.Value!.LoadOrder)
            .ThenBy(kvp => kvp.Value!.Name ?? kvp.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kvp => kvp.Key)
            .ToList();
    }

    private Dictionary<string, ModMetadata> LoadMetadata() => LoadMetadataFrom(AppPaths.ModsMetadataFile);

    private Dictionary<string, ModMetadata> LoadMetadataFrom(string path)
    {
        try {
            return ReadMetadataFile(path);
        } catch (Exception ex) {
            _logger($"[ERROR] Failed to load metadata from {path}: {ex.Message}");
        }
        return new Dictionary<string, ModMetadata>(StringComparer.OrdinalIgnoreCase);
    }

    private Dictionary<string, ModMetadata> ReadMetadataFile(string path)
    {
        if (!File.Exists(path))
            return new Dictionary<string, ModMetadata>(StringComparer.OrdinalIgnoreCase);
        string json = File.ReadAllText(path);
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var loaded = JsonSerializer.Deserialize<Dictionary<string, ModMetadata>>(json, options);
        var raw = new Dictionary<string, ModMetadata>(loaded ?? new(), StringComparer.OrdinalIgnoreCase);
        return CanonicalizeMetadata(raw);
    }

    private void SaveMetadata(Dictionary<string, ModMetadata> metadata) => SaveMetadataTo(AppPaths.ModsMetadataFile, metadata);

    private void SaveMetadataTo(string path, Dictionary<string, ModMetadata> metadata)
    {
        try {
            WriteMetadataFile(path, metadata);
        } catch (Exception ex) {
            _logger($"[ERROR] Failed to save metadata to {path}: {ex.Message}");
        }
    }

    private void WriteMetadataFile(string path, Dictionary<string, ModMetadata> metadata)
    {
        var canonical = CanonicalizeMetadata(metadata);
        string json = JsonSerializer.Serialize(canonical, new JsonSerializerOptions { WriteIndented = true });
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
        InvalidateModsListCache();
    }

    public void UpdateModMetadata(string originalName, ModMetadata meta)
    {
        var allMeta = LoadMetadata();
        string targetKey = originalName;

        if (!allMeta.ContainsKey(targetKey))
        {
            string fileName = Path.GetFileName(originalName);
            string bundlePath = $"Bundles/{fileName}";
            
            if (allMeta.ContainsKey(fileName)) {
                targetKey = fileName;
                _logger($"[DEBUG] Using alternative key: '{fileName}'");
            }
            else if (allMeta.ContainsKey(bundlePath)) {
                targetKey = bundlePath;
                _logger($"[DEBUG] Using bundle path: '{bundlePath}'");
            }
            else if (Path.GetExtension(fileName).Equals(".dll", StringComparison.OrdinalIgnoreCase))
            {
                string gk = $"GameRoot/{fileName}";
                string dk = $"Disabled/GameRoot/{fileName}";
                if (allMeta.ContainsKey(gk)) targetKey = gk;
                else if (allMeta.ContainsKey(dk)) targetKey = dk;
            }
        }


        bool wasEnabled = allMeta.ContainsKey(targetKey) && allMeta[targetKey].IsEnabled;
        bool isLoose = IsLooseModKey(allMeta, originalName) || IsLooseModKey(allMeta, targetKey);
        bool isBundle = !isLoose && (IsBundleModKey(allMeta, originalName) || IsBundleModKey(allMeta, targetKey));
        bool isStrings = originalName.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase);
        bool isGameRootInjector = IsGameRootModListPath(NormalizeMetadataKey(originalName)) ||
                                  IsGameRootModListPath(NormalizeMetadataKey(targetKey));
        bool gameRootKeyMigrated = false;
        
        if (isLoose && wasEnabled != meta.IsEnabled)
        {
            if (!allMeta.TryGetValue(targetKey, out var looseMeta) || looseMeta == null)
                looseMeta = meta;
            if (!TryMoveLoosePackFiles(looseMeta, targetKey, meta.IsEnabled, out var looseMoveError))
                _logger($"[ERROR] Failed to move loose pack during metadata update: {looseMoveError}");
        }
        else if (!isBundle && !isStrings && isGameRootInjector && wasEnabled != meta.IsEnabled)
        {
            string injBase = Path.GetFileName(targetKey);
            if (!IsGameRootModListPath(targetKey))
                injBase = Path.GetFileName(originalName);
            allMeta.TryGetValue(targetKey, out var gameRootMeta);
            if (!TryMoveGameRootMod(gameRootMeta, injBase, meta.IsEnabled, out var injMoveError))
                _logger($"[ERROR] Failed to move game-root mod during metadata update: {injMoveError}");
            else
            {
                MigrateInjectorMetadataKey(allMeta, injBase, meta.IsEnabled);
                targetKey = meta.IsEnabled ? $"GameRoot/{injBase}" : $"Disabled/GameRoot/{injBase}";
                gameRootKeyMigrated = true;
            }
        }
        else if (!isBundle && !isLoose && !isStrings && !isGameRootInjector && wasEnabled != meta.IsEnabled)
        {
            string dataRel = NormalizeMetadataKey(originalName);
            if (dataRel.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
                dataRel = dataRel.Substring("Disabled/".Length);
            string moveKey = ConfigFileMerger.IsRootLooseConfigPath(dataRel)
                ? dataRel
                : Path.GetFileName(dataRel);
            if (!TryMoveModBetweenActiveAndDisabled(moveKey, meta.IsEnabled, out var moveError))
            {
                _logger($"[ERROR] Failed to move mod file during metadata update: {moveError}");
            }
            else
            {
                MigrateDataModMetadataKey(allMeta, moveKey, meta.IsEnabled);
                targetKey = meta.IsEnabled
                    ? NormalizeMetadataKey(moveKey)
                    : $"Disabled/{NormalizeMetadataKey(moveKey)}";
            }
        }

        if (allMeta.ContainsKey(targetKey))
        {
            var existing = allMeta[targetKey];
            if (meta.Name != "Unknown Mod") existing.Name = meta.Name;
            if (meta.Author != "Unknown") existing.Author = meta.Author;
            if (meta.Version != "1.0") existing.Version = meta.Version;
            if (!string.IsNullOrEmpty(meta.URL)) existing.URL = meta.URL;
            if (meta.NexusModId.HasValue) existing.NexusModId = meta.NexusModId;
            if (meta.NexusFileId.HasValue) existing.NexusFileId = meta.NexusFileId;
            if (!string.IsNullOrWhiteSpace(meta.NexusFileVersion)) existing.NexusFileVersion = meta.NexusFileVersion;
            if (meta.NexusFileUploaded.HasValue) existing.NexusFileUploaded = meta.NexusFileUploaded;
            if (meta.Category != "General") existing.Category = meta.Category;
            if (meta.Details != null) existing.Details = meta.Details;
            existing.IsEnabled = meta.IsEnabled;
            if (meta.IsBundle) existing.IsBundle = true;
            if (meta.IsLoose) existing.IsLoose = true;
            if (meta.LoadOrder != UnassignedLoadOrder) existing.LoadOrder = meta.LoadOrder;
            if (meta.Files != null && meta.Files.Count > 0 && !gameRootKeyMigrated) existing.Files = meta.Files;
            
            if (gameRootKeyMigrated)
            {
                allMeta[targetKey] = existing;
            }
            else if (targetKey != originalName)
            {
                allMeta.Remove(targetKey);
                allMeta[originalName] = existing;
            }
            else
            {
                allMeta[targetKey] = existing;
            }
        }
        else
        {
            if (originalName.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase)) {
                 meta.IsBundle = true;
            }
            if (originalName.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase)) {
                 meta.IsLoose = true;
            }
            allMeta[originalName] = meta;
        }
        SaveMetadata(allMeta);
    }

    public bool ToggleModEnabled(string fileName, bool enabled, out string? errorMessage)
    {
        return ToggleModEnabledInternal(fileName, enabled, out errorMessage, sharedMetadata: null, deferFlush: false);
    }

    public int ToggleModsBatch(IReadOnlyList<(string FileName, bool Enabled)> operations, Action<string, bool, string>? onError = null)
    {
        if (operations == null || operations.Count == 0) return 0;

        var metadata = LoadMetadata();
        int changed = 0;
        foreach (var (fileName, enabled) in operations)
        {
            if (ToggleModEnabledInternal(fileName, enabled, out string? err, sharedMetadata: metadata, deferFlush: true))
            {
                changed++;
            }
            else if (!string.IsNullOrWhiteSpace(err))
            {
                onError?.Invoke(fileName, enabled, err);
            }
        }

        if (changed > 0)
        {
            SaveMetadata(metadata);
            SyncArchiveListToCustomIni();
        }
        return changed;
    }

    private bool ToggleModEnabledInternal(
        string fileName,
        bool enabled,
        out string? errorMessage,
        Dictionary<string, ModMetadata>? sharedMetadata,
        bool deferFlush)
    {
        errorMessage = null;
        var metadata = sharedMetadata ?? LoadMetadata();
        
        string cleanFileName = fileName;
        if (cleanFileName.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
        {
            cleanFileName = cleanFileName.Substring("Disabled/".Length);
        }
        
        bool isGameRootInj = IsGameRootModListPath(cleanFileName);
        bool isLoose = !isGameRootInj && IsLooseModKey(metadata, cleanFileName);
        bool isBundle = !isGameRootInj && !isLoose && IsBundleModKey(metadata, cleanFileName);
        bool isStrings = cleanFileName.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase);
        bool isInBundlesFolder = cleanFileName.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase);
        
        bool moveSuccess = true;
        string moveError = "";
        string injBase = Path.GetFileName(cleanFileName);

        if (isGameRootInj)
        {
            ModMetadata? gameRootMeta = null;
            if (!metadata.TryGetValue($"GameRoot/{injBase}", out gameRootMeta) || gameRootMeta == null)
                metadata.TryGetValue($"Disabled/GameRoot/{injBase}", out gameRootMeta);
            if (!TryMoveGameRootMod(gameRootMeta, injBase, enabled, out moveError))
            {
                moveSuccess = false;
                _logger($"[ERROR] Toggle game-root mod failed: {moveError}");
            }
        }
        else if (isLoose)
        {
            string looseKey = ResolveMetadataKey(metadata, cleanFileName);
            if (string.IsNullOrEmpty(looseKey)) looseKey = NormalizeMetadataKey(cleanFileName);
            if (!metadata.TryGetValue(looseKey, out var looseMeta) || looseMeta == null)
            {
                moveSuccess = false;
                moveError = "Loose pack metadata not found.";
            }
            else if (!TryMoveLoosePackFiles(looseMeta, looseKey, enabled, out moveError))
            {
                moveSuccess = false;
                _logger($"[ERROR] Toggle loose pack failed: {moveError}");
            }
        }
        else if (isStrings)
        {
            if (!TrySetStringModSuffixEnabled(cleanFileName, enabled, out moveError))
            {
                moveSuccess = false;
                _logger($"[ERROR] Toggle string mod failed: {moveError}");
            }
        }
        else if (!isBundle && !isStrings && !isInBundlesFolder)
        {
            string moveKey = ConfigFileMerger.IsRootLooseConfigPath(cleanFileName)
                ? NormalizeMetadataKey(cleanFileName)
                : Path.GetFileName(cleanFileName);
            if (!TryMoveModBetweenActiveAndDisabled(moveKey, enabled, out moveError))
            {
                moveSuccess = false;
                _logger($"[ERROR] Toggle move failed: {moveError}");
            }
        }
        
        if (moveSuccess) {
            if (isGameRootInj)
            {
                MigrateInjectorMetadataKey(metadata, injBase, enabled);
                string stableKey = enabled ? $"GameRoot/{injBase}" : $"Disabled/GameRoot/{injBase}";
                if (!metadata.ContainsKey(stableKey))
                {
                    metadata[stableKey] = new ModMetadata
                    {
                        Name = Path.GetFileNameWithoutExtension(injBase),
                        IsEnabled = enabled,
                        Files = new List<string> { stableKey }
                    };
                }
                else
                {
                    metadata[stableKey].IsEnabled = enabled;
                }
            }
            else if (isLoose)
            {
                string looseKey = ResolveMetadataKey(metadata, cleanFileName);
                if (string.IsNullOrEmpty(looseKey)) looseKey = NormalizeMetadataKey(cleanFileName);
                if (metadata.ContainsKey(looseKey))
                {
                    metadata[looseKey].IsEnabled = enabled;
                    metadata[looseKey].IsLoose = true;
                }
                else
                {
                    metadata[looseKey] = new ModMetadata
                    {
                        Name = SanitizeLoosePackName(looseKey),
                        IsEnabled = enabled,
                        IsLoose = true,
                        Files = new List<string>()
                    };
                }
            }
            else if (!isBundle && !isStrings && !isInBundlesFolder)
            {
                string dataKey = ConfigFileMerger.IsRootLooseConfigPath(cleanFileName)
                    ? NormalizeMetadataKey(cleanFileName)
                    : Path.GetFileName(cleanFileName);
                MigrateDataModMetadataKey(metadata, dataKey, enabled);
                string stableKey = enabled ? NormalizeMetadataKey(dataKey) : $"Disabled/{NormalizeMetadataKey(dataKey)}";
                if (!metadata.ContainsKey(stableKey))
                {
                    string resolved = ResolveMetadataKey(metadata, stableKey);
                    if (!string.IsNullOrEmpty(resolved) &&
                        !string.Equals(resolved, stableKey, StringComparison.OrdinalIgnoreCase) &&
                        metadata.TryGetValue(resolved, out var resolvedMeta) &&
                        resolvedMeta != null)
                    {
                        metadata.Remove(resolved);
                        resolvedMeta.IsEnabled = enabled;
                        if (resolvedMeta.Files == null || resolvedMeta.Files.Count == 0)
                            resolvedMeta.Files = new List<string> { stableKey };
                        metadata[stableKey] = resolvedMeta;
                    }
                    else
                    {
                        metadata[stableKey] = new ModMetadata
                        {
                            Name = Path.GetFileNameWithoutExtension(dataKey),
                            IsEnabled = enabled,
                            Files = new List<string> { stableKey }
                        };
                    }
                }
                else
                {
                    metadata[stableKey].IsEnabled = enabled;
                }
            }
            else if (metadata.ContainsKey(cleanFileName))
            {
                metadata[cleanFileName].IsEnabled = enabled;
            }
            else
            {
                metadata[cleanFileName] = new ModMetadata 
                { 
                    Name = Path.GetFileNameWithoutExtension(cleanFileName),
                    IsEnabled = enabled,
                    Files = new List<string> { cleanFileName }
                };
            }

            string stealthKey = ResolveMetadataKey(metadata, cleanFileName);
            if (string.IsNullOrEmpty(stealthKey)) stealthKey = NormalizeMetadataKey(cleanFileName);
            if (metadata.TryGetValue(stealthKey, out var stealthMeta) && IsStealthShaderCreation(stealthKey, stealthMeta))
            {
                EnsureStealthShaderTag(stealthMeta);
                if (enabled)
                {
                    foreach (var kv in metadata)
                    {
                        if (string.Equals(kv.Key, stealthKey, StringComparison.OrdinalIgnoreCase)) continue;
                        if (kv.Value != null && kv.Value.IsEnabled && IsStealthShaderCreation(kv.Key, kv.Value))
                            kv.Value.IsEnabled = false;
                    }
                }
            }

            if (!deferFlush)
            {
                SaveMetadata(metadata);
                SyncArchiveListToCustomIni();
            }
        } else {
            errorMessage = moveError;
            _logger($"[ERROR] Toggle mod failed: {moveError}");
        }

        return moveSuccess;
    }

    private static IEnumerable<string> EnumerateLooseConfigListKeys(string dataRoot)
    {
        if (string.IsNullOrWhiteSpace(dataRoot) || !Directory.Exists(dataRoot))
            yield break;

        foreach (var path in Directory.GetFiles(dataRoot, "*.*"))
        {
            string ext = Path.GetExtension(path);
            if (!ConfigFileMerger.IsLooseConfigExtension(ext)) continue;
            string name = Path.GetFileName(path);
            if (string.IsNullOrWhiteSpace(name)) continue;
            yield return name;
        }

        foreach (var dir in Directory.GetDirectories(dataRoot))
        {
            string top = Path.GetFileName(dir);
            if (string.IsNullOrWhiteSpace(top) ||
                ConfigFileMerger.KnownDataAssetFolders.Contains(top))
                continue;

            IEnumerable<string> nested;
            try
            {
                nested = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories);
            }
            catch
            {
                continue;
            }

            foreach (var path in nested)
            {
                string ext = Path.GetExtension(path);
                if (!ConfigFileMerger.IsLooseConfigExtension(ext)) continue;
                string rel = Path.GetRelativePath(dataRoot, path).Replace("\\", "/");
                if (!ConfigFileMerger.IsRootLooseConfigPath(rel)) continue;
                yield return rel;
            }
        }
    }

    private static IEnumerable<string> EnumerateDisabledLooseConfigListKeys()
    {
        string root = AppPaths.DisabledModsPath;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            yield break;

        foreach (var path in Directory.GetFiles(root, "*.*"))
        {
            string ext = Path.GetExtension(path);
            if (!ConfigFileMerger.IsLooseConfigExtension(ext)) continue;
            string name = Path.GetFileName(path);
            if (string.IsNullOrWhiteSpace(name)) continue;
            yield return $"Disabled/{name}";
        }

        foreach (var dir in Directory.GetDirectories(root))
        {
            string top = Path.GetFileName(dir);
            if (string.IsNullOrWhiteSpace(top) ||
                string.Equals(top, "Loose", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(top, "GameRoot", StringComparison.OrdinalIgnoreCase) ||
                ConfigFileMerger.KnownDataAssetFolders.Contains(top))
                continue;

            IEnumerable<string> nested;
            try
            {
                nested = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories);
            }
            catch
            {
                continue;
            }

            foreach (var path in nested)
            {
                string ext = Path.GetExtension(path);
                if (!ConfigFileMerger.IsLooseConfigExtension(ext)) continue;
                string rel = Path.GetRelativePath(root, path).Replace("\\", "/");
                if (string.IsNullOrWhiteSpace(rel) ||
                    rel.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!ConfigFileMerger.IsRootLooseConfigPath(rel)) continue;
                yield return $"Disabled/{rel}";
            }
        }
    }

    private void AdoptCreationsIntoSharedFolder(Dictionary<string, ModMetadata> metadata, string dataPath)
    {
        if (string.IsNullOrWhiteSpace(dataPath) || !Directory.Exists(dataPath)) return;
        try
        {
            Directory.CreateDirectory(AppPaths.LiveBundlesPath);
        }
        catch (Exception ex)
        {
            _logger($"[BUNDLE] Could not create the shared Bundles folder: {ex.Message}");
            return;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.GetFiles(dataPath, "*.ba2"))
        {
            string name = Path.GetFileName(path);
            string resolved = ResolveMetadataKey(metadata, name);
            if (string.IsNullOrEmpty(resolved) ||
                !metadata.TryGetValue(resolved, out var meta) ||
                meta == null ||
                !meta.IsBundle)
                continue;

            names.Add(name);
            if (meta.Files == null) continue;
            foreach (var listed in meta.Files)
            {
                string fileName = Path.GetFileName(NormalizeMetadataKey(listed ?? ""));
                if (!string.IsNullOrWhiteSpace(fileName))
                    names.Add(fileName);
            }
        }

        foreach (var name in names)
        {
            bool alreadyShared = false;
            foreach (var dir in AppPaths.CreationBundleDirectories())
            {
                if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, name)))
                {
                    alreadyShared = true;
                    break;
                }
            }
            if (alreadyShared) continue;

            string source = Path.Combine(dataPath, name);
            if (!File.Exists(source)) continue;
            string dest = Path.Combine(AppPaths.LiveBundlesPath, name);
            try
            {
                File.Copy(source, dest, overwrite: false);
                _logger($"[BUNDLE] Copied creation '{name}' into the shared Bundles folder.");
            }
            catch (Exception ex)
            {
                _logger($"[BUNDLE] Could not copy creation '{name}' into the shared Bundles folder: {ex.Message}");
            }
        }
    }

    private void CopyBundleDisplayFromOtherPlatform(
        ModMetadata meta,
        string bundleKey,
        ref Dictionary<string, ModMetadata>? otherPlatformMetadata)
    {
        if (otherPlatformMetadata == null)
        {
            string path = AppPaths.IsPts ? AppPaths.LiveModsMetadataFile : AppPaths.PtsModsMetadataFile;
            otherPlatformMetadata = LoadMetadataFrom(path);
        }

        string resolved = ResolveMetadataKey(otherPlatformMetadata, bundleKey);
        if (string.IsNullOrEmpty(resolved) ||
            !otherPlatformMetadata.TryGetValue(resolved, out var source) ||
            source == null)
            return;

        if (!string.IsNullOrWhiteSpace(source.Name) && source.Name != "Unknown Mod")
            meta.Name = source.Name;
        if (!string.IsNullOrWhiteSpace(source.Author) && source.Author != "Unknown")
            meta.Author = source.Author;
        if (!string.IsNullOrWhiteSpace(source.Details))
            meta.Details = source.Details;
        if (!string.IsNullOrWhiteSpace(source.Version) && source.Version != "1.0")
            meta.Version = source.Version;
        if (!string.IsNullOrWhiteSpace(source.URL))
            meta.URL = source.URL;
        if (!string.IsNullOrWhiteSpace(source.Category) && source.Category != "General")
            meta.Category = source.Category;
        meta.IsBundle = true;
        if ((meta.Files == null || meta.Files.Count == 0) && source.Files != null && source.Files.Count > 0)
            meta.Files = new List<string>(source.Files);
    }

    /// <summary>
    /// Builds the files array shown in the mod list / "Files in this mod" UI.
    /// Omits vanilla game-root DLLs so shipped libraries are not listed as mod contents.
    /// </summary>
    private List<string> FilterModListDisplayFiles(IEnumerable<string>? files)
    {
        return (files ?? Enumerable.Empty<string>())
            .Select(f => NormalizeMetadataKey(f ?? ""))
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Where(f =>
            {
                if (!Path.GetExtension(f).Equals(".dll", StringComparison.OrdinalIgnoreCase))
                    return true;
                return !IsVanillaFile(f);
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public List<ModListItem> GetModsList()
    {
        var cacheKey = GetModsListCacheKey();
        lock (_modsListCacheLock)
        {
            if (_modsListCache != null && string.Equals(_modsListCacheKey, cacheKey, StringComparison.Ordinal))
                return _modsListCache;
        }

        var mods = new List<ModListItem>();
        var metadata = LoadMetadata();
        bool metadataChanged = false;

        string activeDataPath = GetActiveDataPath();
        string activeStringsPath = GetActiveStringsPath();

        if (VirtualModMode)
        {
            EnsureActiveDataFolders();
            EnsureManagedStagingHydrated();
        }

        bool dataPathExists = !string.IsNullOrWhiteSpace(activeDataPath) && Directory.Exists(activeDataPath);
        if (!dataPathExists)
        {
            _logger($"[ERROR] GetModsList: Active data path not found: '{activeDataPath}'");
            _statusReporter("error", $"Data folder not found at: {activeDataPath}. Please check settings.");
        }

        var files = new List<string>();
        if (dataPathExists)
        {
            files.AddRange(Directory.GetFiles(activeDataPath, "*.*")
                .Where(f => f.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".strings", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".dlstrings", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".ilstrings", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileName)!);

            foreach (var configKey in EnumerateLooseConfigListKeys(activeDataPath))
            {
                if (!files.Contains(configKey, StringComparer.OrdinalIgnoreCase))
                    files.Add(configKey);
            }
        }

        foreach (var core in DiscoverCoreIniListPaths())
        {
            if (!files.Contains(core, StringComparer.OrdinalIgnoreCase))
                files.Add(core);

            if (!metadata.ContainsKey(core))
            {
                string coreFileName = Path.GetFileName(core);
                metadata[core] = new ModMetadata
                {
                    Name = coreFileName,
                    IsEnabled = true,
                    Files = new List<string> { core }
                };
                metadataChanged = true;
            }
            else if (metadata[core].Files == null || metadata[core].Files.Count == 0)
            {
                metadata[core].Files = new List<string> { core };
                metadataChanged = true;
            }
        }

        string stringsDir = activeStringsPath;
        var disabledStringKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(stringsDir))
        {
            var seenStringKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.GetFiles(stringsDir, "*.*"))
            {
                if (!TryParseStringModDiskName(Path.GetFileName(path), out string canonical, out bool disabledSuffix))
                    continue;
                string key = $"Strings/{canonical}";
                if (!seenStringKeys.Add(key))
                {
                    if (!disabledSuffix) disabledStringKeys.Remove(key);
                    continue;
                }
                files.Add(key);
                if (disabledSuffix) disabledStringKeys.Add(key);
            }
#if DEBUG
            _logger($"[DEBUG] Found {seenStringKeys.Count} string files in {stringsDir} ({disabledStringKeys.Count} disabled)");
#endif
        }
#if DEBUG
        else
        {
             _logger($"[DEBUG] Strings directory not found: {stringsDir}");
        }
#endif

        if (dataPathExists)
            AdoptCreationsIntoSharedFolder(metadata, activeDataPath);
        var sharedBundleNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var bundleDir in AppPaths.CreationBundleDirectories())
        {
            if (string.IsNullOrEmpty(bundleDir) || !Directory.Exists(bundleDir)) continue;
            foreach (var bundlePath in Directory.GetFiles(bundleDir, "*.ba2"))
                sharedBundleNames.Add(Path.GetFileName(bundlePath));
        }
        try
        {
            if (!Directory.Exists(AppPaths.LiveBundlesPath))
                Directory.CreateDirectory(AppPaths.LiveBundlesPath);
        }
        catch (Exception ex)
        {
            _logger($"[BUNDLE] Could not create the shared Bundles folder: {ex.Message}");
        }

        files.RemoveAll(f =>
            !f.Contains('/') &&
            f.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) &&
            sharedBundleNames.Contains(f));
        var otherBranchMetadata = LoadOtherSteamBranchMetadata();
        foreach (var bundleName in sharedBundleNames)
        {
            string bundleKey = $"Bundles/{bundleName}";
            if (ShouldListCreation(metadata, otherBranchMetadata, bundleKey))
                files.Add(bundleKey);
        }
#if DEBUG
        _logger($"[DEBUG] Found {sharedBundleNames.Count} creation(s) in the shared Bundles folders");
#endif

        if (Directory.Exists(AppPaths.DisabledModsPath))
        {
            var activeFlatNames = new HashSet<string>(
                files.Where(f => !f.Contains('/') &&
                                 (f.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) ||
                                  f.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
                                  f.EndsWith(".esp", StringComparison.OrdinalIgnoreCase))),
                StringComparer.OrdinalIgnoreCase);
            var activeConfigKeys = new HashSet<string>(
                files.Select(NormalizeMetadataKey),
                StringComparer.OrdinalIgnoreCase);

            var dFiles = Directory.GetFiles(AppPaths.DisabledModsPath, "*.*")
                .Where(f => f.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".esp", StringComparison.OrdinalIgnoreCase))
                .Where(f =>
                {
                    string fn = Path.GetFileName(f);
                    return !activeFlatNames.Contains(fn) && !sharedBundleNames.Contains(fn);
                })
                .Select(f => $"Disabled/{Path.GetFileName(f)}")
                .ToList();
            foreach (var configKey in EnumerateDisabledLooseConfigListKeys())
            {
                string cleanCfg = configKey.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
                    ? configKey.Substring("Disabled/".Length)
                    : configKey;
                if (activeConfigKeys.Contains(cleanCfg)) continue;
                if (!dFiles.Any(x => string.Equals(x, configKey, StringComparison.OrdinalIgnoreCase)))
                    dFiles.Add(configKey);
            }
            files.AddRange(dFiles);
#if DEBUG
            _logger($"[DEBUG] Found {dFiles.Count} disabled mod files in {AppPaths.DisabledModsPath}");
#endif
        }

        files.AddRange(DiscoverGameRootInjectorListPaths(metadata));

        Dictionary<string, ModMetadata>? otherPlatformMetadata = AppPaths.IsXbox ? null : otherBranchMetadata;

        var discoveredKeys = new HashSet<string>(
            files.Select(NormalizeMetadataKey).Where(k => !string.IsNullOrWhiteSpace(k)),
            StringComparer.OrdinalIgnoreCase);

        var looseOwnedPaths = BuildLooseOwnedPathSet(metadata, discoveredKeys);
        var bundlePartnerPool = BuildPartnerPoolFromListKeys(files, metadata);

        foreach (var file in files) 
        {
            string normalizedFile = NormalizeMetadataKey(file);
            string fileNameOnly = Path.GetFileName(normalizedFile);
            
            if (!IsGameRootListEntry(normalizedFile) && IsVanillaFile(fileNameOnly)) continue;
            bool ownedByLoosePack =
                looseOwnedPaths.Contains(normalizedFile) || looseOwnedPaths.Contains(fileNameOnly);
            if (ownedByLoosePack && !ConfigFileMerger.IsRootLooseConfigPath(normalizedFile))
                continue;

            bool isSpecialPath =
                normalizedFile.StartsWith("CoreIni/", StringComparison.OrdinalIgnoreCase) ||
                normalizedFile.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase) ||
                normalizedFile.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase) ||
                normalizedFile.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase) ||
                normalizedFile.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase) ||
                normalizedFile.StartsWith("Disabled/GameRoot/", StringComparison.OrdinalIgnoreCase);

            if (!isSpecialPath)
            {
                string siblingKey = normalizedFile.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
                    ? NormalizeMetadataKey(normalizedFile.Substring("Disabled/".Length))
                    : $"Disabled/{NormalizeMetadataKey(normalizedFile)}";

                if (!metadata.ContainsKey(normalizedFile) &&
                    !string.IsNullOrWhiteSpace(siblingKey) &&
                    metadata.ContainsKey(siblingKey) &&
                    !discoveredKeys.Contains(siblingKey))
                {
                    metadata[normalizedFile] = metadata[siblingKey];
                    metadata.Remove(siblingKey);
                    metadataChanged = true;
                }
                else if (metadata.ContainsKey(normalizedFile) &&
                         !string.IsNullOrWhiteSpace(siblingKey) &&
                         metadata.ContainsKey(siblingKey) &&
                         !discoveredKeys.Contains(siblingKey))
                {
                    metadata[normalizedFile] = MergeMetadataEntries(metadata[normalizedFile], metadata[siblingKey]);
                    metadata.Remove(siblingKey);
                    metadataChanged = true;
                }
            }

            string name = Path.GetFileNameWithoutExtension(normalizedFile);
            
            
            string resolvedKey = ResolveMetadataKey(metadata, normalizedFile);
            ModMetadata meta;
            if (!string.IsNullOrEmpty(resolvedKey) && metadata.TryGetValue(resolvedKey, out var resolvedMeta) && resolvedMeta != null) {
                meta = resolvedMeta;
            } else {
                meta = new ModMetadata { Name = name };
                if (normalizedFile.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase)) {
                    meta.IsBundle = true;
                }
            }

            bool lackedNexus = !meta.NexusModId.HasValue;
            bool lackedAuthor = string.IsNullOrWhiteSpace(meta.Author) || meta.Author == "Unknown";
            bool lackedDetails = string.IsNullOrWhiteSpace(meta.Details);
            bool lackedUrl = string.IsNullOrWhiteSpace(meta.URL);
            meta = MergeMissingFieldsFromSiblings(metadata, meta, normalizedFile, fileNameOnly);
            if (!string.IsNullOrEmpty(resolvedKey) && metadata.ContainsKey(resolvedKey))
            {
                metadata[resolvedKey] = meta;
                if ((lackedNexus && meta.NexusModId.HasValue) ||
                    (lackedAuthor && !string.IsNullOrWhiteSpace(meta.Author) && meta.Author != "Unknown") ||
                    (lackedDetails && !string.IsNullOrWhiteSpace(meta.Details)) ||
                    (lackedUrl && !string.IsNullOrWhiteSpace(meta.URL)))
                {
                    metadataChanged = true;
                }
            }


#if DEBUG
            if (!string.IsNullOrEmpty(resolvedKey)) {
                string displayName = (!string.IsNullOrWhiteSpace(meta.Name) && meta.Name.Trim() != "Unknown Mod") ? meta.Name.Trim() : fileNameOnly;
                _logger($"[DEBUG] Recognized mod: {displayName}");
            }
#endif
            
            bool isActuallyEnabled;
            bool isBundle = meta.IsBundle || normalizedFile.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase);
            bool isLoose = meta.IsLoose || normalizedFile.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase);
            
            if (isBundle || isLoose) {
                isActuallyEnabled = meta.IsEnabled;
            } else if (disabledStringKeys.Contains(normalizedFile)) {
                isActuallyEnabled = false;
                if (meta.IsEnabled) meta.IsEnabled = false;
            } else {
                isActuallyEnabled = !normalizedFile.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase);
                
                if (meta.IsEnabled != isActuallyEnabled) {
                    meta.IsEnabled = isActuallyEnabled;
                }
            }

            if (string.IsNullOrWhiteSpace(resolvedKey) &&
                normalizedFile.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
            {
                CopyBundleDisplayFromOtherPlatform(meta, normalizedFile, ref otherPlatformMetadata);
                metadataChanged = true;
            }

            if (string.IsNullOrWhiteSpace(resolvedKey))
            {
                var minimal = new ModMetadata
                {
                    Name = (!string.IsNullOrWhiteSpace(meta.Name) && meta.Name.Trim() != "Unknown Mod")
                        ? meta.Name.Trim()
                        : Path.GetFileNameWithoutExtension(fileNameOnly).Trim(),
                    IsEnabled = isActuallyEnabled,
                    IsBundle = isBundle,
                    IsLoose = isLoose,
                    LoadOrder = meta.LoadOrder,
                    Details = meta.Details ?? "",
                    Author = meta.Author,
                    Version = meta.Version,
                    URL = meta.URL,
                    Category = meta.Category,
                    Files = (meta.Files != null && meta.Files.Count > 0) ? meta.Files : new List<string> { normalizedFile }
                };
                if (!metadata.ContainsKey(normalizedFile))
                {
                    metadata[normalizedFile] = minimal;
                    metadataChanged = true;
                }
                else if (metadata[normalizedFile].Files == null || metadata[normalizedFile].Files.Count == 0)
                {
                    metadata[normalizedFile].Files = minimal.Files;
                    metadataChanged = true;
                }
                else
                {
                    if ((normalizedFile.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) ||
                         normalizedFile.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                         normalizedFile.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) &&
                        !(normalizedFile.StartsWith("CoreIni/", StringComparison.OrdinalIgnoreCase) ||
                          normalizedFile.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase) ||
                          normalizedFile.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase) ||
                          normalizedFile.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase) ||
                          normalizedFile.StartsWith("Disabled/GameRoot/", StringComparison.OrdinalIgnoreCase)))
                    {
                        metadata[normalizedFile].Files ??= new List<string>();
                        if (!metadata[normalizedFile].Files.Any(f =>
                                string.Equals(NormalizeMetadataKey(f ?? ""), normalizedFile, StringComparison.OrdinalIgnoreCase)))
                        {
                            metadata[normalizedFile].Files.Add(normalizedFile);
                            metadataChanged = true;
                        }
                    }
                }

                if (meta.Files == null || meta.Files.Count == 0)
                {
                    meta.Files = new List<string> { normalizedFile };
                }
            }
            
            string resolvedDisplayName = (!string.IsNullOrWhiteSpace(meta.Name) && meta.Name.Trim() != "Unknown Mod")
                ? meta.Name.Trim()
                : Path.GetFileNameWithoutExtension(fileNameOnly).Trim();

            string displayVersion = !string.IsNullOrWhiteSpace(meta.NexusFileVersion)
                ? meta.NexusFileVersion.Trim()
                : (!string.IsNullOrWhiteSpace(meta.Version) && meta.Version != "1.0" ? meta.Version.Trim() : meta.Version);

            mods.Add(new ModListItem {
                originalName = normalizedFile, 
                name = resolvedDisplayName,
                author = meta.Author ?? "",
                version = displayVersion ?? "",
                details = meta.Details ?? "",
                status = isActuallyEnabled ? "enabled" : "disabled",
                type = isLoose
                    ? ResolvePackedModListType(meta, normalizedFile)
                    : Path.GetExtension(normalizedFile).ToLower().Replace(".", ""),
                isBundle = isBundle,
                isLoose = isLoose && FilesHavePackableLooseAssets(meta.Files),
                loadOrder = meta.LoadOrder,
                url = meta.URL ?? "",
                nexusModId = meta.NexusModId,
                nexusFileId = meta.NexusFileId,
                nexusFileVersion = meta.NexusFileVersion ?? "",
                nexusFileUploaded = meta.NexusFileUploaded,
                files = FilterModListDisplayFiles(meta.Files),
                bundlePartners = GetBundlePartnersForList(normalizedFile, isBundle, isLoose, bundlePartnerPool, metadata)
            });
        }

        var existingOriginalNames = new HashSet<string>(mods.Select(m => m.originalName), StringComparer.OrdinalIgnoreCase);

        foreach (var kvp in metadata)
        {
            string looseKey = NormalizeMetadataKey(kvp.Key);
            if (string.IsNullOrWhiteSpace(looseKey)) continue;
            bool isLooseEntry = (kvp.Value?.IsLoose == true) ||
                                looseKey.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase);
            if (!isLooseEntry || kvp.Value == null) continue;
            if (!existingOriginalNames.Add(looseKey))
                continue;

            var meta = kvp.Value;
            meta.IsLoose = true;
            string resolvedDisplayName = (!string.IsNullOrWhiteSpace(meta.Name) && meta.Name.Trim() != "Unknown Mod")
                ? meta.Name.Trim()
                : SanitizeLoosePackName(looseKey);
            string displayVersion = !string.IsNullOrWhiteSpace(meta.NexusFileVersion)
                ? meta.NexusFileVersion.Trim()
                : (!string.IsNullOrWhiteSpace(meta.Version) && meta.Version != "1.0" ? meta.Version.Trim() : meta.Version);

            bool showAsLoose = FilesHavePackableLooseAssets(meta.Files) || FilesAreOnlyStringMods(meta.Files);
            mods.Add(new ModListItem {
                originalName = looseKey,
                name = resolvedDisplayName,
                author = meta.Author ?? "",
                version = displayVersion ?? "",
                details = meta.Details ?? "",
                status = meta.IsEnabled ? "enabled" : "disabled",
                type = ResolvePackedModListType(meta, looseKey),
                isBundle = false,
                isLoose = showAsLoose,
                loadOrder = meta.LoadOrder,
                url = meta.URL ?? "",
                nexusModId = meta.NexusModId,
                nexusFileId = meta.NexusFileId,
                nexusFileVersion = meta.NexusFileVersion ?? "",
                nexusFileUploaded = meta.NexusFileUploaded,
                files = FilterModListDisplayFiles(meta.Files)
            });
        }

        if (metadataChanged)
        {
            SaveMetadata(metadata);
        }

        SyncEnabledStealthShader();

        mods = mods.OrderBy(m => m.loadOrder).ThenBy(m => m.name, StringComparer.OrdinalIgnoreCase).ToList();

        lock (_modsListCacheLock)
        {
            _modsListCache = mods;
            _modsListCacheKey = cacheKey;
        }

        return mods;
    }

    private static IEnumerable<string> DiscoverCoreIniListPaths()
    {
        var results = new List<string>();
        try
        {
            GameConfigManager.EnsureF76AddToOverlayStubs();

            string docs = AppPaths.DocumentsPath;
            if (!string.IsNullOrWhiteSpace(docs))
            {
                string custom = AppPaths.CustomIniPath;
                if (!string.IsNullOrWhiteSpace(custom))
                    results.Add($"CoreIni/{Path.GetFileName(custom)}");

                string prefs = AppPaths.PrefsIniPath;
                if (!string.IsNullOrWhiteSpace(prefs))
                    results.Add($"CoreIni/{Path.GetFileName(prefs)}");
            }

            foreach (var overlayName in AppPaths.F76AddToOverlayFileNames)
                results.Add($"CoreIni/{overlayName}");
        }
        catch
        {
        }
        return results;
    }

    public List<string> GetEnabledModPaths()
    {
        var metadata = LoadMetadata();
        var paths = new List<string>();
#if DEBUG
        _logger($"[DEBUG] GetEnabledModPaths: Metadata count: {metadata.Count}");
#endif
        foreach (var kvp in metadata)
        {
            if (kvp.Value.IsEnabled)
            {
#if DEBUG
                _logger($"[DEBUG] Mod Enabled: '{kvp.Key}' (Title: {kvp.Value.Name})");
#endif
                if (kvp.Value.Files != null && kvp.Value.Files.Count > 0)
                {
                    foreach(var f in kvp.Value.Files) {
                        string full = GetFullPath(f);
                        paths.Add(full);
#if DEBUG
                        _logger($"[DEBUG]   -> Adding File: {full} (Exists: {File.Exists(full)})");
#endif
                    }
                }
                else
                {
                    string full = GetFullPath(kvp.Key);
                    paths.Add(full);
#if DEBUG
                    _logger($"[DEBUG]   -> Adding Key Path: {full} (Exists: {File.Exists(full)})");
#endif
                }
            }
        }
        var result = paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
#if DEBUG
        _logger($"[DEBUG] GetEnabledModPaths: Returning {result.Count} unique existent paths.");
#endif
        return result;
    }

    private static bool IsWinRarFamilyExe(string executablePath)
    {
        string name = Path.GetFileName(executablePath);
        return name.Equals("unrar.exe", StringComparison.OrdinalIgnoreCase)
               || name.Equals("rar.exe", StringComparison.OrdinalIgnoreCase)
               || name.Equals("winrar.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static string? RegistryValueToExpandedString(object? value)
    {
        if (value == null) return null;
        string? s = value as string ?? Convert.ToString(value);
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = Environment.ExpandEnvironmentVariables(s.Trim().Trim('"'));
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    private static object? ReadRegistryKeyDefaultValue(RegistryKey key)
    {
        return key.GetValue("") ?? key.GetValue(null);
    }

    private static string? NormalizeToExistingFilePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            path = path.Trim();
            if (!Path.IsPathRooted(path)) return null;
            return File.Exists(path) ? Path.GetFullPath(path) : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? TryReadAppPathsDefaultExe(RegistryKey hive, string subKey)
    {
        using var k = hive.OpenSubKey(subKey);
        if (k == null) return null;
        string? raw = RegistryValueToExpandedString(ReadRegistryKeyDefaultValue(k));
        return NormalizeToExistingFilePath(raw);
    }

    private static string? FirstWinRarCliInDirectory(string? directory)
    {
        if (string.IsNullOrEmpty(directory)) return null;
        foreach (var name in new[] { "UnRAR.exe", "Rar.exe", "WinRAR.exe" })
        {
            string p = Path.Combine(directory, name);
            if (File.Exists(p)) return Path.GetFullPath(p);
        }
        return null;
    }

    private static string? WinRarPickFromResolvedExe(string? resolvedExePath)
    {
        if (resolvedExePath == null) return null;
        string exeName = Path.GetFileName(resolvedExePath);
        if (exeName.Equals("WinRAR.exe", StringComparison.OrdinalIgnoreCase))
        {
            string? pick = FirstWinRarCliInDirectory(Path.GetDirectoryName(resolvedExePath));
            return pick ?? resolvedExePath;
        }
        if (exeName.Equals("UnRAR.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("Rar.exe", StringComparison.OrdinalIgnoreCase))
            return resolvedExePath;
        return null;
    }

    private static string? TryParseShellOpenCommandToWinRarExe(object? cmdVal)
    {
        string? cmd = RegistryValueToExpandedString(cmdVal);
        if (string.IsNullOrWhiteSpace(cmd)) return null;
        cmd = cmd.Trim();
        if (cmd.Length >= 2 && cmd[0] == '"')
        {
            int end = cmd.IndexOf('"', 1);
            if (end > 1)
            {
                string candidate = cmd.Substring(1, end - 1);
                return NormalizeToExistingFilePath(candidate);
            }
        }

        int space = cmd.IndexOf(' ', StringComparison.Ordinal);
        string first = space > 0 ? cmd.Substring(0, space) : cmd;
        return NormalizeToExistingFilePath(first);
    }

    private static string? EnumerateAppPathsForWinRarFamily(RegistryKey hive, string appPathsSubKey)
    {
        using var apps = hive.OpenSubKey(appPathsSubKey);
        if (apps == null) return null;
        foreach (var subName in apps.GetSubKeyNames())
        {
            if (subName.IndexOf("rar", StringComparison.OrdinalIgnoreCase) < 0) continue;
            string? exePath = TryReadAppPathsDefaultExe(hive, $"{appPathsSubKey}\\{subName}");
            string? pick = WinRarPickFromResolvedExe(exePath);
            if (pick != null) return pick;
        }
        return null;
    }

    private static string? TryWinRarFromClassesRootOpenCommand()
    {
        string[] keys =
        {
            @"WinRAR\shell\open\command",
            @"Applications\WinRAR.exe\shell\open\command"
        };
        foreach (var rel in keys)
        {
            using var k = Registry.ClassesRoot.OpenSubKey(rel);
            if (k == null) continue;
            string? winRar = TryParseShellOpenCommandToWinRarExe(ReadRegistryKeyDefaultValue(k));
            string? pick = WinRarPickFromResolvedExe(winRar);
            if (pick != null) return pick;
        }

        foreach (var rel in keys)
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Classes\" + rel);
            if (k == null) continue;
            string? winRar = TryParseShellOpenCommandToWinRarExe(ReadRegistryKeyDefaultValue(k));
            string? pick = WinRarPickFromResolvedExe(winRar);
            if (pick != null) return pick;
        }

        return null;
    }

    public static string? AutoDetectSevenZipExecutable()
    {
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            foreach (var sub7 in new[] { @"SOFTWARE\7-Zip", @"SOFTWARE\WOW6432Node\7-Zip" })
            {
                using var k = hive.OpenSubKey(sub7);
                if (k == null) continue;
                foreach (var valueName in new[] { "Path64", "Path" })
                {
                    string? folder = RegistryValueToExpandedString(k.GetValue(valueName));
                    if (string.IsNullOrWhiteSpace(folder)) continue;
                    folder = folder.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string seven = Path.Combine(folder, "7z.exe");
                    if (File.Exists(seven)) return Path.GetFullPath(seven);
                }
            }
        }

        string[] appPathsRoots =
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths"
        };
        string[] app7zNames = { "7zFM.exe", "7zG.exe", "7z.exe" };
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            foreach (var root in appPathsRoots)
            {
                foreach (var name in app7zNames)
                {
                    string? full = TryReadAppPathsDefaultExe(hive, $@"{root}\{name}");
                    if (full == null) continue;
                    string? exeDir = Path.GetDirectoryName(full);
                    if (exeDir == null) continue;
                    string seven = Path.Combine(exeDir, "7z.exe");
                    if (File.Exists(seven)) return Path.GetFullPath(seven);
                }
            }
        }

        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            foreach (var root in appPathsRoots)
            {
                using var apps = hive.OpenSubKey(root);
                if (apps == null) continue;
                foreach (var subName in apps.GetSubKeyNames())
                {
                    if (!subName.StartsWith("7z", StringComparison.OrdinalIgnoreCase)) continue;
                    string? full = TryReadAppPathsDefaultExe(hive, $@"{root}\{subName}");
                    if (full == null) continue;
                    string? exeDir = Path.GetDirectoryName(full);
                    if (exeDir == null) continue;
                    string seven = Path.Combine(exeDir, "7z.exe");
                    if (File.Exists(seven)) return Path.GetFullPath(seven);
                }
            }
        }

        var fallbacks = new List<string>();
        try
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(pf))
            {
                fallbacks.Add(Path.Combine(pf, "7-Zip", "7z.exe"));
                fallbacks.Add(Path.Combine(pf, "7-Zip", "7zG.exe"));
            }
            if (!string.IsNullOrEmpty(pfx86))
            {
                fallbacks.Add(Path.Combine(pfx86, "7-Zip", "7z.exe"));
                fallbacks.Add(Path.Combine(pfx86, "7-Zip", "7zG.exe"));
            }
        }
        catch { }

        fallbacks.Add(@"C:\Program Files\7-Zip\7z.exe");
        fallbacks.Add(@"C:\Program Files\7-Zip\7zG.exe");
        fallbacks.Add(@"C:\Program Files (x86)\7-Zip\7z.exe");
        fallbacks.Add(@"C:\Program Files (x86)\7-Zip\7zG.exe");

        foreach (var p in fallbacks.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(p)) return Path.GetFullPath(p);
        }
        return null;
    }

    public static string? AutoDetectRarExtractorExecutable()
    {
        string[] appPathSubKeys =
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\WinRAR.exe",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\WinRAR.exe",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\UnRAR.exe",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\UnRAR.exe",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\Rar.exe",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\Rar.exe"
        };

        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            foreach (var sub in appPathSubKeys)
            {
                string? full = TryReadAppPathsDefaultExe(hive, sub);
                string? pick = WinRarPickFromResolvedExe(full);
                if (pick != null) return pick;
            }
        }

        string[] appPathsRoots =
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths"
        };
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            foreach (var root in appPathsRoots)
            {
                string? fromEnum = EnumerateAppPathsForWinRarFamily(hive, root);
                if (fromEnum != null) return fromEnum;
            }
        }

        string? fromShell = TryWinRarFromClassesRootOpenCommand();
        if (fromShell != null) return fromShell;

        var winRarDirs = new List<string>();
        try
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(pf)) winRarDirs.Add(Path.Combine(pf, "WinRAR"));
            if (!string.IsNullOrEmpty(pfx86)) winRarDirs.Add(Path.Combine(pfx86, "WinRAR"));
        }
        catch { }

        winRarDirs.Add(@"C:\Program Files\WinRAR");
        winRarDirs.Add(@"C:\Program Files (x86)\WinRAR");

        foreach (var dir in winRarDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string? pick = FirstWinRarCliInDirectory(dir);
            if (pick != null) return pick;
        }

        return null;
    }

    private string? ResolveSevenZipExecutable()
    {
        if (!string.IsNullOrWhiteSpace(SevenZipPath) && File.Exists(SevenZipPath.Trim()))
            return Path.GetFullPath(SevenZipPath.Trim());

        string? d = AutoDetectSevenZipExecutable();
        if (d != null) _logger($"[IMPORT] Auto-detected 7-Zip: {d}");
        return d;
    }

    private string? ResolveRarExtractorExecutable()
    {
        if (!string.IsNullOrWhiteSpace(RarExtractorPath) && File.Exists(RarExtractorPath.Trim()))
            return Path.GetFullPath(RarExtractorPath.Trim());

        string? rar = AutoDetectRarExtractorExecutable();

        bool rarIsGuiOnly = rar != null &&
            Path.GetFileName(rar).Equals("WinRAR.exe", StringComparison.OrdinalIgnoreCase);
        if (rar != null && !rarIsGuiOnly)
        {
            _logger($"[IMPORT] Auto-detected WinRAR/RAR CLI: {rar}");
            return rar;
        }

        string? seven = ResolveSevenZipExecutable();
        if (seven != null)
        {
            _logger($"[IMPORT] Using 7-Zip to extract .rar: {seven}");
            return seven;
        }

        if (rar != null)
        {
            _logger($"[IMPORT] No CLI extractor found; falling back to WinRAR GUI for .rar: {rar}");
            return rar;
        }

        return null;
    }

    private bool TryExtractArchiveToDirectory(string archivePath, string ext, string targetDir, out string error)
    {
        error = "";
        string fileName = Path.GetFileName(archivePath);
        try
        {
            if (ext == ".zip")
            {
                _logger($"[IMPORT] Extracting ZIP: {fileName}");
                System.IO.Compression.ZipFile.ExtractToDirectory(archivePath, targetDir, overwriteFiles: true);
                return true;
            }

            bool isRar = ext == ".rar";
            string? toolExe = isRar ? ResolveRarExtractorExecutable() : ResolveSevenZipExecutable();
            if (string.IsNullOrEmpty(toolExe))
            {
                error = isRar
                    ? "Can't extract this .rar: no archive tool found. Install 7-Zip or WinRAR, then re-import (or set the path under Settings → Installation Paths). 7-Zip is the easiest option and also handles .rar."
                    : "7-Zip not found. Install 7-Zip or set the path under Settings → Installation Paths (it is usually auto-detected).";
                _logger(isRar
                    ? "[ERROR] No .rar extractor found (settings, WinRAR/UnRAR, and 7-Zip all unavailable)."
                    : "[ERROR] 7-Zip executable not found (settings + default locations).");
                return false;
            }

            _logger($"[IMPORT] Extracting {(isRar ? "RAR" : "7z")} archive: {fileName} using {toolExe}");
            string tempInputFile = Path.Combine(targetDir, "input_archive" + ext);
            File.Copy(archivePath, tempInputFile, true);
            int exitCode = RunArchiveExtractor(toolExe, tempInputFile, targetDir, out string toolOutput);
            if (exitCode != 0)
            {
                _logger($"[ERROR] {(isRar ? "RAR" : "7z")} extraction exit code {exitCode} for {fileName} using {Path.GetFileName(toolExe)}. Tool output: {toolOutput}");
                error = isRar
                    ? $"RAR extraction failed (code {exitCode}). Check the archive and your RAR/7-Zip tool path in Settings."
                    : $"7-Zip extraction failed (code {exitCode}). Check the archive and your 7-Zip path in Settings.";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            _logger($"[ERROR] Archive extraction failed for {fileName}: {ex.Message}");
            error = $"Archive extraction failed: {ex.Message}";
            return false;
        }
    }

    private static int RunArchiveExtractor(string executablePath, string archivePath, string extractToDir, out string output)
    {
        string args;
        if (IsWinRarFamilyExe(executablePath))
        {
            string dest = extractToDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            dest += Path.DirectorySeparatorChar;
            args = $"x -y \"{archivePath}\" \"{dest}\"";
        }
        else
        {
            args = $"x \"{archivePath}\" -o\"{extractToDir}\" -y";
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var p = Process.Start(startInfo);
        if (p == null) { output = ""; return -1; }

        var stdoutTask = p.StandardOutput.ReadToEndAsync();
        var stderrTask = p.StandardError.ReadToEndAsync();
        p.WaitForExit();

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        output = string.Join(
            Environment.NewLine,
            new[] { stdout, stderr }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return p.ExitCode;
    }

    private static readonly HashSet<string> KnownDataFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "meshes", "textures", "materials", "scripts", "sound", "sounds", "music", "strings",
        "interface", "programs", "video", "lodsettings", "facegen", "misc", "shadersfx",
        "vis", "geo", "terrain", "grass",
        "modsdata", "moddata", "configuration",
        "xscal"
    };

    private static readonly HashSet<string> ManagedFlatExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ba2", ".esm", ".esp", ".strings", ".dlstrings", ".ilstrings", ".ini", ".json", ".txt", ".toml"
    };

    private static readonly HashSet<string> ArchiveContainerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar"
    };

    private static readonly HashSet<string> KnownAssetExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".nif", ".dds", ".bgem", ".bgsm", ".hkx", ".pex", ".psc", ".wav", ".xwm", ".fuz", ".lip",
        ".swf", ".gfx", ".seq", ".lod", ".bto", ".btr", ".dlod", ".tri", ".sst", ".cmp", ".csc",
        ".gid", ".uvd", ".ttf", ".otf", ".xml", ".yml", ".yaml"
    };

    private static readonly HashSet<string> JunkFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "thumbs.db", "desktop.ini", ".ds_store", "moduleconfig.xml",
        "readme.txt", "readme.md", "license.txt", "license.md", "changelog.txt", "changelog.md"
    };

    private static bool IsImportJunkPath(string relativePath)
    {
        string norm = (relativePath ?? "").Replace("\\", "/").Trim().TrimStart('/');
        if (string.IsNullOrWhiteSpace(norm)) return true;
        var parts = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(p => p.Equals("fomod", StringComparison.OrdinalIgnoreCase))) return true;
        string fileName = parts.Length > 0 ? parts[^1] : "";
        if (JunkFileNames.Contains(fileName)) return true;
        if (fileName.Equals("ModuleConfig.xml", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool IsManagedFlatExtension(string ext) =>
        ManagedFlatExtensions.Contains(ext ?? "");

    /// <summary>
    /// True for plugin DLLs that belong under Data\XSCAL (e.g. XSCAL/Plugins/Foo.dll).
    /// Game-root injectors (dxgi.dll / d3d11.dll) and other DLLs are not included.
    /// </summary>
    private static bool IsXscalPluginDll(string? relativePath)
    {
        string norm = NormalizeStaticRel(relativePath);
        if (string.IsNullOrWhiteSpace(norm)) return false;
        if (!Path.GetExtension(norm).Equals(".dll", StringComparison.OrdinalIgnoreCase)) return false;
        return norm.StartsWith("XSCAL/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLooseAssetRelativePath(string relativePath)
    {
        string norm = NormalizeStaticRel(relativePath);
        if (string.IsNullOrWhiteSpace(norm) || IsImportJunkPath(norm)) return false;
        string ext = Path.GetExtension(norm);
        if (ext.Equals(".dll", StringComparison.OrdinalIgnoreCase))
            return IsXscalPluginDll(norm);
        if (ArchiveContainerExtensions.Contains(ext)) return false;
        if (norm.Contains('/')) return true;
        return KnownAssetExtensions.Contains(ext);
    }

    private static string NormalizeStaticRel(string relativePath) =>
        (relativePath ?? "").Replace("\\", "/").Trim().TrimStart('/');

    private static string SanitizeLoosePackName(string displayName)
    {
        string name = Path.GetFileNameWithoutExtension(displayName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name)) name = "LooseMod";
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        name = name.Replace(' ', '_').Replace('+', '_');
        while (name.Contains("__")) name = name.Replace("__", "_");
        return name.Trim('_');
    }

    private static string MakeLooseMetadataKey(string displayName) =>
        $"Loose/{SanitizeLoosePackName(displayName)}";

    private static string GetLoosePackSafeKey(string metadataKey)
    {
        string key = NormalizeStaticRel(metadataKey);
        if (key.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))
            key = key.Substring("Loose/".Length);
        return SanitizeLoosePackName(key);
    }

    internal static List<(string AbsolutePath, string RelativePath)> CollectNormalizedExtractedFiles(string rootDir) =>
        CollectNormalizedExtractedFiles(rootDir, out _);

    internal static List<(string AbsolutePath, string RelativePath)> CollectNormalizedExtractedFiles(
        string rootDir,
        out List<string> emptyDirectories)
    {
        var result = new List<(string, string)>();
        emptyDirectories = new List<string>();
        if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir)) return result;

        string rootFull = Path.GetFullPath(rootDir);
        var allFiles = Directory.GetFiles(rootDir, "*.*", SearchOption.AllDirectories)
            .Where(f =>
            {
                string name = Path.GetFileName(f);
                if (name.StartsWith("input_archive", StringComparison.OrdinalIgnoreCase)) return false;
                string e = Path.GetExtension(f);
                if (ArchiveContainerExtensions.Contains(e)) return false;
                return true;
            })
            .ToList();

        var rels = allFiles
            .Select(f =>
            {
                string rel = Path.GetRelativePath(rootFull, f).Replace("\\", "/");
                return (AbsolutePath: f, RelativePath: rel);
            })
            .Where(t => !IsImportJunkPath(t.RelativePath))
            .ToList();

        var dirRels = Directory.GetDirectories(rootDir, "*", SearchOption.AllDirectories)
            .Where(d => !Directory.EnumerateFileSystemEntries(d).Any())
            .Select(d => Path.GetRelativePath(rootFull, d).Replace("\\", "/"))
            .Where(d => !d.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Any(p => p.Equals("fomod", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (rels.Count == 0) return result;

        var topSegments = rels
            .Select(t => t.RelativePath.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "")
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // A lone top-level *file* (e.g. an archive holding only XSFE.dll) is not a wrapper folder.
        bool topSegmentIsFile = topSegments.Count == 1 &&
            rels.Any(t => string.Equals(t.RelativePath, topSegments[0], StringComparison.OrdinalIgnoreCase));

        if (topSegments.Count == 1 &&
            !topSegmentIsFile &&
            !KnownDataFolderNames.Contains(topSegments[0]) &&
            !IsManagedFlatExtension(Path.GetExtension(topSegments[0])))
        {
            string wrapper = topSegments[0] + "/";
            bool allUnderWrapper = rels.All(t =>
                t.RelativePath.StartsWith(wrapper, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.RelativePath, topSegments[0], StringComparison.OrdinalIgnoreCase));
            if (allUnderWrapper)
            {
                rels = rels
                    .Where(t => t.RelativePath.StartsWith(wrapper, StringComparison.OrdinalIgnoreCase))
                    .Select(t => (t.AbsolutePath, RelativePath: t.RelativePath.Substring(wrapper.Length)))
                    .Where(t => !string.IsNullOrWhiteSpace(t.RelativePath))
                    .ToList();
                dirRels = dirRels
                    .Select(d => d.StartsWith(wrapper, StringComparison.OrdinalIgnoreCase) ? d.Substring(wrapper.Length) : d)
                    .ToList();
            }
        }

        rels = rels
            .Select(t =>
            {
                string rel = t.RelativePath;
                if (rel.StartsWith("Data/", StringComparison.OrdinalIgnoreCase))
                    rel = rel.Substring("Data/".Length);
                return (t.AbsolutePath, RelativePath: rel);
            })
            .Where(t => !string.IsNullOrWhiteSpace(t.RelativePath) && !IsImportJunkPath(t.RelativePath))
            .ToList();

        emptyDirectories = dirRels
            .Select(d => d.StartsWith("Data/", StringComparison.OrdinalIgnoreCase) ? d.Substring("Data/".Length) : d)
            .Where(d => !d.Equals("Data", StringComparison.OrdinalIgnoreCase) &&
                        ConfigFileMerger.IsNonAssetDataDirectory(d))
            .Select(NormalizeMetadataKey)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        result.AddRange(rels);
        return result;
    }

    private List<string> EnsureModDirectories(string dataRoot, IEnumerable<string>? directories)
    {
        var created = new List<string>();
        if (string.IsNullOrWhiteSpace(dataRoot) || directories == null) return created;

        string rootFull = Path.GetFullPath(dataRoot);
        foreach (var raw in directories)
        {
            string rel = NormalizeMetadataKey(raw ?? "").Trim('/');
            if (!ConfigFileMerger.IsNonAssetDataDirectory(rel)) continue;

            string full = Path.GetFullPath(Path.Combine(rootFull, rel.Replace("/", "\\")));
            if (!full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;

            try
            {
                if (!Directory.Exists(full))
                {
                    Directory.CreateDirectory(full);
                    _logger($"[DEPLOY] Created mod folder: {rel}");
                }
                created.Add(rel);
            }
            catch (Exception ex)
            {
                _logger($"[ERROR] Failed to create mod folder '{rel}': {ex.Message}");
            }
        }
        return created;
    }

    private static bool IsConfigListKey(string key)
    {
        string rel = NormalizeStaticRel(key);
        return ConfigFileMerger.IsLooseConfigExtension(Path.GetExtension(rel)) &&
               ConfigFileMerger.IsRootLooseConfigPath(rel);
    }

    private static bool IsNestedLooseConfig(string relativePath)
    {
        string norm = NormalizeStaticRel(relativePath);
        return norm.Contains('/') && ConfigFileMerger.IsRootLooseConfigPath(norm);
    }

    private bool TreeHasLooseAssets(IEnumerable<(string AbsolutePath, string RelativePath)> files) =>
        files.Any(t => IsLooseAssetRelativePath(t.RelativePath) && !IsNestedLooseConfig(t.RelativePath));

    private static readonly HashSet<string> GameRootCompanionConfigExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ini", ".toml", ".json"
    };

    /// <summary>
    /// Result of splitting an extracted mod tree into a game-folder DLL mod and everything else.
    /// </summary>
    internal sealed class GameRootSplit
    {
        public string? PrimaryAbsolutePath { get; set; }
        public string? PrimaryName { get; set; }
        /// <summary>Files installed beside the primary DLL (configs, extra non-injector DLLs).</summary>
        public List<(string AbsolutePath, string FileName)> Companions { get; } = new();
        /// <summary>Extra dxgi.dll / d3d11.dll in the same archive; each gets its own row.</summary>
        public List<(string AbsolutePath, string FileName)> ExtraInjectors { get; } = new();
        /// <summary>Files that keep going through the normal Data import.</summary>
        public List<(string AbsolutePath, string RelativePath)> Rest { get; } = new();
        /// <summary>Files ignored because they are not mod files (readme-style text, images, ...).</summary>
        public List<string> Skipped { get; } = new();
        public bool HasGameRootMod => !string.IsNullOrEmpty(PrimaryName);
    }

    /// <summary>
    /// Root-level DLLs in a mod archive belong beside Fallout76.exe. When the archive holds nothing
    /// else that installs into Data, every root-level config goes with the DLL; otherwise only configs
    /// named after one of the DLLs do (e.g. XSFE.ini next to XSFE.dll).
    /// </summary>
    internal static GameRootSplit SplitGameRootFiles(IEnumerable<(string AbsolutePath, string RelativePath)> normalized)
    {
        var split = new GameRootSplit();
        var all = normalized.ToList();

        static bool IsRoot(string rel) => !NormalizeStaticRel(rel).Contains('/');
        static bool IsDll(string rel) => Path.GetExtension(rel).Equals(".dll", StringComparison.OrdinalIgnoreCase);

        var rootDlls = all
            .Where(t => IsRoot(t.RelativePath) && IsDll(t.RelativePath))
            .OrderBy(t => NormalizeStaticRel(t.RelativePath), StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (rootDlls.Count == 0)
        {
            split.Rest.AddRange(all);
            return split;
        }

        int primaryIndex = rootDlls.FindIndex(t => !IsGameRootInjectorName(Path.GetFileName(NormalizeStaticRel(t.RelativePath))));
        if (primaryIndex < 0) primaryIndex = 0;
        split.PrimaryAbsolutePath = rootDlls[primaryIndex].AbsolutePath;
        split.PrimaryName = Path.GetFileName(NormalizeStaticRel(rootDlls[primaryIndex].RelativePath));

        var dllBaseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rootDlls.Count; i++)
        {
            string name = Path.GetFileName(NormalizeStaticRel(rootDlls[i].RelativePath));
            dllBaseNames.Add(Path.GetFileNameWithoutExtension(name));
            if (i == primaryIndex) continue;
            if (IsGameRootInjectorName(name))
                split.ExtraInjectors.Add((rootDlls[i].AbsolutePath, name));
            else
                split.Companions.Add((rootDlls[i].AbsolutePath, name));
        }

        var others = all.Where(t => !(IsRoot(t.RelativePath) && IsDll(t.RelativePath))).ToList();

        static bool IsDataContent(string rel)
        {
            string norm = NormalizeStaticRel(rel);
            string ext = Path.GetExtension(norm);
            if (!norm.Contains('/'))
                return IsManagedFlatExtension(ext) && !ConfigFileMerger.IsLooseConfigExtension(ext);
            return IsLooseAssetRelativePath(norm) || IsNestedLooseConfig(norm) || IsManagedFlatExtension(ext);
        }

        bool pureGameRootMod = !others.Any(t => IsDataContent(t.RelativePath));

        foreach (var t in others)
        {
            string norm = NormalizeStaticRel(t.RelativePath);
            string name = Path.GetFileName(norm);
            bool rootConfig = IsRoot(norm) && GameRootCompanionConfigExtensions.Contains(Path.GetExtension(norm));

            if (rootConfig && (pureGameRootMod || dllBaseNames.Contains(Path.GetFileNameWithoutExtension(name))))
                split.Companions.Add((t.AbsolutePath, name));
            else if (pureGameRootMod)
                split.Skipped.Add(norm);
            else
                split.Rest.Add(t);
        }

        return split;
    }

    /// <summary>Installs the game-folder part of <paramref name="split"/>. Returns true when anything was installed.</summary>
    private bool InstallGameRootSplit(
        string displayName,
        GameRootSplit split,
        Dictionary<string, ModMetadata> metadata,
        List<string> importedKeys)
    {
        if (!split.HasGameRootMod) return false;

        foreach (var skipped in split.Skipped)
            _logger($"[IMPORT] Skipped non-mod file in {displayName}: {skipped}");

        bool installed = InstallGameRootMod(
            split.PrimaryAbsolutePath!, split.PrimaryName!, split.Companions, metadata, importedKeys) != null;
        foreach (var (abs, name) in split.ExtraInjectors)
        {
            if (InstallGameRootMod(abs, name, null, metadata, importedKeys) != null)
                installed = true;
        }
        return installed;
    }

    private void InstallLoosePackage(
        string displayName,
        List<(string AbsolutePath, string RelativePath)> files,
        Dictionary<string, ModMetadata> metadata,
        List<string> importedKeys,
        ImportProgressContext progress,
        IReadOnlyList<string>? emptyDirectories = null)
    {
        string packName = SanitizeLoosePackName(displayName);
        string metaKey = MakeLooseMetadataKey(packName);
        var installedRels = new List<string>();
        string dataRoot = GetActiveDataPath();
        string stringsRoot = GetActiveStringsPath();
        var installedDirs = EnsureModDirectories(dataRoot, emptyDirectories);

        progress.AddUnits(Math.Max(files.Count - 1, 0));

        foreach (var (abs, rel) in files)
        {
            try
            {
                string ext = Path.GetExtension(rel).ToLowerInvariant();
                string fileNameOnly = Path.GetFileName(rel);

                if (ext == ".dll")
                {
                    if (IsGameRootInjectorName(fileNameOnly))
                    {
                        InstallGameRootMod(abs, fileNameOnly, null, metadata, importedKeys);
                        progress.CompleteOne("processing", fileNameOnly);
                        continue;
                    }

                    if (!IsXscalPluginDll(rel))
                    {
                        _logger($"[IMPORT] Skipped non-XSCAL DLL in loose package: {rel}");
                        progress.CompleteOne("processing", fileNameOnly);
                        continue;
                    }
                }

                var (destPath, listRel) = ResolveLooseInstallDestination(rel, dataRoot, stringsRoot);

                string? destDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);

                string normalizedSource = Path.GetFullPath(abs);
                string normalizedDest = Path.GetFullPath(destPath);
                if (!string.Equals(normalizedSource, normalizedDest, StringComparison.OrdinalIgnoreCase))
                {
                    if (ConfigFileMerger.IsLooseConfigExtension(ext) &&
                        ConfigFileMerger.IsRootLooseConfigPath(listRel) &&
                        File.Exists(destPath))
                    {
                        if (ConfigFileMerger.MergeIntoFile(destPath, abs, ConfigMergeBackupRoot, out var mergeSummary, out bool mergeChanged, out string? mergeBackup))
                        {
                            _logger($"[IMPORT] Merged config {listRel}: {mergeSummary}" + (mergeChanged && mergeBackup != null ? $" (backup: {mergeBackup})" : ""));
                        }
                        else
                        {
                            _logger($"[IMPORT] Config merge failed for {listRel}; kept existing file.");
                        }
                    }
                    else
                    {
                        if (IsVanillaFile(listRel) && File.Exists(destPath))
                        {
                            if (BackUpVanillaIfNeeded(destPath, listRel))
                                ReportStatus(
                                    "warning",
                                    $"{fileNameOnly} replaces game file {Path.GetFileName(listRel)}; the original was backed up.",
                                    "vanilla_file_backed_up",
                                    new object[] { fileNameOnly, Path.GetFileName(listRel) });
                        }
                        File.Copy(abs, destPath, true);
                    }
                }

                installedRels.Add(listRel);
                _logger($"[IMPORT] Loose file: {listRel}");
                progress.CompleteOne("processing", fileNameOnly);
            }
            catch (Exception ex)
            {
                _logger($"[ERROR] Loose install failed for '{rel}': {ex.Message}");
                progress.CompleteOne("processing", Path.GetFileName(rel));
            }
        }

        installedRels = installedRels
            .Select(NormalizeMetadataKey)
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (installedRels.Count == 0)
        {
            _logger($"[IMPORT] Loose package '{packName}' produced no files.");
            _statusReporter("warning", $"'{displayName}' extracted but contained no installable loose mod files.");
            LastImportReportedIssue = true;
            return;
        }

        if (metadata.TryGetValue(metaKey, out var existing) && existing != null)
        {
            existing.Name = packName;
            existing.IsLoose = true;
            existing.IsEnabled = true;
            existing.Files = installedRels;
            existing.Directories = installedDirs;
        }
        else
        {
            metadata[metaKey] = new ModMetadata
            {
                Name = packName,
                IsLoose = true,
                IsEnabled = true,
                Files = installedRels,
                Directories = installedDirs
            };
        }

        foreach (var rel in installedRels)
        {
            if (string.Equals(rel, metaKey, StringComparison.OrdinalIgnoreCase)) continue;
            if (rel.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase)) continue;
            if (metadata.ContainsKey(rel) &&
                (rel.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) ||
                 rel.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) ||
                 rel.EndsWith(".esm", StringComparison.OrdinalIgnoreCase)))
            {
                metadata.Remove(rel);
            }
        }

        importedKeys.Add(metaKey);
        _statusReporter("success", $"Imported loose mod: {packName} ({installedRels.Count} files)");
        _logger($"[IMPORT] Loose package '{metaKey}' installed with {installedRels.Count} files under Data.");

        if (TryPackLooseModToBa2(metaKey, out var packError, metadata))
        {
            _statusReporter("success", $"Imported and packed: {packName}");
            _logger($"[IMPORT] Loose package '{metaKey}' auto-packed to BA2.");
        }
        else if (!string.IsNullOrWhiteSpace(packError))
        {
            _logger($"[IMPORT] Auto-pack skipped for '{metaKey}': {packError}");
        }
    }

    private (string DestPath, string ListRel) ResolveLooseInstallDestination(string rel, string dataRoot, string stringsRoot)
    {
        string ext = Path.GetExtension(rel).ToLowerInvariant();
        string fileNameOnly = Path.GetFileName(rel);
        if (ext is ".strings" or ".dlstrings" or ".ilstrings")
            return (Path.Combine(stringsRoot, fileNameOnly), $"Strings/{fileNameOnly}");
        if (ext is ".esp" or ".esm" or ".ba2")
            return (Path.Combine(dataRoot, fileNameOnly), NormalizeMetadataKey(fileNameOnly));
        if (ConfigFileMerger.IsLooseConfigExtension(ext) && !rel.Contains('/'))
            return (Path.Combine(dataRoot, fileNameOnly), NormalizeMetadataKey(fileNameOnly));
        return (Path.Combine(dataRoot, rel.Replace("/", "\\")), NormalizeMetadataKey(rel));
    }

    private static bool ShouldKeepLooseOutsideBa2(string relativePath)
    {
        string ext = Path.GetExtension(relativePath ?? "").ToLowerInvariant();
        if (ext is ".esp" or ".esm" or ".ba2"
            or ".strings" or ".dlstrings" or ".ilstrings"
            or ".dll")
            return true;

        if (ConfigFileMerger.IsNonAssetDataFolderPath(relativePath))
            return true;

        if (ConfigFileMerger.IsLooseConfigExtension(ext))
            return ConfigFileMerger.IsRootLooseConfigPath(relativePath);

        return false;
    }

    private static bool FilesHavePackableLooseAssets(IEnumerable<string>? files)
    {
        if (files == null) return false;
        foreach (var raw in files)
        {
            string rel = NormalizeStaticRel(raw ?? "");
            if (string.IsNullOrWhiteSpace(rel)) continue;
            if (!ShouldKeepLooseOutsideBa2(rel)) return true;
        }
        return false;
    }

    private static bool IsStringListPath(string? relativePath)
    {
        string ext = Path.GetExtension(relativePath ?? "").ToLowerInvariant();
        return ext is ".strings" or ".dlstrings" or ".ilstrings";
    }

    private static bool FilesAreOnlyStringMods(IEnumerable<string>? files)
    {
        if (files == null) return false;
        bool any = false;
        foreach (var raw in files)
        {
            string rel = NormalizeStaticRel(raw ?? "");
            if (string.IsNullOrWhiteSpace(rel)) continue;
            any = true;
            if (!IsStringListPath(rel)) return false;
        }
        return any;
    }

    private static string ResolvePackedModListType(ModMetadata meta, string fallbackKey)
    {
        var files = meta.Files ?? new List<string>();
        if (FilesHavePackableLooseAssets(files)) return "loose";
        if (FilesAreOnlyStringMods(files)) return "strings";
        if (files.Any(f => (f ?? "").EndsWith(".ba2", StringComparison.OrdinalIgnoreCase)))
            return "ba2";
        string ext = Path.GetExtension(fallbackKey).ToLowerInvariant().TrimStart('.');
        return string.IsNullOrWhiteSpace(ext) ? "ba2" : ext;
    }

    public void PackLooseModToBa2(string modKey, Action? onComplete = null)
    {
        Task.Run(() =>
        {
            try
            {
                if (!TryPackLooseModToBa2(modKey, out var error))
                {
                    _statusReporter("error", string.IsNullOrWhiteSpace(error)
                        ? "Failed to pack loose mod to BA2."
                        : error);
                    return;
                }

                _statusReporter("success", $"Packed loose mod to BA2: {Path.GetFileName(modKey.TrimEnd('/'))}");
            }
            catch (Exception ex)
            {
                _logger($"[ERROR] PackLooseModToBa2 failed: {ex.Message}");
                _statusReporter("error", $"Failed to pack loose mod: {ex.Message}");
            }
            finally
            {
                try { onComplete?.Invoke(); } catch {  }
            }
        });
    }

    public List<(string AbsolutePath, string RelativePath)>? CollectLoosePackFilesForBundle(
        string modKey,
        out string displayName,
        out List<string> archivePaths,
        out string errorMessage)
    {
        displayName = "";
        archivePaths = new List<string>();
        errorMessage = "";
        string key = NormalizeMetadataKey(modKey ?? "");
        if (string.IsNullOrWhiteSpace(key))
        {
            errorMessage = "Missing mod name.";
            return null;
        }

        var metadata = LoadMetadata();
        string metaKey = ResolveMetadataKey(metadata, key);
        if (string.IsNullOrEmpty(metaKey) || !metadata.TryGetValue(metaKey, out var meta) || meta == null)
        {
            errorMessage = $"Loose mod not found: {modKey}";
            return null;
        }
        if (!meta.IsLoose && !metaKey.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "Not a loose mod.";
            return null;
        }
        if (meta.Files == null || meta.Files.Count == 0)
        {
            errorMessage = "Loose pack has no files.";
            return null;
        }

        displayName = SanitizeLoosePackName(!string.IsNullOrWhiteSpace(meta.Name) ? meta.Name : metaKey);
        string safeKey = GetLoosePackSafeKey(metaKey);
        string dataRoot = GetActiveDataPath();
        string stringsRoot = GetActiveStringsPath();
        string disabledRoot = Path.Combine(AppPaths.DisabledModsPath, "Loose", safeKey);

        var items = new List<(string AbsolutePath, string RelativePath)>();
        int missing = 0;
        foreach (var raw in meta.Files)
        {
            string rel = NormalizeMetadataKey(raw ?? "");
            if (string.IsNullOrWhiteSpace(rel)) continue;
            bool isArchive = rel.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase);
            if (!isArchive && ShouldKeepLooseOutsideBa2(rel)) continue;
            if (!TryResolveLoosePackFilePath(rel, safeKey, meta.IsEnabled, dataRoot, stringsRoot, disabledRoot, out string abs) ||
                !File.Exists(abs))
            {
                _logger($"[BUNDLE] Loose pack file missing on disk: {rel}");
                missing++;
                continue;
            }

            if (isArchive)
            {
                archivePaths.Add(abs);
                continue;
            }

            string packRel = rel.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
                ? rel.Substring("Disabled/".Length)
                : rel;
            if (packRel.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))
                packRel = packRel.Substring("Loose/".Length);
            items.Add((abs, packRel.Replace("\\", "/")));
        }

        if (items.Count == 0 && archivePaths.Count == 0)
        {
            errorMessage = missing > 0
                ? "The mod's files are missing from Data and Disabled Mods. Re-import the mod."
                : "No packable assets found (meshes/textures/etc.). ESP/strings/config stay loose.";
            return null;
        }
        return items;
    }

    private bool TryPackLooseModToBa2(
        string modKey,
        out string errorMessage,
        Dictionary<string, ModMetadata>? metadataOverride = null)
    {
        errorMessage = "";
        string key = NormalizeMetadataKey(modKey ?? "");
        if (string.IsNullOrWhiteSpace(key))
        {
            errorMessage = "Missing mod name.";
            return false;
        }

        var metadata = metadataOverride ?? LoadMetadata();
        if (!metadata.TryGetValue(key, out var meta) || meta == null)
        {
            string looseKey = key.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase)
                ? key
                : MakeLooseMetadataKey(key);
            if (!metadata.TryGetValue(looseKey, out meta) || meta == null)
            {
                errorMessage = $"Loose mod not found: {modKey}";
                return false;
            }
            key = looseKey;
        }

        if (!meta.IsLoose && !key.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "Only loose packs can be packed to BA2 this way.";
            return false;
        }

        if (meta.Files == null || meta.Files.Count == 0)
        {
            errorMessage = "Loose pack has no files.";
            return false;
        }

        string packName = SanitizeLoosePackName(!string.IsNullOrWhiteSpace(meta.Name) ? meta.Name : key);
        string safeKey = GetLoosePackSafeKey(key);
        bool enabled = meta.IsEnabled;
        string dataRoot = GetActiveDataPath();
        string stringsRoot = GetActiveStringsPath();
        string disabledRoot = Path.Combine(AppPaths.DisabledModsPath, "Loose", safeKey);

        var keepRels = new List<string>();
        var packItems = new List<(string AbsolutePath, string RelativePath)>();

        foreach (var raw in meta.Files)
        {
            string rel = NormalizeMetadataKey(raw ?? "");
            if (string.IsNullOrWhiteSpace(rel)) continue;

            if (ShouldKeepLooseOutsideBa2(rel))
            {
                keepRels.Add(rel);
                continue;
            }

            if (!TryResolveLoosePackFilePath(rel, safeKey, enabled, dataRoot, stringsRoot, disabledRoot, out string abs) ||
                !File.Exists(abs))
            {
                _logger($"[LOOSE] Skip missing pack source: {rel}");
                continue;
            }

            string packRel = rel.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
                ? rel.Substring("Disabled/".Length)
                : rel;
            if (packRel.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))
                packRel = packRel.Substring("Loose/".Length);
            packItems.Add((abs, packRel.Replace("\\", "/")));
        }

        if (packItems.Count == 0)
        {
            errorMessage = "No packable assets found (meshes/textures/etc.). ESP/strings/config stay loose.";
            return false;
        }

        string tempRoot = Path.Combine(Path.GetTempPath(), "F76Manager_LoosePack_" + Guid.NewGuid().ToString("N"));
        string gnrlDir = Path.Combine(tempRoot, "GNRL");
        string dx10Dir = Path.Combine(tempRoot, "DX10");
        Directory.CreateDirectory(gnrlDir);
        Directory.CreateDirectory(dx10Dir);

        try
        {
            bool hasGeneral = false;
            bool hasTextures = false;

            foreach (var (abs, rel) in packItems)
            {
                bool isDds = rel.EndsWith(".dds", StringComparison.OrdinalIgnoreCase);
                string targetRoot = isDds ? dx10Dir : gnrlDir;
                if (isDds) hasTextures = true;
                else hasGeneral = true;

                string dest = Path.Combine(targetRoot, rel.Replace("/", "\\"));
                string? destDir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);
                File.Copy(abs, dest, overwrite: true);
            }

            string ba2DestRoot = enabled ? dataRoot : disabledRoot;
            if (!Directory.Exists(ba2DestRoot)) Directory.CreateDirectory(ba2DestRoot);

            var newBa2Names = new List<string>();

            if (hasGeneral)
            {
                string ba2Name = packName + ".ba2";
                string ba2Path = Path.Combine(ba2DestRoot, ba2Name);
                _logger($"[LOOSE] Packing general assets -> {ba2Path}");
                BA2Utility.Pack(gnrlDir, ba2Path, _logger, "GNRL", "Default");
                newBa2Names.Add(ba2Name);
            }

            if (hasTextures)
            {
                string ba2Name = packName + " - Textures.ba2";
                string ba2Path = Path.Combine(ba2DestRoot, ba2Name);
                _logger($"[LOOSE] Packing texture assets -> {ba2Path}");
                BA2Utility.Pack(dx10Dir, ba2Path, _logger, "DX10", "Default");
                newBa2Names.Add(ba2Name);
            }

            if (newBa2Names.Count == 0)
            {
                errorMessage = "No BA2 archives were produced.";
                return false;
            }

            foreach (var (abs, _) in packItems)
            {
                try
                {
                    if (File.Exists(abs)) File.Delete(abs);
                }
                catch (Exception ex)
                {
                    _logger($"[LOOSE] Could not delete packed source '{abs}': {ex.Message}");
                }
            }

            var updatedFiles = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rel in keepRels)
            {
                if (seen.Add(rel)) updatedFiles.Add(rel);
            }
            foreach (var ba2 in newBa2Names)
            {
                if (seen.Add(ba2)) updatedFiles.Add(ba2);
            }

            meta.Files = updatedFiles;
            meta.IsLoose = true;
            meta.Name = packName;
            metadata[key] = meta;

            foreach (var ba2 in newBa2Names)
            {
                if (metadata.ContainsKey(ba2) &&
                    !string.Equals(ba2, key, StringComparison.OrdinalIgnoreCase))
                {
                    metadata.Remove(ba2);
                }
            }

            SaveMetadata(metadata);
                    _logger($"[LOOSE] Packed '{key}' into {string.Join(", ", newBa2Names)}.");
            return true;
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
            catch (Exception cleanupEx)
            {
                _logger($"[LOOSE] Temp cleanup failed: {cleanupEx.Message}");
            }
        }
    }

    private static bool TryResolveLoosePackFilePath(
        string rel,
        string safeKey,
        bool enabled,
        string dataRoot,
        string stringsRoot,
        string disabledRoot,
        out string absolutePath)
    {
        absolutePath = "";
        string clean = rel.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
            ? rel.Substring("Disabled/".Length)
            : rel;

        string activePath;
        string disabledPath;

        if (clean.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase))
        {
            string fn = Path.GetFileName(clean);
            activePath = Path.Combine(stringsRoot, fn);
            disabledPath = Path.Combine(disabledRoot, "Strings", fn);
        }
        else
        {
            activePath = Path.Combine(dataRoot, clean.Replace("/", "\\"));
            disabledPath = Path.Combine(disabledRoot, clean.Replace("/", "\\"));
        }

        if (enabled)
        {
            if (File.Exists(activePath)) { absolutePath = activePath; return true; }
            if (File.Exists(disabledPath)) { absolutePath = disabledPath; return true; }
        }
        else
        {
            if (File.Exists(disabledPath)) { absolutePath = disabledPath; return true; }
            if (File.Exists(activePath)) { absolutePath = activePath; return true; }
        }

        return false;
    }

    private void ImportFromExtractedTree(
        string tempDir,
        string displayArchiveName,
        Dictionary<string, ModMetadata> metadata,
        List<string> importedKeys,
        ImportProgressContext progress)
    {
        var normalized = CollectNormalizedExtractedFiles(tempDir, out var emptyDirectories);

        // DLLs at the archive root (plus their configs) install beside Fallout76.exe.
        var gameRootSplit = SplitGameRootFiles(normalized);
        if (gameRootSplit.HasGameRootMod)
        {
            InstallGameRootSplit(displayArchiveName, gameRootSplit, metadata, importedKeys);
            normalized = gameRootSplit.Rest;
            if (normalized.Count == 0) return;
        }

        int skippedConfigCount = 0;
        if (IgnoreArchiveIniFiles)
        {
            var kept = new List<(string AbsolutePath, string RelativePath)>();
            foreach (var item in normalized)
            {
                if (ConfigFileMerger.IsLooseConfigExtension(Path.GetExtension(item.RelativePath)) &&
                    ConfigFileMerger.IsRootLooseConfigPath(item.RelativePath))
                {
                    skippedConfigCount++;
                    _logger($"[IMPORT] Skipped archive config (setting ignoreArchiveIniFiles): {item.RelativePath}");
                }
                else
                {
                    kept.Add(item);
                }
            }
            normalized = kept;
            if (skippedConfigCount > 0 && normalized.Count > 0)
                _statusReporter("info", $"Skipped {skippedConfigCount} config file(s) inside '{displayArchiveName}' (Ignore config files in mod archives is on).");
        }

        if (normalized.Count == 0)
        {
            if (gameRootSplit.HasGameRootMod)
            {
                if (skippedConfigCount > 0)
                    _logger($"[IMPORT] Skipped {skippedConfigCount} Data config file(s) in {displayArchiveName} (ignoreArchiveIniFiles).");
                return;
            }

            if (skippedConfigCount > 0)
            {
                _logger($"[IMPORT] Archive {displayArchiveName} contained only config files, all skipped by the ignoreArchiveIniFiles setting.");
                _statusReporter("warning", $"'{displayArchiveName}' only contained config files, which were skipped by your 'Ignore config files in mod archives' setting. Nothing was installed.");
            }
            else
            {
                _logger($"[IMPORT] No valid mod files found in {displayArchiveName} after extraction.");
                _statusReporter("warning", $"'{displayArchiveName}' extracted but contained no mod files (BA2/ESM/ESP/strings/INI/DLL/loose). It may be a FOMOD/installer archive that needs manual placement.");
            }
            LastImportReportedIssue = true;
            return;
        }

        if (TreeHasLooseAssets(normalized))
        {
            InstallLoosePackage(displayArchiveName, normalized, metadata, importedKeys, progress, emptyDirectories);
            return;
        }

        ImportFlatTree(displayArchiveName, normalized, emptyDirectories, metadata, importedKeys, progress);
    }

    private void ImportFlatTree(
        string displayArchiveName,
        List<(string AbsolutePath, string RelativePath)> normalized,
        List<string> emptyDirectories,
        Dictionary<string, ModMetadata> metadata,
        List<string> importedKeys,
        ImportProgressContext progress)
    {
        // XSCAL plugin DLLs need their Data-relative path preserved; install as a loose pack.
        if (normalized.Any(t => IsXscalPluginDll(t.RelativePath)))
        {
            InstallLoosePackage(displayArchiveName, normalized, metadata, importedKeys, progress, emptyDirectories);
            return;
        }

        var nestedConfigs = normalized.Where(t => IsNestedLooseConfig(t.RelativePath)).ToList();
        var managedAbs = normalized
            .Where(t => !IsNestedLooseConfig(t.RelativePath))
            .Where(t =>
            {
                string e = Path.GetExtension(t.RelativePath).ToLowerInvariant();
                return IsManagedFlatExtension(e) ||
                       (e == ".dll" && IsGameRootInjectorName(Path.GetFileName(t.RelativePath)));
            })
            .Select(t => t.AbsolutePath)
            .ToList();

        if (managedAbs.Count == 0 && nestedConfigs.Count == 0)
        {
            _logger($"[IMPORT] No valid mod files found in {displayArchiveName} after extraction.");
            _statusReporter("warning", $"'{displayArchiveName}' extracted but contained no mod files (BA2/ESM/ESP/strings/INI). It may be a FOMOD/installer archive that needs manual placement.");
            LastImportReportedIssue = true;
            return;
        }

        progress.AddUnits(Math.Max(managedAbs.Count + nestedConfigs.Count - 1, 0));
        int firstNewKey = importedKeys.Count;
        if (managedAbs.Count > 0)
            ImportFilesInternal(managedAbs, metadata, importedKeys, progress);
        ImportNestedConfigFiles(nestedConfigs, metadata, importedKeys, progress);
        AttachDirectoriesToImportedMod(emptyDirectories, metadata, importedKeys.Skip(firstNewKey).ToList());
    }

    private void ImportNestedConfigFiles(
        List<(string AbsolutePath, string RelativePath)> configs,
        Dictionary<string, ModMetadata> metadata,
        List<string> importedKeys,
        ImportProgressContext progress)
    {
        string dataRoot = GetActiveDataPath();
        foreach (var (abs, rel) in configs)
        {
            string key = NormalizeMetadataKey(NormalizeStaticRel(rel));
            try
            {
                string destPath = Path.Combine(dataRoot, key.Replace("/", "\\"));
                string? destDir = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);

                if (File.Exists(destPath))
                {
                    if (ConfigFileMerger.MergeIntoFile(destPath, abs, ConfigMergeBackupRoot, out var mergeSummary, out bool mergeChanged, out string? mergeBackup))
                    {
                        _logger($"[IMPORT] Merged config {key}: {mergeSummary}" + (mergeChanged && mergeBackup != null ? $" (backup: {mergeBackup})" : ""));
                        if (!mergeSummary.StartsWith("No new", StringComparison.OrdinalIgnoreCase))
                            _statusReporter?.Invoke("info", $"Merged {key}: {mergeSummary}");
                    }
                    else
                    {
                        _logger($"[IMPORT] Config merge failed for {key}; kept existing file.");
                        _statusReporter?.Invoke("warning", $"Could not merge {key}; your existing file was kept.");
                    }
                }
                else
                {
                    File.Copy(abs, destPath, true);
                    _logger($"[IMPORT] Imported config: {key}");
                }

                importedKeys.Add(key);
                if (!metadata.TryGetValue(key, out var meta) || meta == null)
                {
                    metadata[key] = new ModMetadata
                    {
                        Name = Path.GetFileNameWithoutExtension(key),
                        Files = new List<string> { key },
                        IsEnabled = true
                    };
                }
                else
                {
                    meta.IsEnabled = true;
                }
            }
            catch (Exception ex)
            {
                _logger($"[ERROR] Failed to import config {key}: {ex.Message}");
            }
            progress.CompleteOne("processing", Path.GetFileName(key));
        }
    }

    private void AttachDirectoriesToImportedMod(
        List<string> emptyDirectories,
        Dictionary<string, ModMetadata> metadata,
        List<string> newKeys)
    {
        if (emptyDirectories == null || emptyDirectories.Count == 0 || newKeys.Count == 0) return;

        string? ownerKey = newKeys.FirstOrDefault(k =>
                               k.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) ||
                               k.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) ||
                               k.EndsWith(".esm", StringComparison.OrdinalIgnoreCase))
                           ?? newKeys[0];
        if (!metadata.TryGetValue(ownerKey, out var owner) || owner == null) return;

        var created = EnsureModDirectories(GetActiveDataPath(), emptyDirectories);
        owner.Directories = (owner.Directories ?? new List<string>())
            .Concat(created)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private bool TryImportDirectoryAsLoosePackage(
        string directoryPath,
        Dictionary<string, ModMetadata> metadata,
        List<string> importedKeys,
        ImportProgressContext progress)
    {
        var normalized = CollectNormalizedExtractedFiles(directoryPath, out var emptyDirectories);
        if (normalized.Count == 0)
            return false;

        string displayName = Path.GetFileName(directoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        // Dropping the XSCAL folder itself yields Plugins/... paths; restore the Data prefix.
        if (displayName.Equals("XSCAL", StringComparison.OrdinalIgnoreCase))
            PrefixRelativePaths(ref normalized, ref emptyDirectories, "XSCAL");

        var gameRootSplit = SplitGameRootFiles(normalized);
        if (gameRootSplit.HasGameRootMod)
        {
            InstallGameRootSplit(displayName, gameRootSplit, metadata, importedKeys);
            var rest = gameRootSplit.Rest;
            if (rest.Count > 0)
            {
                if (TreeHasLooseAssets(rest) || rest.Any(t => IsXscalPluginDll(t.RelativePath)))
                    InstallLoosePackage(displayName, rest, metadata, importedKeys, progress, emptyDirectories);
                else
                    ImportFlatTree(displayName, rest, emptyDirectories, metadata, importedKeys, progress);
            }
            return true;
        }

        if (TreeHasLooseAssets(normalized) || normalized.Any(t => IsXscalPluginDll(t.RelativePath)))
        {
            InstallLoosePackage(displayName, normalized, metadata, importedKeys, progress, emptyDirectories);
            return true;
        }

        if (normalized.Any(t => IsNestedLooseConfig(t.RelativePath)))
        {
            ImportFlatTree(displayName, normalized, emptyDirectories, metadata, importedKeys, progress);
            return true;
        }

        return false;
    }

    private static void PrefixRelativePaths(
        ref List<(string AbsolutePath, string RelativePath)> files,
        ref List<string> directories,
        string prefix)
    {
        string p = (prefix ?? "").Replace("\\", "/").Trim().Trim('/');
        if (string.IsNullOrWhiteSpace(p)) return;

        files = files
            .Select(t =>
            {
                string rel = NormalizeStaticRel(t.RelativePath);
                if (rel.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase) ||
                    rel.Equals(p, StringComparison.OrdinalIgnoreCase))
                    return t;
                return (t.AbsolutePath, RelativePath: p + "/" + rel);
            })
            .ToList();

        directories = directories
            .Select(d =>
            {
                string rel = NormalizeStaticRel(d);
                if (rel.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase) ||
                    rel.Equals(p, StringComparison.OrdinalIgnoreCase))
                    return rel;
                return p + "/" + rel;
            })
            .ToList();
    }

    private bool IsLooseModKey(Dictionary<string, ModMetadata> metadata, string modKey)
    {
        if (string.IsNullOrWhiteSpace(modKey)) return false;
        string normalized = NormalizeMetadataKey(modKey);
        if (normalized.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))
            return true;

        string resolvedKey = ResolveMetadataKey(metadata, normalized);
        return !string.IsNullOrEmpty(resolvedKey) &&
               metadata.TryGetValue(resolvedKey, out var meta) &&
               meta != null &&
               meta.IsLoose;
    }

    private HashSet<string> BuildLooseOwnedPathSet(
        Dictionary<string, ModMetadata> metadata,
        HashSet<string> discoveredKeys)
    {
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in metadata)
        {
            if (kvp.Value?.Files == null || kvp.Value.Files.Count == 0) continue;

            string primary = NormalizeMetadataKey(kvp.Key);
            bool isLoosePack =
                kvp.Value.IsLoose ||
                primary.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase);
            bool ownerShown = isLoosePack || discoveredKeys.Contains(primary);
            if (!ownerShown) continue;
            if (!isLoosePack && kvp.Value.Files.Count <= 1) continue;

            string primaryBare = StripDisabledPrefix(primary);
            bool primaryIsInjector = IsGameRootModListPath(primary);

            foreach (var f in kvp.Value.Files)
            {
                string norm = NormalizeMetadataKey(f ?? "");
                if (string.IsNullOrWhiteSpace(norm)) continue;
                if (string.Equals(norm, primary, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(StripDisabledPrefix(norm), primaryBare, StringComparison.OrdinalIgnoreCase)) continue;
                if (primaryIsInjector &&
                    string.Equals(Path.GetFileName(norm), Path.GetFileName(primary), StringComparison.OrdinalIgnoreCase))
                    continue;
                owned.Add(norm);
                owned.Add(Path.GetFileName(norm));
                if (norm.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
                    owned.Add(norm.Substring("Disabled/".Length));
            }
        }
        return owned;
    }

    private bool TryMoveLoosePackFiles(ModMetadata meta, string metadataKey, bool enabled, out string errorMessage)
    {
        errorMessage = "";
        if (meta?.Files == null || meta.Files.Count == 0)
        {
            errorMessage = "Loose pack has no files.";
            return false;
        }

        string safeKey = GetLoosePackSafeKey(metadataKey);
        string disabledRoot = Path.Combine(AppPaths.DisabledModsPath, "Loose", safeKey);
        string dataRoot = GetActiveDataPath();
        string stringsRoot = GetActiveStringsPath();

        foreach (var raw in meta.Files)
        {
            string rel = NormalizeMetadataKey(raw ?? "");
            if (string.IsNullOrWhiteSpace(rel)) continue;

            try
            {
                string activePath;
                string disabledPath;

                if (rel.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase))
                {
                    string fn = Path.GetFileName(rel);
                    activePath = Path.Combine(stringsRoot, fn);
                    disabledPath = Path.Combine(disabledRoot, "Strings", fn);
                }
                else if (rel.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase) ||
                         rel.StartsWith("Disabled/GameRoot/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                else
                {
                    string clean = rel.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
                        ? rel.Substring("Disabled/".Length)
                        : rel;
                    activePath = Path.Combine(dataRoot, clean.Replace("/", "\\"));
                    disabledPath = Path.Combine(disabledRoot, clean.Replace("/", "\\"));
                }

                if (enabled)
                {
                    if (!File.Exists(disabledPath))
                    {
                        if (File.Exists(activePath)) continue;
                        _logger($"[LOOSE] Missing disabled file while enabling: {disabledPath}");
                        continue;
                    }
                    string? destDir = Path.GetDirectoryName(activePath);
                    if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);
                    if (File.Exists(activePath))
                    {
                        BackUpVanillaIfNeeded(activePath, rel);
                        File.Delete(activePath);
                    }
                    File.Move(disabledPath, activePath);
                }
                else
                {
                    if (!File.Exists(activePath))
                    {
                        if (File.Exists(disabledPath)) continue;
                        _logger($"[LOOSE] Missing active file while disabling: {activePath}");
                        continue;
                    }
                    string? destDir = Path.GetDirectoryName(disabledPath);
                    if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);
                    if (File.Exists(disabledPath)) File.Delete(disabledPath);
                    BackUpVanillaIfNeeded(activePath, rel);
                    File.Move(activePath, disabledPath);
                    RestoreVanillaIfBackedUp(activePath, rel);
                }
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                _logger($"[ERROR] Loose toggle failed for '{rel}': {ex.Message}");
                return false;
            }
        }

        TryDeleteEmptyDirectories(disabledRoot);
        return true;
    }

    private static void TryDeleteEmptyDirectories(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return;
        try
        {
            foreach (var dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)
                         .OrderByDescending(d => d.Length))
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(dir).Any())
                        Directory.Delete(dir, false);
                }
                catch {  }
            }
            if (!Directory.EnumerateFileSystemEntries(root).Any())
                Directory.Delete(root, false);
        }
        catch {  }
    }

    private void CollectExtractedModFilesAndImport(
        string tempDir,
        string displayArchiveName,
        Dictionary<string, ModMetadata> metadata,
        List<string> importedKeys,
        ImportProgressContext progress)
    {
        ImportFromExtractedTree(tempDir, displayArchiveName, metadata, importedKeys, progress);
    }

    public List<string> ImportMod()
    {
        using (var ofd = new OpenFileDialog
               {
                   Multiselect = true,
                   Filter =
                       "Mod files (*.ba2;*.esm;*.esp;*.zip;*.7z;*.rar;*.strings;*.ini;*.json;*.txt;*.toml;*.dll)|*.ba2;*.esm;*.esp;*.zip;*.7z;*.rar;*.strings;*.dlstrings;*.ilstrings;*.ini;*.json;*.txt;*.toml;*.dll"
               })
        {
            if (ofd.ShowDialog() == DialogResult.OK)
            {
                var fNames = ofd.FileNames;
                _logger($"[DEBUG] OpenFileDialog returned {fNames.Length} files: {string.Join(" | ", fNames)}");
                return ImportFiles(fNames.ToList());
            }
        }
        return new List<string>();
    }

    public sealed class ImportProgress
    {
        public int Completed { get; set; }
        public int Total { get; set; }
        public int Percent { get; set; }
        public string Stage { get; set; } = "processing";
        public string CurrentItem { get; set; } = "";
    }

    private sealed class ImportProgressContext
    {
        private readonly Action<ImportProgress>? _reporter;
        private int _lastPercent = -1;
        private string _lastStage = "";
        private string _lastItem = "";

        public int CompletedUnits { get; private set; } = 0;
        public int TotalUnits { get; private set; }

        public ImportProgressContext(int initialUnits, Action<ImportProgress>? reporter)
        {
            TotalUnits = Math.Max(1, initialUnits);
            _reporter = reporter;
        }

        public void AddUnits(int amount)
        {
            if (amount <= 0) return;
            TotalUnits += amount;
            Report("scanning", "");
        }

        public void CompleteOne(string stage, string currentItem)
        {
            CompletedUnits = Math.Min(TotalUnits, CompletedUnits + 1);
            Report(stage, currentItem);
        }

        public void CompleteAll(string currentItem)
        {
            CompletedUnits = TotalUnits;
            Report("complete", currentItem);
        }

        private void Report(string stage, string currentItem)
        {
            if (_reporter == null) return;
            int percent = (int)Math.Round((double)CompletedUnits * 100 / Math.Max(1, TotalUnits));
            percent = Math.Clamp(percent, 0, 100);
            if (percent < _lastPercent) percent = _lastPercent;

            bool changed = percent != _lastPercent ||
                           !string.Equals(stage, _lastStage, StringComparison.Ordinal) ||
                           !string.Equals(currentItem, _lastItem, StringComparison.Ordinal);
            if (!changed) return;

            _lastPercent = percent;
            _lastStage = stage;
            _lastItem = currentItem;
            _reporter(new ImportProgress {
                Completed = CompletedUnits,
                Total = TotalUnits,
                Percent = percent,
                Stage = stage,
                CurrentItem = currentItem
            });
        }
    }

    public List<string> ImportFiles(List<string> files, Action<ImportProgress>? progressReporter = null)
    {
        LastImportReportedIssue = false;

        if (VirtualModMode)
        {
            EnsureActiveDataFolders();
        }

        if (string.IsNullOrEmpty(AppPaths.DataPath) || !Directory.Exists(AppPaths.DataPath))
        {
            if (VirtualModMode)
            {
                EnsureActiveDataFolders();
            }
            else
            {
                _statusReporter("error", $"Game Data Path is invalid. Please configure it in Settings.");
                _logger($"[ERROR] ImportFiles halted: DataPath invalid: '{AppPaths.DataPath}'");
                LastImportReportedIssue = true;
                return new List<string>();
            }
        }

        int initialUnits = Math.Max(files.Count, 1);
        var progress = new ImportProgressContext(initialUnits, progressReporter);
        progressReporter?.Invoke(new ImportProgress { Completed = 0, Total = initialUnits, Percent = 0, Stage = "starting", CurrentItem = "" });

        _logger($"[DEBUG] ImportFiles received {files.Count} files.");
        _logger($"[IMPORT] [PC] Preparing to import {files.Count} files...");
        var metadata = LoadMetadata();
        var importedKeys = new List<string>();
        ImportFilesInternal(files, metadata, importedKeys, progress);
        SaveMetadata(metadata);
        progress.CompleteAll("");
        return importedKeys;
    }

    private void ImportFilesInternal(List<string> files, Dictionary<string, ModMetadata> metadata, List<string> importedKeys, ImportProgressContext progress)
    {
        foreach (var file in files)
        {
            try {
                if (Directory.Exists(file))
                {
                    _logger($"[IMPORT] Processing Directory: {file}");
                    if (TryImportDirectoryAsLoosePackage(file, metadata, importedKeys, progress))
                    {
                        progress.CompleteOne("processing", Path.GetFileName(file));
                        continue;
                    }

                    var searchExtensions = new[]
                    {
                        ".ba2", ".esm", ".esp", ".strings", ".dlstrings", ".ilstrings", ".ini", ".json", ".txt", ".toml", ".zip", ".7z", ".rar"
                    };
                    string dirFull = Path.GetFullPath(file);
                    var found = Directory.GetFiles(file, "*.*", SearchOption.AllDirectories)
                        .Where(f =>
                        {
                            string e = Path.GetExtension(f).ToLowerInvariant();
                            return searchExtensions.Contains(e) ||
                                   (e == ".dll" && IsGameRootInjectorName(Path.GetFileName(f)));
                        })
                        .ToList();

                    // Nested XSCAL trees need a loose install so the Data-relative path is kept.
                    var xscalLoose = Directory.GetFiles(file, "*.*", SearchOption.AllDirectories)
                        .Select(f =>
                        {
                            string rel = Path.GetRelativePath(dirFull, f).Replace("\\", "/");
                            return (AbsolutePath: f, RelativePath: rel);
                        })
                        .Where(t => IsXscalPluginDll(t.RelativePath) ||
                                    (NormalizeStaticRel(t.RelativePath)
                                         .StartsWith("XSCAL/", StringComparison.OrdinalIgnoreCase) &&
                                     !ArchiveContainerExtensions.Contains(Path.GetExtension(t.RelativePath))))
                        .ToList();
                    if (xscalLoose.Count > 0)
                    {
                        string displayName = Path.GetFileName(file.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                        InstallLoosePackage(displayName, xscalLoose, metadata, importedKeys, progress);
                    }

                    progress.AddUnits(Math.Max(found.Count - 1, 0));
                    if (found.Any()) ImportFilesInternal(found, metadata, importedKeys, progress);
                    progress.CompleteOne("processing", Path.GetFileName(file));
                    continue;
                }

                string fileName = Path.GetFileName(file);
                string ext = Path.GetExtension(fileName).ToLowerInvariant();

                try {
                    using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var br = new BinaryReader(fs)) {
                        if (fs.Length >= 4) {
                            var magic = br.ReadBytes(4);
                            string magicStr = System.Text.Encoding.ASCII.GetString(magic);
                            
                            if (magicStr == "BTDX") {
                                if (ext != ".ba2") {
                                    _logger($"[IMPORT] Detected BA2 file with wrong extension '{ext}'. Renaming processing to .ba2.");
                                    ext = ".ba2";
                                    fileName = Path.ChangeExtension(fileName, ".ba2");
                                }
                            }
                            else if (magic[0] == 0x50 && magic[1] == 0x4B) {
                                ext = ".zip"; 
                            }
                            else if (magic[0] == 0x37 && magic[1] == 0x7A && magic[2] == 0xBC && magic[3] == 0xAF) {
                                ext = ".7z";
                            }
                            else if (magicStr == "Rar!") {
                                ext = ".rar";
                            }
                        }
                    }
                } catch (Exception headerEx) {
                     _logger($"[WARN] Could not read file header for {fileName}: {headerEx.Message}");
                }
                
                if (ext is ".zip" or ".7z" or ".rar")
                {
                    string tempDir = Path.Combine(Path.GetTempPath(), "F76M_Import_" + Guid.NewGuid().ToString().Substring(0, 8));
                    Directory.CreateDirectory(tempDir);
                    try
                    {
                        if (TryExtractArchiveToDirectory(file, ext, tempDir, out string extractError))
                        {
                            CollectExtractedModFilesAndImport(tempDir, fileName, metadata, importedKeys, progress);
                        }
                        else
                        {
                            _statusReporter("error", extractError);
                            LastImportReportedIssue = true;
                        }
                    }
                    finally
                    {
                        try { Directory.Delete(tempDir, true); } catch (Exception cleanupEx) { _logger($"[IMPORT] Failed to remove temp directory '{tempDir}': {cleanupEx.Message}"); }
                    }
                    progress.CompleteOne("processing", fileName);
                    continue;
                }

                if (ext == ".dll")
                {
                    InstallGameRootMod(file, fileName, null, metadata, importedKeys);
                    progress.CompleteOne("processing", fileName);
                    continue;
                }

                string targetDir = GetActiveDataPath();
                if (ext == ".strings" || ext == ".dlstrings" || ext == ".ilstrings")
                {
                    targetDir = GetActiveStringsPath();
                    if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);
                }
                string destPath = Path.Combine(targetDir, fileName);
                
                string normalizedSource = Path.GetFullPath(file);
                string normalizedDest = Path.GetFullPath(destPath);

                if (ext == ".ba2" && TryImportAsSharedCreation(file, fileName, normalizedSource, metadata, importedKeys))
                {
                    progress.CompleteOne("processing", fileName);
                    continue;
                }
                
                if (!string.Equals(normalizedSource, normalizedDest, StringComparison.OrdinalIgnoreCase)) {
                    if (ConfigFileMerger.IsLooseConfigExtension(ext) && File.Exists(destPath))
                    {
                        if (ConfigFileMerger.MergeIntoFile(destPath, file, ConfigMergeBackupRoot, out var mergeSummary, out bool mergeChanged, out string? mergeBackup))
                        {
                            _logger($"[IMPORT] Merged config {fileName}: {mergeSummary}" + (mergeChanged && mergeBackup != null ? $" (backup: {mergeBackup})" : ""));
                            if (!mergeSummary.StartsWith("No new", StringComparison.OrdinalIgnoreCase))
                                _statusReporter?.Invoke("info", $"Merged {fileName}: {mergeSummary}");
                        }
                        else
                        {
                            _logger($"[IMPORT] Config merge failed for {fileName}; kept existing file.");
                            _statusReporter?.Invoke("warning", $"Could not merge {fileName}; your existing file was kept.");
                        }
                    }
                    else
                    {
                        if (IsVanillaFile(fileName) && File.Exists(destPath))
                        {
                            if (BackUpVanillaIfNeeded(destPath, fileName))
                                _statusReporter?.Invoke("warning",
                                    $"{fileName} replaces a game file; the original was backed up.");
                        }
                        File.Copy(file, destPath, true);
                        _logger($"[IMPORT] [PC] Successfully imported mod: {fileName}");
                    }
                } else {
                    _logger($"[IMPORT] File already in target location: {fileName}. Skipping copy.");
                }

                if (ext is ".ba2" or ".esp" or ".esm")
                    RemoveStaleDisabledCopy(fileName, metadata);

                string relativePath = (targetDir == AppPaths.StringsPath) ? $"Strings/{fileName}" : fileName;
                importedKeys.Add(relativePath);

                if (!metadata.ContainsKey(relativePath)) {
                    metadata[relativePath] = new ModMetadata { 
                        Name = Path.GetFileNameWithoutExtension(fileName), 
                        Files = new List<string> { relativePath },
                        IsEnabled = true
                    };
                } else {
                    metadata[relativePath].IsEnabled = true;
                }
                progress.CompleteOne("processing", fileName);
            } catch (Exception ex) {
                _logger($"[ERROR] Failed to import {file}: {ex.Message}");
                progress.CompleteOne("processing", Path.GetFileName(file));
            }
        }
    }
    private bool TryImportAsSharedCreation(
        string sourcePath,
        string fileName,
        string normalizedSource,
        Dictionary<string, ModMetadata> metadata,
        List<string> importedKeys)
    {
        string? sharedBundlePath = null;
        foreach (var dir in AppPaths.CreationBundleDirectories())
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            string candidate = Path.Combine(dir, fileName);
            if (!File.Exists(candidate)) continue;
            sharedBundlePath = Path.GetFullPath(candidate);
            break;
        }

        bool sourceIsCreation = IsCreationBundlePath(normalizedSource);
        if (sharedBundlePath == null && !sourceIsCreation)
            return false;

        string keepPath = sharedBundlePath ?? Path.Combine(AppPaths.LiveBundlesPath, fileName);
        try { Directory.CreateDirectory(Path.GetDirectoryName(keepPath)!); }
        catch (Exception ex)
        {
            _logger($"[IMPORT] Could not create Bundles folder for '{fileName}': {ex.Message}");
            return false;
        }

        string keepFull = Path.GetFullPath(keepPath);
        if (!string.Equals(normalizedSource, keepFull, StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourcePath, keepPath, true);
            _logger($"[IMPORT] Updated shared creation '{fileName}' in Bundles.");
        }
        else
        {
            _logger($"[IMPORT] Shared creation already in Bundles: {fileName}.");
        }

        string dataRootCopy = Path.Combine(GetActiveDataPath(), fileName);
        if (File.Exists(dataRootCopy) &&
            !string.Equals(Path.GetFullPath(dataRootCopy), keepFull, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                File.Delete(dataRootCopy);
                _logger($"[IMPORT] Removed Data-root copy of shared creation '{fileName}'.");
            }
            catch (Exception ex)
            {
                _logger($"[IMPORT] Could not remove Data-root copy of shared creation '{fileName}': {ex.Message}");
            }
        }

        RemoveStaleDisabledCopy(fileName, metadata);

        string bundleKey = $"Bundles/{fileName}";
        if (!importedKeys.Contains(bundleKey, StringComparer.OrdinalIgnoreCase))
            importedKeys.Add(bundleKey);

        if (metadata.ContainsKey(fileName))
            metadata.Remove(fileName);

        if (!metadata.TryGetValue(bundleKey, out var bundleMeta) || bundleMeta == null)
        {
            metadata[bundleKey] = new ModMetadata
            {
                Name = Path.GetFileNameWithoutExtension(fileName),
                Files = new List<string> { fileName },
                IsEnabled = true,
                IsBundle = true
            };
        }
        else
        {
            bundleMeta.IsEnabled = true;
            bundleMeta.IsBundle = true;
            if (bundleMeta.Files == null || bundleMeta.Files.Count == 0)
                bundleMeta.Files = new List<string> { fileName };
        }

        return true;
    }

    private void RemoveStaleDisabledCopy(string fileName, Dictionary<string, ModMetadata> metadata)
    {
        if (string.IsNullOrWhiteSpace(AppPaths.DisabledModsPath)) return;

        string disabledPath = Path.Combine(AppPaths.DisabledModsPath, fileName);
        if (File.Exists(disabledPath))
        {
            try
            {
                File.Delete(disabledPath);
                _logger($"[IMPORT] Removed old disabled copy of {fileName}.");
            }
            catch (Exception ex)
            {
                _logger($"[WARN] Could not remove old disabled copy '{disabledPath}': {ex.Message}");
            }
        }

        string disabledKey = $"Disabled/{fileName}";
        if (!metadata.TryGetValue(disabledKey, out var disabledMeta) || disabledMeta == null) return;

        metadata.Remove(disabledKey);
        if (disabledMeta.Files != null)
        {
            disabledMeta.Files = disabledMeta.Files
                .Select(f => NormalizeMetadataKey(f ?? ""))
                .Select(f => f.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase) ? f.Substring("Disabled/".Length) : f)
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        metadata[fileName] = metadata.TryGetValue(fileName, out var liveMeta) && liveMeta != null
            ? MergeMetadataEntries(liveMeta, disabledMeta)
            : disabledMeta;
    }

    public void BulkUpdateModStatus(List<string> enabledMods)
    {
        var metadata = LoadMetadata();
        string activeDataPath = GetActiveDataPath();
        var files = new List<string>();
        if (Directory.Exists(activeDataPath))
        {
            files.AddRange(Directory.GetFiles(activeDataPath, "*.*")
                .Where(f => f.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".esp", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileName));
            files.AddRange(EnumerateLooseConfigListKeys(activeDataPath));
        }

        var otherBranchMetadata = LoadOtherSteamBranchMetadata();
        foreach (var bundleDir in AppPaths.CreationBundleDirectories())
        {
            if (string.IsNullOrEmpty(bundleDir) || !Directory.Exists(bundleDir)) continue;
            files.AddRange(Directory.GetFiles(bundleDir, "*.ba2")
                .Select(f => $"Bundles/{Path.GetFileName(f)}")
                .Where(k => ShouldListCreation(metadata, otherBranchMetadata, k)));
        }

        files.AddRange(DiscoverGameRootInjectorListPaths(metadata));

        foreach (var file in files)
        {
            string normalized = file.Replace("\\", "/");
            if (!IsGameRootListEntry(normalized) && IsVanillaFile(Path.GetFileName(normalized))) continue;
            
            if (!metadata.ContainsKey(normalized)) {
                metadata[normalized] = new ModMetadata { Name = Path.GetFileNameWithoutExtension(normalized), Files = new List<string> { normalized } };
            }
            metadata[normalized].IsEnabled = enabledMods.Contains(normalized);
        }
        SaveMetadata(metadata);
    }

    public string LastRenameFrom { get; private set; } = "";
    public string LastRenameTo { get; private set; } = "";
    public List<(string From, string To)> LastRenameCompanions { get; } = new List<(string From, string To)>();

    public void RenameMod(string currentName, string newName, string details = "")
    {
        LastRenameFrom = "";
        LastRenameTo = "";
        LastRenameCompanions.Clear();
        try 
        {
            string normCurrent = NormalizeMetadataKey(currentName);
            if (IsGameRootModListPath(normCurrent))
            {
                _statusReporter("error", "Cannot rename DLL mods in the game folder; the game loads them by file name.");
                return;
            }

            var metadata = LoadMetadata();
            string metaKey = ResolveMetadataKey(metadata, normCurrent);
            if (IsLoosePackKey(metadata, string.IsNullOrEmpty(metaKey) ? normCurrent : metaKey))
            {
                RenameLoosePack(metadata, string.IsNullOrEmpty(metaKey) ? normCurrent : metaKey, newName, details);
                return;
            }

            string currentPath = GetFullPath(currentName);
            
            string dir = Path.GetDirectoryName(string.IsNullOrEmpty(metaKey) ? currentName : metaKey) ?? "";
            string baseNewName = newName;
            if (!Path.HasExtension(baseNewName))
            {
                string ext = Path.GetExtension(string.IsNullOrEmpty(metaKey) ? currentName : metaKey);
                if (!string.IsNullOrEmpty(ext)) baseNewName += ext;
            }

            string newRelativePath = string.IsNullOrEmpty(dir) ? baseNewName : Path.Combine(dir, baseNewName).Replace("\\", "/");
            string newPath = GetFullPath(newRelativePath);
            newName = NormalizeMetadataKey(newRelativePath);

            if (!File.Exists(currentPath))
            {
                if (!string.IsNullOrEmpty(metaKey))
                    currentPath = GetFullPath(metaKey);
            }

            if (!File.Exists(currentPath))
            {
                _statusReporter("error", $"File not found: {currentName}");
                return;
            }

            if (File.Exists(newPath))
            {
                _statusReporter("error", $"A file with the name {newName} already exists.");
                return;
            }

            string removeKey = !string.IsNullOrEmpty(metaKey) && metadata.ContainsKey(metaKey)
                ? metaKey
                : (metadata.ContainsKey(normCurrent) ? normCurrent : currentName);

            var companionMoves = new List<(string SrcPath, string DstPath, string OldKey, string NewKey)>();
            var keptFiles = new List<string>();
            if (metadata.TryGetValue(removeKey, out var renameMeta) && renameMeta?.IsBundle == true && renameMeta.Files != null)
            {
                string oldBase = Path.GetFileNameWithoutExtension(currentPath);
                string newBase = Path.GetFileNameWithoutExtension(newPath);
                string srcDir = Path.GetDirectoryName(currentPath) ?? "";
                string dstDir = Path.GetDirectoryName(newPath) ?? "";
                string keyDir = (Path.GetDirectoryName(newName) ?? "").Replace('\\', '/');
                foreach (var f in renameMeta.Files)
                {
                    string oldKey = NormalizeMetadataKey(f ?? "");
                    string fileName = Path.GetFileName(oldKey);
                    if (string.IsNullOrWhiteSpace(fileName) ||
                        string.Equals(fileName, Path.GetFileName(currentPath), StringComparison.OrdinalIgnoreCase))
                        continue;
                    string srcPath = Path.Combine(srcDir, fileName);
                    if (!fileName.StartsWith(oldBase, StringComparison.OrdinalIgnoreCase) || !File.Exists(srcPath))
                    {
                        keptFiles.Add(oldKey);
                        continue;
                    }
                    string newFileName = newBase + fileName.Substring(oldBase.Length);
                    string dstPath = Path.Combine(dstDir, newFileName);
                    if (File.Exists(dstPath))
                    {
                        _statusReporter("error", $"A file with the name {newFileName} already exists.");
                        return;
                    }
                    string newKey = string.IsNullOrEmpty(keyDir) ? newFileName : $"{keyDir}/{newFileName}";
                    companionMoves.Add((srcPath, dstPath, oldKey, newKey));
                }
            }

            File.Move(currentPath, newPath);
            _logger($"[MODS] Renamed {currentName} to {newName}");
            foreach (var move in companionMoves)
            {
                File.Move(move.SrcPath, move.DstPath);
                LastRenameCompanions.Add((move.OldKey, move.NewKey));
                _logger($"[MODS] Renamed {move.OldKey} to {move.NewKey}");
            }

            if (metadata.ContainsKey(removeKey))
            {
                var meta = metadata[removeKey];
                metadata.Remove(removeKey);
                
                meta.Name = Path.GetFileNameWithoutExtension(newName);
                meta.Details = details ?? "";
                meta.Files = new List<string> { newName };
                meta.Files.AddRange(companionMoves.Select(m => m.NewKey));
                meta.Files.AddRange(keptFiles);
                
                metadata[newName] = meta;
                SaveMetadata(metadata);
            }
            else
            {
                var newMeta = new ModMetadata { 
                    Name = Path.GetFileNameWithoutExtension(newName),
                    Details = details ?? "",
                    Files = new List<string> { newName },
                    IsEnabled = false,
                    IsBundle = currentName.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase)
                };
                metadata[newName] = newMeta;
                SaveMetadata(metadata);
            }

            if (IsCreationBundlePath(newPath))
                RekeyCreationOnOtherBranch(removeKey, newName, companionMoves.Select(m => (m.OldKey, m.NewKey)).ToList());

            LastRenameFrom = removeKey;
            LastRenameTo = newName;
            _statusReporter("success", $"Renamed to {newName}");

            try { SyncArchiveListToCustomIni(); }
            catch (Exception ex) { _logger($"[MODS] Archive list refresh after rename failed: {ex.Message}"); }

        }
        catch (Exception ex)
        {
            _logger($"[ERROR] Rename failed: {ex.Message}");
            _statusReporter?.Invoke("error", $"Rename failed: {ex.Message}");
        }
    }

    private bool IsLoosePackKey(Dictionary<string, ModMetadata> metadata, string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        if (key.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase)) return true;
        return metadata.TryGetValue(key, out var meta) && meta != null && meta.IsLoose;
    }

    private void RenameLoosePack(Dictionary<string, ModMetadata> metadata, string metaKey, string requestedName, string details)
    {
        if (!metadata.TryGetValue(metaKey, out var meta) || meta == null)
        {
            _statusReporter("error", $"File not found: {metaKey}");
            return;
        }

        string requested = (requestedName ?? "").Replace('\\', '/').Trim().Trim('/');
        if (requested.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))
            requested = requested.Substring("Loose/".Length).Trim('/');

        if (string.IsNullOrWhiteSpace(requested))
        {
            _statusReporter("error", "Enter a mod name.");
            return;
        }

        if (requested.Contains('/'))
        {
            _statusReporter("error", "Keep the name as Loose\\Name. Extra folders aren't part of a loose mod name.");
            return;
        }

        string sanitized = SanitizeLoosePackName(requested);
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            _statusReporter("error", "Enter a mod name.");
            return;
        }

        string newKey = MakeLooseMetadataKey(sanitized);
        meta.Details = details ?? "";
        meta.IsLoose = true;
        meta.Name = sanitized;

        if (string.Equals(newKey, metaKey, StringComparison.OrdinalIgnoreCase))
        {
            metadata[metaKey] = meta;
            SaveMetadata(metadata);
            _statusReporter("success", $"Saved {newKey}");
            return;
        }

        if (metadata.ContainsKey(newKey))
        {
            _statusReporter("error", $"A mod named {newKey} already exists.");
            return;
        }

        string oldPack = GetLoosePackSafeKey(metaKey);
        if (!TryRenameLoosePackOnDisk(meta, oldPack, sanitized, out string diskError))
        {
            _statusReporter("error", string.IsNullOrWhiteSpace(diskError) ? "Rename failed." : diskError);
            return;
        }

        metadata.Remove(metaKey);
        metadata[newKey] = meta;
        SaveMetadata(metadata);
        LastRenameFrom = metaKey;
        LastRenameTo = newKey;
        _logger($"[MODS] Renamed loose pack {metaKey} to {newKey}");
        _statusReporter("success", $"Renamed to {newKey}");

        try { SyncArchiveListToCustomIni(); }
        catch (Exception ex) { _logger($"[MODS] Archive list refresh after loose rename failed: {ex.Message}"); }
    }

    private bool TryRenameLoosePackOnDisk(ModMetadata meta, string oldPack, string newPack, out string error)
    {
        error = "";
        if (string.Equals(oldPack, newPack, StringComparison.OrdinalIgnoreCase))
            return true;

        var pairs = new List<(string OldFile, string NewFile)>
        {
            (oldPack + ".ba2", newPack + ".ba2"),
            (oldPack + " - Textures.ba2", newPack + " - Textures.ba2")
        };

        string dataRoot = GetActiveDataPath();
        string oldDisabled = Path.Combine(AppPaths.DisabledModsPath, "Loose", oldPack);
        string newDisabled = Path.Combine(AppPaths.DisabledModsPath, "Loose", newPack);

        foreach (var (oldFile, newFile) in pairs)
        {
            foreach (string root in new[] { dataRoot, oldDisabled })
            {
                string src = Path.Combine(root, oldFile);
                if (!File.Exists(src)) continue;
                string dest = Path.Combine(root, newFile);
                if (File.Exists(dest))
                {
                    error = $"A file named {newFile} already exists.";
                    return false;
                }
            }
        }

        if (Directory.Exists(oldDisabled) &&
            Directory.Exists(newDisabled) &&
            !string.Equals(Path.GetFullPath(oldDisabled), Path.GetFullPath(newDisabled), StringComparison.OrdinalIgnoreCase))
        {
            error = $"A loose mod folder named {newPack} already exists.";
            return false;
        }

        foreach (var (oldFile, newFile) in pairs)
        {
            foreach (string root in new[] { dataRoot, oldDisabled })
            {
                string src = Path.Combine(root, oldFile);
                if (!File.Exists(src)) continue;
                File.Move(src, Path.Combine(root, newFile));
                _logger($"[MODS] Renamed loose archive {oldFile} to {newFile}");
            }
        }

        if (Directory.Exists(oldDisabled) &&
            !string.Equals(Path.GetFullPath(oldDisabled), Path.GetFullPath(newDisabled), StringComparison.OrdinalIgnoreCase))
        {
            string? parent = Path.GetDirectoryName(newDisabled);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                Directory.CreateDirectory(parent);
            Directory.Move(oldDisabled, newDisabled);
        }

        var fileMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (oldFile, newFile) in pairs)
            fileMap[oldFile] = newFile;

        if (meta.Files != null)
        {
            meta.Files = meta.Files.Select(raw =>
            {
                string rel = NormalizeMetadataKey(raw ?? "");
                string file = Path.GetFileName(rel);
                if (!fileMap.TryGetValue(file, out var mapped)) return rel;
                string dir = (Path.GetDirectoryName(rel) ?? "").Replace('\\', '/');
                return string.IsNullOrEmpty(dir) ? mapped : dir + "/" + mapped;
            }).ToList();
        }

        return true;
    }

    public void SaveModDetails(string modName, string details = "")
    {
        try
        {
            var metadata = LoadMetadata();
            string normalizedName = NormalizeMetadataKey(modName);
            if (string.IsNullOrWhiteSpace(normalizedName)) return;

            string targetKey = ResolveMetadataKey(metadata, normalizedName);

            if (metadata.ContainsKey(targetKey))
            {
                metadata[targetKey].Details = details ?? "";
            }
            else
            {
                string createKey = NormalizeMetadataKey(targetKey);
                if (string.IsNullOrEmpty(createKey))
                {
                    createKey = normalizedName;
                }

                metadata[createKey] = new ModMetadata
                {
                    Name = Path.GetFileNameWithoutExtension(Path.GetFileName(createKey)).Trim(),
                    Details = details ?? "",
                    Files = new List<string> { createKey }
                };
            }

            string finalKey = string.IsNullOrWhiteSpace(targetKey) ? normalizedName : NormalizeMetadataKey(targetKey);
            string finalFileName = NormalizeMetadataKey(Path.GetFileName(finalKey));
            var siblingKeys = new List<string> {
                finalFileName,
                $"Disabled/{finalFileName}",
                $"Bundles/{finalFileName}",
                $"Strings/{finalFileName}"
            };
            if (Path.GetExtension(finalFileName).Equals(".dll", StringComparison.OrdinalIgnoreCase))
            {
                siblingKeys.Add($"GameRoot/{finalFileName}");
                siblingKeys.Add($"Disabled/GameRoot/{finalFileName}");
            }
            foreach (var sibling in siblingKeys.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.Equals(sibling, finalKey, StringComparison.OrdinalIgnoreCase)) continue;
                if (metadata.TryGetValue(sibling, out var siblingMeta) && siblingMeta != null)
                {
                    siblingMeta.Details = details ?? "";
                }
            }

            SaveMetadata(metadata);
            _logger($"[MODS] SaveModDetails resolvedKey='{finalKey}' detailsLen={(details ?? "").Length}");
        }
        catch (Exception ex)
        {
            _logger($"[ERROR] Save mod details failed: {ex.Message}");
            _statusReporter?.Invoke("error", $"Save mod details failed: {ex.Message}");
        }
    }

    public void DeleteMod(string fileName)
    {
        var metadata = LoadMetadata();
        
        _logger($"[DELETE] Request to delete: '{fileName}'");

        string resolvedKey = ResolveMetadataKey(metadata, fileName);
        if (string.IsNullOrWhiteSpace(resolvedKey))
            resolvedKey = NormalizeMetadataKey(fileName);

        bool restoreStealthShader = false;
        if (!string.IsNullOrWhiteSpace(resolvedKey) &&
            metadata.TryGetValue(resolvedKey, out var stealthDelMeta) &&
            IsStealthShaderCreation(resolvedKey, stealthDelMeta) &&
            stealthDelMeta!.IsEnabled)
        {
            restoreStealthShader = true;
        }

        bool isMarkedBundle = false;
        if (!string.IsNullOrWhiteSpace(resolvedKey) &&
            metadata.TryGetValue(resolvedKey, out var resolvedMeta) &&
            resolvedMeta != null &&
            resolvedMeta.IsBundle)
        {
            isMarkedBundle = true;
        }
        
        string alternateName = fileName.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) ? fileName : fileName + ".ba2";
        if (!isMarkedBundle)
        {
            string altResolved = ResolveMetadataKey(metadata, alternateName);
            if (!string.IsNullOrWhiteSpace(altResolved) &&
                metadata.TryGetValue(altResolved, out var altMeta) &&
                altMeta != null &&
                altMeta.IsBundle)
            {
                isMarkedBundle = true;
                resolvedKey = altResolved;
            }
        }

        if (string.IsNullOrWhiteSpace(resolvedKey))
            resolvedKey = NormalizeMetadataKey(fileName);

        List<string> filesToDelete = new List<string>();
        if (!string.IsNullOrWhiteSpace(resolvedKey) &&
            metadata.TryGetValue(resolvedKey, out var metaForFiles) &&
            metaForFiles?.Files != null &&
            metaForFiles.Files.Count > 0)
        {
            filesToDelete.AddRange(metaForFiles.Files);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(resolvedKey))
                filesToDelete.Add(resolvedKey);
            filesToDelete.Add(NormalizeMetadataKey(fileName));
        }

        filesToDelete = filesToDelete
            .Select(NormalizeMetadataKey)
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        bool deletedAny = false;
        bool isLooseDelete = (!string.IsNullOrWhiteSpace(resolvedKey) &&
                              metadata.TryGetValue(resolvedKey, out var looseDelMeta) &&
                              looseDelMeta != null &&
                              (looseDelMeta.IsLoose || resolvedKey.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))) ||
                             fileName.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase);
        string looseSafeKey = isLooseDelete ? GetLoosePackSafeKey(resolvedKey) : "";
        var otherBranchMetadata = LoadOtherSteamBranchMetadata();

        foreach (var f in filesToDelete)
        {
            // Game-folder DLL mod files only ever live beside Fallout76.exe, in managed staging
            // GameRoot or in Disabled Mods; never touch same-named files in Data.
            if (IsGameRootListEntry(f))
            {
                if (TryDeleteGameRootModFile(f, "[DELETE]"))
                    deletedAny = true;
                continue;
            }

            bool keepSharedCreation = MetadataReferencesCreationFile(otherBranchMetadata, f);
            string cleanF = f.Replace("Disabled/", "").Replace("Bundles/", "").Replace("Strings/", "")
                .Replace("GameRoot/", "").Replace("CoreIni/", "").Replace("Loose/", "");
            
            var possiblePaths = new List<string> {
                Path.Combine(GetActiveDataPath(), cleanF),
                Path.Combine(AppPaths.DisabledModsPath, cleanF),
            };
            foreach (var bundleDir in AppPaths.CreationBundleDirectories())
            {
                if (!string.IsNullOrEmpty(bundleDir))
                    possiblePaths.Add(Path.Combine(bundleDir, cleanF));
            }
            possiblePaths.AddRange(new[] {
                Path.Combine(GetActiveDataPath(), f.Replace("/", "\\")),
                GetFullPath(f),
                GetFullPath(resolvedKey),
                GetFullPath(NormalizeMetadataKey(fileName))
            });

            if (VirtualModMode &&
                IsConfigListKey(f) &&
                !f.StartsWith("CoreIni/", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(AppPaths.DataPath))
            {
                string liveRel = cleanF.Replace("/", "\\");
                if (!string.IsNullOrWhiteSpace(liveRel))
                    possiblePaths.Add(Path.Combine(AppPaths.DataPath, liveRel));
            }

            if (isLooseDelete && !string.IsNullOrWhiteSpace(looseSafeKey))
            {
                string looseRel = f.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase)
                    ? Path.Combine("Strings", Path.GetFileName(f))
                    : cleanF.Replace("/", "\\");
                possiblePaths.Add(Path.Combine(AppPaths.DisabledModsPath, "Loose", looseSafeKey, looseRel));
                if (f.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase))
                    possiblePaths.Add(Path.Combine(GetActiveStringsPath(), Path.GetFileName(f)));
            }

            string injBn = Path.GetFileName(f.Replace("\\", "/"));
            if (IsGameRootInjectorName(injBn))
            {
                if (!string.IsNullOrEmpty(AppPaths.GameInstallRoot))
                    possiblePaths.Add(Path.Combine(AppPaths.GameInstallRoot, injBn));
                possiblePaths.Add(Path.Combine(AppPaths.ManagedStagingGameRootPath, injBn));
            }

            string activeDataCandidate = Path.Combine(GetActiveDataPath(), cleanF.Replace("/", "\\"));
            bool wasInActiveData = File.Exists(activeDataCandidate);

            foreach (var path in possiblePaths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (File.Exists(path))
                {
                    if (keepSharedCreation && IsCreationBundlePath(path))
                    {
                        deletedAny = true;
                        _logger($"[DELETE] Kept shared creation file used on the other Steam branch: {path}");
                        continue;
                    }
                    try {
                        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(activeDataCandidate), StringComparison.OrdinalIgnoreCase))
                            BackUpVanillaIfNeeded(path, f);
                        File.Delete(path);
                        deletedAny = true;
                        _logger($"[DELETE] Physically deleted file: {path}");
                    } catch (Exception ex) {
                        _logger($"[ERROR] Failed to delete {path}: {ex.Message}");
                    }
                }
            }

            if (wasInActiveData)
                RestoreVanillaIfBackedUp(activeDataCandidate, f);
        }

        TryDeleteEmptyDisabledGameRootFolder();

        if (isLooseDelete && !string.IsNullOrWhiteSpace(looseSafeKey))
        {
            string looseDisabledRoot = Path.Combine(AppPaths.DisabledModsPath, "Loose", looseSafeKey);
            TryDeleteEmptyDirectories(looseDisabledRoot);
            foreach (var f in filesToDelete)
            {
                try
                {
                    string clean = NormalizeMetadataKey(f).Replace("Disabled/", "").Replace("Strings/", "");
                    if (clean.Contains('/'))
                    {
                        string dir = Path.Combine(GetActiveDataPath(), Path.GetDirectoryName(clean.Replace("/", "\\")) ?? "");
                        TryDeleteEmptyDirectories(dir);
                    }
                }
                catch {  }
            }
        }

        var keysToRemove = metadata.Keys
            .Where(k =>
                string.Equals(k, resolvedKey, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(k, NormalizeMetadataKey(fileName), StringComparison.OrdinalIgnoreCase) ||
                filesToDelete.Any(f => string.Equals(k, f, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        string baseName = Path.GetFileName(resolvedKey);
        if (!string.IsNullOrWhiteSpace(baseName))
        {
            var siblingCandidates = new List<string> { baseName, $"Disabled/{baseName}" };
            if (IsGameRootInjectorName(baseName) ||
                resolvedKey.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase) ||
                resolvedKey.StartsWith("Disabled/GameRoot/", StringComparison.OrdinalIgnoreCase))
            {
                siblingCandidates.Add($"GameRoot/{baseName}");
                siblingCandidates.Add($"Disabled/GameRoot/{baseName}");
            }
            if (resolvedKey.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
                siblingCandidates.Add($"Bundles/{baseName}");
            if (resolvedKey.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase) ||
                resolvedKey.StartsWith("Disabled/Strings/", StringComparison.OrdinalIgnoreCase))
                siblingCandidates.Add($"Strings/{baseName}");
            if (resolvedKey.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))
                siblingCandidates.Add($"Loose/{baseName}");

            foreach (var sibling in siblingCandidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (metadata.ContainsKey(sibling) &&
                    !keysToRemove.Contains(sibling, StringComparer.OrdinalIgnoreCase))
                    keysToRemove.Add(sibling);
            }
        }

        if (keysToRemove.Count > 0)
        {
            foreach (var key in keysToRemove)
                metadata.Remove(key);
            SaveMetadata(metadata);
            _logger($"[DELETE] Metadata record(s) removed: {string.Join(", ", keysToRemove)}");
        }
        else
        {
            InvalidateModsListCache();
        }

        if (deletedAny) {
            _statusReporter?.Invoke("success", $"Deleted mod: {Path.GetFileName(resolvedKey)}");
        } else {
             _logger($"[DELETE] Finished, but no physical files were deleted for '{fileName}' (maybe already gone).");
        }

        if (restoreStealthShader)
        {
            if (!ClearStealthShaderReplacement(out var stealthErr) && !string.IsNullOrEmpty(stealthErr))
                _logger($"[STEALTH] Restore after delete: {stealthErr}");
        }

        SyncArchiveListToCustomIni();
    }

    /// <summary>
    /// Removes only game Data deploy copies of a BA2 Studio creation.
    /// Leaves the archive in Release/Bundles (Creations storage).
    /// </summary>
    public void RemoveStagedCreationDeployCopies(string bundleKeyOrFile)
    {
        string fileName = Path.GetFileName((bundleKeyOrFile ?? "").Replace("\\", "/").Trim());
        if (string.IsNullOrWhiteSpace(fileName) || string.IsNullOrEmpty(AppPaths.DataPath))
            return;

        var candidates = new List<string>
        {
            Path.Combine(AppPaths.DataPath, fileName),
            Path.Combine(AppPaths.DataPath, "Bundles", fileName)
        };

        foreach (var path in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!File.Exists(path)) continue;
                // Never delete from the manager's own Bundles folder.
                bool inCreationStorage = false;
                foreach (var dir in AppPaths.CreationBundleDirectories())
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    string fullDir = Path.GetFullPath(dir);
                    string fullPath = Path.GetFullPath(path);
                    if (fullPath.StartsWith(fullDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                            StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(Path.GetDirectoryName(fullPath), fullDir, StringComparison.OrdinalIgnoreCase))
                    {
                        inCreationStorage = true;
                        break;
                    }
                }
                if (inCreationStorage) continue;

                File.Delete(path);
                _logger($"[DELETE] Removed staged creation deploy copy: {path}");
            }
            catch (Exception ex)
            {
                _logger($"[DELETE] Could not remove staged creation copy '{path}': {ex.Message}");
            }
        }

        InvalidateModsListCache();
        SyncArchiveListToCustomIni();
    }

    public int DeleteAllMods()
    {
        var names = GetModsList()
            .Select(m => m.originalName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var name in names.ToList())
            DeleteMod(name);

        return names.Count;
    }

    public bool PromoteBundleToMod(string originalName, out string error, out string newModKey)
    {
        error = "";
        newModKey = "";
        try
        {
            string normalized = (originalName ?? "").Replace('\\', '/').Trim();
            if (string.IsNullOrWhiteSpace(normalized))
            {
                error = "Bundle name is empty.";
                return false;
            }

            string fileName = Path.GetFileName(normalized);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                error = "Invalid bundle file name.";
                return false;
            }

            string bundleListKey = normalized.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase)
                ? normalized
                : $"Bundles/{fileName}";

            string dataPath = GetActiveDataPath();
            if (string.IsNullOrWhiteSpace(dataPath) || !Directory.Exists(dataPath))
            {
                error = "Game Data folder is not configured or does not exist.";
                return false;
            }

            var metadata = LoadMetadata();
            string metaKey = ResolveMetadataKey(metadata, NormalizeMetadataKey(normalized));
            if (string.IsNullOrEmpty(metaKey))
                metaKey = ResolveMetadataKey(metadata, NormalizeMetadataKey(bundleListKey));

            var filesToMove = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fileName };
            if (!string.IsNullOrEmpty(metaKey) && metadata.TryGetValue(metaKey, out var bundleMeta) && bundleMeta?.Files != null)
            {
                foreach (var listed in bundleMeta.Files)
                {
                    string listedName = Path.GetFileName((listed ?? "").Replace('\\', '/'));
                    if (!string.IsNullOrWhiteSpace(listedName))
                        filesToMove.Add(listedName);
                }
            }

            string baseName = Path.GetFileNameWithoutExtension(fileName);
            string textureCompanion = $"{baseName} - Textures.ba2";
            if (FindBundleFileOnDisk(textureCompanion) != null)
                filesToMove.Add(textureCompanion);

            var promotedFileNames = new List<string>();
            foreach (string fn in filesToMove)
            {
                var locations = FindAllBundleFileLocations(fn, dataPath);
                if (locations.Count == 0)
                    continue;

                string dst = Path.Combine(dataPath, fn);
                string chosenSource = locations.FirstOrDefault(l =>
                    string.Equals(l, dst, StringComparison.OrdinalIgnoreCase))
                    ?? locations.FirstOrDefault(l =>
                        !string.IsNullOrEmpty(AppPaths.DisabledModsPath) &&
                        l.StartsWith(AppPaths.DisabledModsPath, StringComparison.OrdinalIgnoreCase))
                    ?? locations.FirstOrDefault(l => IsCreationBundlePath(l))
                    ?? locations[0];

                if (!string.Equals(chosenSource, dst, StringComparison.OrdinalIgnoreCase) && File.Exists(dst))
                {
                    error = $"A file named '{fn}' already exists in your Data folder.";
                    return false;
                }

                if (!string.Equals(chosenSource, dst, StringComparison.OrdinalIgnoreCase))
                {
                    File.Move(chosenSource, dst);
                    _logger($"[BUNDLE] Promoted to mod: '{fn}' -> Data folder");
                }
                else
                {
                    _logger($"[BUNDLE] Promoted to mod: '{fn}' already in Data folder");
                }

                promotedFileNames.Add(fn);
                RemoveLeftoverBundleCopies(fn, dst, dataPath);
            }

            if (promotedFileNames.Count == 0)
            {
                error = $"Bundle file not found: {fileName}";
                return false;
            }

            ModMetadata promoted;
            if (!string.IsNullOrEmpty(metaKey) && metadata.TryGetValue(metaKey, out var existingMeta) && existingMeta != null)
                promoted = existingMeta;
            else
                promoted = new ModMetadata { Name = baseName };

            promoted.IsBundle = false;
            promoted.IsEnabled = true;
            promoted.Files = promotedFileNames
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var keysToRemove = metadata.Keys
                .Where(k =>
                    string.Equals(k, bundleListKey, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(k, normalized, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(k, fileName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(k, $"Disabled/{fileName}", StringComparison.OrdinalIgnoreCase) ||
                    (k.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(Path.GetFileName(k), fileName, StringComparison.OrdinalIgnoreCase)) ||
                    (k.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(Path.GetFileName(k), fileName, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            foreach (string key in keysToRemove)
                metadata.Remove(key);

            newModKey = fileName;
            metadata[fileName] = promoted;
            SaveMetadata(metadata);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public void DeleteBundleFile(string fileName)
    {
        string path = GetFullPath(fileName);
            var metadata = LoadMetadata();

            if (File.Exists(path))
            {
                if (IsCreationBundlePath(path) && MetadataReferencesCreationFile(LoadOtherSteamBranchMetadata(), fileName))
                {
                    _logger($"[BUNDLE] Kept shared creation file used on the other Steam branch: {fileName}");
                }
                else
                {
                    File.Delete(path);
                    _logger($"[BUNDLE] Permanently deleted bundle file: {fileName}");
                }
            }

            if (metadata.ContainsKey(fileName))
            {
                metadata.Remove(fileName);
                SaveMetadata(metadata);
            }
        }

    public List<string> GetBundleFilePaths(string bundleKey)
    {
        var paths = new List<string>();
        if (string.IsNullOrWhiteSpace(bundleKey)) return paths;

        var metadata = LoadMetadata();
        string resolvedKey = ResolveMetadataKey(metadata, bundleKey);
        var fileNames = new List<string>();
        if (!string.IsNullOrEmpty(resolvedKey) &&
            metadata.TryGetValue(resolvedKey, out var meta) &&
            meta?.Files != null)
        {
            fileNames.AddRange(meta.Files);
        }
        if (fileNames.Count == 0) fileNames.Add(bundleKey);

        foreach (var name in fileNames)
        {
            string fileName = Path.GetFileName(NormalizeMetadataKey(name ?? ""));
            if (string.IsNullOrWhiteSpace(fileName)) continue;
            string? path = FindBundleFileOnDisk(fileName) ?? FindBundleFileOnDisk(fileName, AppPaths.DataPath);
            if (path != null && !paths.Contains(path, StringComparer.OrdinalIgnoreCase))
                paths.Add(path);
        }
        return paths;
    }

    public string ResolveListKeyToFullPath(string relativePath) => GetFullPath(relativePath);

    private static bool TryParseStringModDiskName(string? fileName, out string canonicalName, out bool disabledSuffix)
    {
        disabledSuffix = false;
        canonicalName = "";
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        string name = fileName.Trim();
        if (name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
        {
            disabledSuffix = true;
            name = name.Substring(0, name.Length - ".disabled".Length);
        }
        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (ext is not (".strings" or ".dlstrings" or ".ilstrings")) return false;
        canonicalName = Path.GetFileNameWithoutExtension(name) + ext;
        return !string.IsNullOrWhiteSpace(canonicalName);
    }

    private string ResolveStringModDiskPath(string canonicalFileName)
    {
        string dir = GetActiveStringsPath();
        if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(canonicalFileName)) return "";
        string enabledPath = Path.Combine(dir, canonicalFileName);
        if (File.Exists(enabledPath)) return enabledPath;
        if (!Directory.Exists(dir)) return enabledPath;
        string? disabledHit = Directory.GetFiles(dir, canonicalFileName + ".disabled").FirstOrDefault();
        return disabledHit ?? enabledPath;
    }

    private bool TrySetStringModSuffixEnabled(string listKey, bool enabled, out string errorMessage)
    {
        errorMessage = "";
        string canonical = Path.GetFileName((listKey ?? "").Replace("\\", "/"));
        if (!TryParseStringModDiskName(canonical, out canonical, out _))
        {
            errorMessage = "Not a string mod.";
            return false;
        }

        string dir = GetActiveStringsPath();
        if (string.IsNullOrWhiteSpace(dir))
        {
            errorMessage = "Strings folder is not set.";
            return false;
        }
        Directory.CreateDirectory(dir);

        string enabledPath = Path.Combine(dir, canonical);
        string? disabledHit = Directory.GetFiles(dir, canonical + ".disabled").FirstOrDefault();
        try
        {
            if (enabled)
            {
                if (File.Exists(enabledPath))
                {
                    if (!string.IsNullOrEmpty(disabledHit) && File.Exists(disabledHit))
                        File.Delete(disabledHit);
                    return true;
                }
                if (string.IsNullOrEmpty(disabledHit) || !File.Exists(disabledHit))
                {
                    errorMessage = "String file not found.";
                    return false;
                }
                File.Move(disabledHit, enabledPath);
                return true;
            }

            if (!File.Exists(enabledPath))
                return !string.IsNullOrEmpty(disabledHit) && File.Exists(disabledHit);
            if (!string.IsNullOrEmpty(disabledHit) && File.Exists(disabledHit))
                File.Delete(disabledHit);
            File.Move(enabledPath, enabledPath + ".disabled");
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    private string GetFullPath(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath)) return "";
        string normalized = relativePath.Replace("\\", "/");
        if (normalized.StartsWith("CoreIni/", StringComparison.OrdinalIgnoreCase))
        {
            string fn = Path.GetFileName(normalized);
            if (string.IsNullOrWhiteSpace(fn)) return "";
            if (AppPaths.IsF76AddToOverlayFileName(fn))
                return AppPaths.GetF76AddToOverlayPath(fn);
            return Path.Combine(AppPaths.DocumentsPath ?? "", fn);
        }
        if (normalized.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
        {
            string bundleFileName = Path.GetFileName(normalized);
            foreach (var dir in AppPaths.CreationBundleDirectories())
            {
                if (string.IsNullOrEmpty(dir) || string.IsNullOrWhiteSpace(bundleFileName)) continue;
                string candidate = Path.Combine(dir, bundleFileName);
                if (File.Exists(candidate)) return candidate;
            }
            return Path.Combine(AppPaths.LiveBundlesPath, bundleFileName);
        }
        if (normalized.StartsWith("Disabled/GameRoot/", StringComparison.OrdinalIgnoreCase))
        {
            string fn = Path.GetFileName(normalized.Substring("Disabled/GameRoot/".Length));
            return GetDisabledGameRootFilePath(fn);
        }
        if (normalized.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase))
        {
            string fn = Path.GetFileName(normalized.Substring("GameRoot/".Length));
            string root = VirtualModMode ? AppPaths.ManagedStagingGameRootPath : AppPaths.GameInstallRoot;
            return Path.Combine(root, fn);
        }
        if (normalized.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase))
        {
            string fn = Path.GetFileName(normalized.Substring("Strings/".Length));
            return ResolveStringModDiskPath(fn);
        }
        if (normalized.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
        {
            string fileName = normalized.Substring("Disabled/".Length);
            return Path.Combine(AppPaths.DisabledModsPath, fileName.Replace("/", "\\"));
        }
        return Path.Combine(GetActiveDataPath(), normalized.Replace("/", "\\"));
    }

    public void ToggleMods(List<string> modKeys, bool enabled)
    {
        var metadata = LoadMetadata();
        bool changed = false;
        foreach (var key in modKeys)
        {
            string normalized = key.Replace("\\", "/");
            if (metadata.ContainsKey(normalized))
            {
                metadata[normalized].IsEnabled = enabled;
                changed = true;
            }
        }
        if (changed) SaveMetadata(metadata);
    }

    public static long? TryParseNexusModIdFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            var uri = new Uri(url.Trim());
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length - 1; i++)
            {
                if (segments[i].Equals("mods", StringComparison.OrdinalIgnoreCase) &&
                    long.TryParse(segments[i + 1], out long modId))
                {
                    return modId;
                }
            }
        }
        catch { }
        return null;
    }

    public void ApplyNexusLinkageToImportedKeys(
        IEnumerable<string> importedKeys,
        long nexusModId,
        long nexusFileId,
        string? nexusFileVersion,
        long? nexusFileUploaded,
        string? modName = null,
        string? author = null,
        string? details = null,
        string? category = null)
    {
        var metadata = LoadMetadata();
        bool changed = false;
        string version = (nexusFileVersion ?? "").Trim();
        string nexusUrl = $"https://www.nexusmods.com/fallout76/mods/{nexusModId}";
        string displayName = (modName ?? "").Trim();
        string displayAuthor = (author ?? "").Trim();
        string displayDetails = (details ?? "").Trim();
        string displayCategory = (category ?? "").Trim();

        var keys = (importedKeys ?? Array.Empty<string>()).ToList();
        int linkedRowCount = keys
            .Select(NormalizeMetadataKey)
            .Where(k => !string.IsNullOrEmpty(k) && !IsConfigListKey(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        bool multiFile = linkedRowCount > 1;

        foreach (var rawKey in keys)
        {
            string key = ResolveMetadataKey(metadata, NormalizeMetadataKey(rawKey));
            if (string.IsNullOrEmpty(key)) key = NormalizeMetadataKey(rawKey);
            if (string.IsNullOrEmpty(key)) continue;
            if (IsConfigListKey(key)) continue;

            if (!metadata.TryGetValue(key, out var meta) || meta == null)
            {
                meta = new ModMetadata
                {
                    Name = Path.GetFileNameWithoutExtension(key),
                    Files = new List<string> { key }
                };
                metadata[key] = meta;
            }

            meta.NexusModId = nexusModId;
            meta.NexusFileId = nexusFileId;
            if (!string.IsNullOrWhiteSpace(version))
            {
                meta.NexusFileVersion = version;
                meta.Version = version;
            }
            if (nexusFileUploaded.HasValue) meta.NexusFileUploaded = nexusFileUploaded;
            if (string.IsNullOrWhiteSpace(meta.URL)) meta.URL = nexusUrl;

            if (!string.IsNullOrWhiteSpace(displayName) && !displayName.Equals("Unknown Mod", StringComparison.OrdinalIgnoreCase))
            {
                string fileBase = Path.GetFileNameWithoutExtension(key);
                string rowName = multiFile ? $"{displayName} ({fileBase})" : displayName;
                if (string.IsNullOrWhiteSpace(meta.Name) || meta.Name.Equals("Unknown Mod", StringComparison.OrdinalIgnoreCase) ||
                    meta.Name.Equals(fileBase, StringComparison.OrdinalIgnoreCase) ||
                    (multiFile && meta.Name.Equals(displayName, StringComparison.OrdinalIgnoreCase)))
                {
                    meta.Name = rowName;
                }
            }
            if (!string.IsNullOrWhiteSpace(displayAuthor) && !displayAuthor.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(meta.Author) || meta.Author.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
                    meta.Author = displayAuthor;
            }
            if (!string.IsNullOrWhiteSpace(displayDetails))
            {
                if (string.IsNullOrWhiteSpace(meta.Details))
                    meta.Details = displayDetails;
            }
            if (!string.IsNullOrWhiteSpace(displayCategory) && !displayCategory.Equals("General", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(meta.Category) || meta.Category.Equals("General", StringComparison.OrdinalIgnoreCase))
                    meta.Category = displayCategory;
            }

            changed = true;
        }

        if (changed) SaveMetadata(metadata);
    }

    public bool IsModCurrentlyDisabled(string originalName)
    {
        if (string.IsNullOrWhiteSpace(originalName)) return false;
        string normalized = NormalizeMetadataKey(originalName);
        var metadata = LoadMetadata();
        string resolved = ResolveMetadataKey(metadata, normalized);
        if (!string.IsNullOrEmpty(resolved))
        {
            if (resolved.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
                return true;
            if (metadata.TryGetValue(resolved, out var meta) && meta != null)
                return !meta.IsEnabled;
        }
        return normalized.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase);
    }

    public List<string> ReplaceModAfterNexusUpdate(
        string replaceOriginalName,
        IReadOnlyList<string> importedKeys,
        bool? preserveDisabledOverride = null)
    {
        var finalKeys = new List<string>();
        if (string.IsNullOrWhiteSpace(replaceOriginalName) || importedKeys == null || importedKeys.Count == 0)
            return finalKeys;

        var metadata = LoadMetadata();
        string normalizedReplaceName = NormalizeMetadataKey(replaceOriginalName);
        string oldKey = ResolveMetadataKey(metadata, normalizedReplaceName);
        if (string.IsNullOrEmpty(oldKey)) oldKey = normalizedReplaceName;

        var newKeys = importedKeys
            .Select(NormalizeMetadataKey)
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (newKeys.Count == 0) return finalKeys;

        var newKeySet = new HashSet<string>(newKeys, StringComparer.OrdinalIgnoreCase);
        metadata.TryGetValue(oldKey, out var oldMeta);

        bool preserveDisabled = preserveDisabledOverride ??
                                (normalizedReplaceName.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase) ||
                                 oldKey.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase) ||
                                 (oldMeta != null && !oldMeta.IsEnabled));
        bool oldWasLoosePack = oldKey.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase) ||
                               (oldMeta?.IsLoose ?? false);

        var oldTracked = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { oldKey };
        if (oldMeta?.Files != null)
        {
            foreach (var f in oldMeta.Files)
            {
                string nk = NormalizeMetadataKey(f);
                if (!string.IsNullOrEmpty(nk)) oldTracked.Add(nk);
            }
        }

        if (oldMeta?.NexusModId is long linkedModId && linkedModId > 0)
        {
            foreach (var kvp in metadata)
            {
                if (kvp.Value?.NexusModId != linkedModId) continue;
                string metaKey = NormalizeMetadataKey(kvp.Key);
                if (!string.IsNullOrEmpty(metaKey)) oldTracked.Add(metaKey);
                if (kvp.Value.Files == null) continue;
                foreach (var f in kvp.Value.Files)
                {
                    string fileKey = NormalizeMetadataKey(f);
                    if (!string.IsNullOrEmpty(fileKey)) oldTracked.Add(fileKey);
                }
            }
        }

        // Keep config files (Data configs and configs beside game-folder DLLs): the new import merges into them.
        oldTracked.RemoveWhere(k =>
            IsConfigListKey(k) ||
            (IsGameRootListEntry(k) && ConfigFileMerger.IsLooseConfigExtension(Path.GetExtension(k))));

        var newFileSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var nk in newKeys)
        {
            newFileSet.Add(StripDisabledPrefix(nk));
            if (metadata.TryGetValue(nk, out var newMeta) && newMeta?.Files != null)
            {
                foreach (var f in newMeta.Files)
                {
                    string nf = NormalizeMetadataKey(f ?? "");
                    if (!string.IsNullOrEmpty(nf)) newFileSet.Add(StripDisabledPrefix(nf));
                }
            }
        }

        foreach (var tracked in oldTracked)
        {
            if (newKeySet.Contains(tracked) || newFileSet.Contains(StripDisabledPrefix(tracked))) continue;
            TryDeletePhysicalModFile(tracked);
        }

        foreach (var metaKey in metadata.Keys.ToList())
        {
            string normalized = NormalizeMetadataKey(metaKey);
            if (oldTracked.Contains(normalized) && !newKeySet.Contains(normalized))
                metadata.Remove(metaKey);
        }

        int baseLoadOrder = oldMeta != null && oldMeta.LoadOrder != UnassignedLoadOrder
            ? oldMeta.LoadOrder
            : UnassignedLoadOrder;
        int assignedSlot = 0;

        foreach (var nk in newKeys)
        {
            string key = ResolveMetadataKey(metadata, nk);
            if (string.IsNullOrEmpty(key)) key = nk;

            if (!metadata.TryGetValue(key, out var meta) || meta == null)
            {
                meta = new ModMetadata
                {
                    Name = Path.GetFileNameWithoutExtension(Path.GetFileName(key)),
                    Files = new List<string> { key },
                    IsEnabled = !preserveDisabled
                };
                metadata[key] = meta;
            }

            if (oldMeta != null && !IsConfigListKey(key))
            {
                if (!string.IsNullOrWhiteSpace(oldMeta.Details)) meta.Details = oldMeta.Details;
                if (baseLoadOrder != UnassignedLoadOrder)
                    meta.LoadOrder = baseLoadOrder + assignedSlot;
                if (!oldWasLoosePack &&
                    !string.IsNullOrWhiteSpace(oldMeta.Name) && !oldMeta.Name.Equals("Unknown Mod", StringComparison.OrdinalIgnoreCase))
                    meta.Name = oldMeta.Name;
                if (!string.IsNullOrWhiteSpace(oldMeta.Author) && !oldMeta.Author.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
                    meta.Author = oldMeta.Author;
                if (!string.IsNullOrWhiteSpace(oldMeta.Category) && !oldMeta.Category.Equals("General", StringComparison.OrdinalIgnoreCase))
                    meta.Category = oldMeta.Category;
            }

            if (meta.Files == null || meta.Files.Count == 0)
                meta.Files = new List<string> { key };

            if (!IsConfigListKey(key))
                assignedSlot++;
        }

        if (baseLoadOrder != UnassignedLoadOrder && assignedSlot > 1)
        {
            var placedSet = new HashSet<string>(
                newKeys.Select(k =>
                {
                    string resolved = ResolveMetadataKey(metadata, k);
                    return string.IsNullOrEmpty(resolved) ? k : resolved;
                }),
                StringComparer.OrdinalIgnoreCase);
            ShiftLoadOrdersAfterReplace(metadata, baseLoadOrder, assignedSlot, placedSet);
        }

        SaveMetadata(metadata);

        bool toggled = false;
        foreach (var nk in newKeys)
        {
            string activeKey = StripDisabledPrefix(nk);
            if (string.IsNullOrWhiteSpace(activeKey)) continue;

            if (preserveDisabled)
            {
                ToggleModEnabled(activeKey, false, out _);
                toggled = true;
            }
            else if (nk.StartsWith("Disabled/GameRoot/", StringComparison.OrdinalIgnoreCase))
            {
                ToggleModEnabled(activeKey, true, out _);
                toggled = true;
            }
        }
        if (toggled) metadata = LoadMetadata();

        foreach (var nk in newKeys)
        {
            string resolved = ResolveMetadataKey(metadata, nk);
            if (string.IsNullOrEmpty(resolved)) resolved = nk;
            if (!finalKeys.Contains(resolved, StringComparer.OrdinalIgnoreCase))
                finalKeys.Add(resolved);
        }

        _logger($"[NEXUS] Replaced mod '{oldKey}' -> {string.Join(", ", finalKeys)}");
        return finalKeys;
    }

    /// <summary>
    /// After a replace writes <paramref name="slotCount"/> consecutive orders starting at
    /// <paramref name="baseLoadOrder"/>, push later mods down so the block fits.
    /// </summary>
    private static void ShiftLoadOrdersAfterReplace(
        Dictionary<string, ModMetadata> metadata,
        int baseLoadOrder,
        int slotCount,
        HashSet<string> placedKeys)
    {
        if (metadata == null || slotCount <= 1 || baseLoadOrder == UnassignedLoadOrder) return;
        int shift = slotCount - 1;
        foreach (var kvp in metadata)
        {
            if (placedKeys != null && placedKeys.Contains(kvp.Key)) continue;
            var meta = kvp.Value;
            if (meta == null || meta.LoadOrder == UnassignedLoadOrder) continue;
            if (meta.LoadOrder > baseLoadOrder)
                meta.LoadOrder += shift;
        }
    }

    private static string StripDisabledPrefix(string key)
    {
        string norm = NormalizeStaticRel(key);
        return norm.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
            ? norm.Substring("Disabled/".Length)
            : norm;
    }

    private void TryDeletePhysicalModFile(string listKey)
    {
        if (string.IsNullOrWhiteSpace(listKey)) return;

        if (IsGameRootListEntry(listKey))
        {
            TryDeleteGameRootModFile(listKey, "[NEXUS] Superseded:");
            TryDeleteEmptyDisabledGameRootFolder();
            return;
        }

        string cleanF = listKey.Replace("Disabled/", "").Replace("Bundles/", "").Replace("Strings/", "");
        var possiblePaths = new List<string>
        {
            Path.Combine(GetActiveDataPath(), cleanF),
            Path.Combine(AppPaths.DisabledModsPath, cleanF),
            Path.Combine(GetActiveDataPath(), listKey.Replace("/", "\\")),
            GetFullPath(listKey)
        };
        foreach (var bundleDir in AppPaths.CreationBundleDirectories())
        {
            if (!string.IsNullOrEmpty(bundleDir))
                possiblePaths.Add(Path.Combine(bundleDir, cleanF));
        }

        string injBn = Path.GetFileName(listKey.Replace("\\", "/"));
        if (IsGameRootInjectorName(injBn))
        {
            if (!string.IsNullOrEmpty(AppPaths.GameInstallRoot))
                possiblePaths.Add(Path.Combine(AppPaths.GameInstallRoot, injBn));
            possiblePaths.Add(Path.Combine(AppPaths.ManagedStagingGameRootPath, injBn));
        }

        foreach (var path in possiblePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path)) continue;
            try
            {
                File.Delete(path);
                _logger($"[NEXUS] Removed superseded mod file: {path}");
            }
            catch (Exception ex)
            {
                _logger($"[ERROR] Failed to remove superseded file {path}: {ex.Message}");
            }
        }
    }

    public sealed class NexusRemoveFlags
    {
        public bool Url { get; set; }
        public bool ModId { get; set; }
        public bool FileId { get; set; }
        public bool Version { get; set; }
        public bool Uploaded { get; set; }

        public bool Any => Url || ModId || FileId || Version || Uploaded;
    }

    public bool UpdateNexusLinkage(
        string originalName,
        long? nexusModId,
        long? nexusFileId,
        string? nexusFileVersion,
        long? nexusFileUploaded,
        string? url = null,
        bool clearExisting = false,
        NexusRemoveFlags? remove = null)
    {
        var metadata = LoadMetadata();
        string key = ResolveMetadataKey(metadata, NormalizeMetadataKey(originalName));
        if (string.IsNullOrEmpty(key)) key = NormalizeMetadataKey(originalName);
        if (string.IsNullOrEmpty(key)) return false;

        if (!metadata.TryGetValue(key, out var meta) || meta == null)
        {
            meta = new ModMetadata
            {
                Name = Path.GetFileNameWithoutExtension(key),
                Files = new List<string> { key }
            };
            metadata[key] = meta;
        }

        remove ??= new NexusRemoveFlags();

        if (clearExisting)
        {
            meta.NexusModId = null;
            meta.NexusFileId = null;
            meta.NexusFileUploaded = null;
            meta.URL = "";
        }
        else
        {
            if (remove.Url) meta.URL = "";
            if (remove.ModId) meta.NexusModId = null;
            if (remove.FileId) meta.NexusFileId = null;
            if (remove.Uploaded) meta.NexusFileUploaded = null;
            if (remove.Version) meta.NexusFileVersion = "";
        }

        if (nexusModId.HasValue) meta.NexusModId = nexusModId;
        if (nexusFileId.HasValue) meta.NexusFileId = nexusFileId;
        if (!string.IsNullOrWhiteSpace(nexusFileVersion))
        {
            meta.NexusFileVersion = nexusFileVersion.Trim();
            meta.Version = meta.NexusFileVersion;
        }
        if (nexusFileUploaded.HasValue) meta.NexusFileUploaded = nexusFileUploaded;
        if (!string.IsNullOrWhiteSpace(url)) meta.URL = url.Trim();
        else if (nexusModId.HasValue && string.IsNullOrWhiteSpace(meta.URL) && !remove.Url)
            meta.URL = $"https://www.nexusmods.com/fallout76/mods/{nexusModId.Value}";

        SaveMetadata(metadata);
        return true;
    }

    private bool IsBundleModKey(Dictionary<string, ModMetadata> metadata, string modKey)
    {
        if (string.IsNullOrWhiteSpace(modKey)) return false;
        string normalized = NormalizeMetadataKey(modKey);
        if (normalized.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
            return true;

        string fileOnly = Path.GetFileName(normalized.Replace("Disabled/", ""));
        if (!string.IsNullOrWhiteSpace(fileOnly) &&
            metadata.TryGetValue($"Bundles/{fileOnly}", out var bundleMeta) &&
            bundleMeta.IsBundle)
        {
            return true;
        }

        string resolvedKey = ResolveMetadataKey(metadata, normalized);
        return !string.IsNullOrEmpty(resolvedKey) &&
               metadata.TryGetValue(resolvedKey, out var resolvedMeta) &&
               resolvedMeta.IsBundle;
    }

    private static bool IsCreationBundlePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch { return false; }

        foreach (var dir in AppPaths.CreationBundleDirectories())
        {
            if (string.IsNullOrEmpty(dir)) continue;
            string fullDir;
            try { fullDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { continue; }
            if (fullPath.StartsWith(fullDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private string? FindBundleFileOnDisk(string fileName, string? dataPath = null)
    {
        foreach (string path in FindAllBundleFileLocations(fileName, dataPath))
            return path;
        return null;
    }

    private List<string> FindAllBundleFileLocations(string fileName, string? dataPath = null)
    {
        var found = new List<string>();
        if (string.IsNullOrWhiteSpace(fileName)) return found;

        dataPath ??= GetActiveDataPath();
        var searchDirs = new List<string>();
        foreach (var bundleDir in AppPaths.CreationBundleDirectories())
        {
            if (!string.IsNullOrEmpty(bundleDir) && Directory.Exists(bundleDir))
                searchDirs.Add(bundleDir);
        }
        if (!string.IsNullOrEmpty(AppPaths.DisabledModsPath) && Directory.Exists(AppPaths.DisabledModsPath))
            searchDirs.Add(AppPaths.DisabledModsPath);
        if (!string.IsNullOrWhiteSpace(dataPath) && Directory.Exists(dataPath))
            searchDirs.Add(dataPath);

        foreach (string dir in searchDirs)
        {
            string candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate))
                found.Add(candidate);
        }

        return found;
    }

    private void RemoveLeftoverBundleCopies(string fileName, string keepPath, string dataPath)
    {
        foreach (string dir in AppPaths.CreationBundleDirectories().Append(AppPaths.DisabledModsPath))
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            string extra = Path.Combine(dir, fileName);
            if (File.Exists(extra) && !string.Equals(extra, keepPath, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(extra);
                _logger($"[BUNDLE] Removed leftover bundle copy: '{extra}'");
            }
        }
    }

    public List<string> RestoreParkedLooseConfigs()
    {
        var restored = new List<string>();
        if (string.IsNullOrWhiteSpace(AppPaths.DisabledModsPath) || !Directory.Exists(AppPaths.DisabledModsPath))
            return restored;

        foreach (var disabledKey in EnumerateDisabledLooseConfigListKeys().ToList())
        {
            string rel = disabledKey;
            if (rel.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
                rel = rel.Substring("Disabled/".Length);
            if (string.IsNullOrWhiteSpace(rel) || !ConfigFileMerger.IsRootLooseConfigPath(rel))
                continue;
            if (ShouldSkipParkedLooseConfigRestore(rel))
                continue;

            if (!ToggleModEnabled(disabledKey, true, out string? err))
            {
                if (!TryMoveModBetweenActiveAndDisabled(rel, true, out string moveErr))
                {
                    _logger($"[MIGRATION] Failed to restore parked config '{rel}': {err ?? moveErr}");
                    continue;
                }

                var metadata = LoadMetadata();
                MigrateDataModMetadataKey(metadata, NormalizeMetadataKey(rel), true);
                string key = NormalizeMetadataKey(rel);
                if (!metadata.TryGetValue(key, out var meta) || meta == null)
                {
                    metadata[key] = new ModMetadata
                    {
                        Name = Path.GetFileNameWithoutExtension(rel),
                        IsEnabled = true,
                        Files = new List<string> { key }
                    };
                }
                else
                {
                    meta.IsEnabled = true;
                    meta.Files = new List<string> { key };
                }
                metadata.Remove($"Disabled/{key}");
                metadata.Remove($"Disabled/{rel.Replace("\\", "/")}");
                SaveMetadata(metadata);
            }

            restored.Add(NormalizeMetadataKey(rel));
            _logger($"[MIGRATION] Restored parked loose config to Data: {rel}");
        }

        if (restored.Count > 0)
            InvalidateModsListCache();
        return restored;
    }

    private static bool ShouldSkipParkedLooseConfigRestore(string relativePath)
    {
        string name = Path.GetFileName(relativePath) ?? "";
        if (string.IsNullOrWhiteSpace(name)) return true;
        if (name.StartsWith("OPTIONAL-", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("_HowTo", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("README", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("SeventySix_", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private bool TryMoveModBetweenActiveAndDisabled(string relativePath, bool enable, out string error)
    {
        error = string.Empty;
        try
        {
            string rel = (relativePath ?? "").Replace("/", "\\").TrimStart('\\');
            if (string.IsNullOrWhiteSpace(rel))
            {
                error = "Mod file path is empty.";
                return false;
            }

            string dataFilePath = Path.Combine(GetActiveDataPath(), rel);
            string disabledFilePath = Path.Combine(AppPaths.DisabledModsPath, rel);

            if (!Directory.Exists(AppPaths.DisabledModsPath))
            {
                Directory.CreateDirectory(AppPaths.DisabledModsPath);
                _logger($"[MODS] Created Disabled Mods folder: {AppPaths.DisabledModsPath}");
            }

            bool dataExists = File.Exists(dataFilePath);
            bool disabledExists = File.Exists(disabledFilePath);
            if (!dataExists && !disabledExists)
            {
                error = "Mod file not found on this platform.";
                return false;
            }

            string vanillaRel = rel.Replace('\\', '/');
            if (enable && disabledExists)
            {
                string? destDir = Path.GetDirectoryName(dataFilePath);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);
                if (dataExists)
                    BackUpVanillaIfNeeded(dataFilePath, vanillaRel);
                File.Move(disabledFilePath, dataFilePath, true);
                _logger($"[MODS] Enabled mod: Moved '{rel}' from Disabled Mods to Data folder");
            }
            else if (!enable && dataExists)
            {
                string? destDir = Path.GetDirectoryName(disabledFilePath);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                    Directory.CreateDirectory(destDir);
                BackUpVanillaIfNeeded(dataFilePath, vanillaRel);
                File.Move(dataFilePath, disabledFilePath, true);
                RestoreVanillaIfBackedUp(dataFilePath, vanillaRel);
                _logger($"[MODS] Disabled mod: Moved '{rel}' to Disabled Mods folder");
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

