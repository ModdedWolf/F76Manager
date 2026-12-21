using System.Text.Json;

namespace F76ManagerApp.Managers;

public partial class ModManager
{
    public bool ApplyPresetLoadOrder(IReadOnlyList<string>? orderedPresetKeys, bool syncIni = true)
    {
        if (orderedPresetKeys == null || orderedPresetKeys.Count == 0)
        {
            if (syncIni) SyncArchiveListToCustomIni();
            return false;
        }

        var metadata = LoadMetadata();
        bool changed = ApplyLoadOrderToMetadata(
            metadata,
            orderedPresetKeys,
            raw => ResolveMetadataKey(metadata, raw));

        if (changed)
        {
            SaveMetadata(metadata);
            InvalidateModsListCache();
            _logger($"[PRESETS] Applied preset load order ({orderedPresetKeys.Count} entries).");
        }

        if (syncIni)
        {
            SyncArchiveListToCustomIni();
        }

        return changed;
    }

    internal static bool ApplyLoadOrderToMetadata(
        Dictionary<string, ModMetadata> metadata,
        IReadOnlyList<string>? orderedPresetKeys,
        Func<string, string>? keyResolver = null)
    {
        if (metadata == null || metadata.Count == 0 || orderedPresetKeys == null || orderedPresetKeys.Count == 0)
            return false;

        string ResolveKey(string raw)
        {
            string norm = NormalizeMetadataKey(raw);
            if (string.IsNullOrWhiteSpace(norm)) return "";
            if (keyResolver != null)
            {
                string resolved = keyResolver(norm);
                if (!string.IsNullOrEmpty(resolved) && metadata.ContainsKey(resolved))
                    return resolved;
            }
            if (metadata.ContainsKey(norm)) return norm;
            string clean = norm.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
                ? norm.Substring("Disabled/".Length)
                : norm;
            if (metadata.ContainsKey(clean)) return clean;
            if (metadata.ContainsKey("Disabled/" + clean)) return "Disabled/" + clean;
            if (metadata.ContainsKey("Bundles/" + clean)) return "Bundles/" + clean;
            if (metadata.ContainsKey("Loose/" + clean)) return "Loose/" + clean;
            return "";
        }

        var assignedKeys = new List<string>();
        var assignedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string raw in orderedPresetKeys)
        {
            string resolved = ResolveKey(raw);
            if (string.IsNullOrEmpty(resolved)) continue;
            if (assignedSet.Add(resolved))
                assignedKeys.Add(resolved);
        }

        if (assignedKeys.Count == 0)
            return false;

        var remainder = metadata.Keys
            .Where(k => !assignedSet.Contains(k))
            .OrderBy(k => metadata[k]?.LoadOrder ?? UnassignedLoadOrder)
            .ThenBy(k => !string.IsNullOrWhiteSpace(metadata[k]?.Name) ? metadata[k]!.Name : Path.GetFileNameWithoutExtension(k), StringComparer.OrdinalIgnoreCase)
            .ThenBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();

        bool changed = false;
        int orderIndex = 0;
        foreach (string k in assignedKeys)
        {
            if (metadata.TryGetValue(k, out var meta) && meta != null)
            {
                if (meta.LoadOrder != orderIndex)
                {
                    meta.LoadOrder = orderIndex;
                    changed = true;
                }
                orderIndex++;
            }
        }

        foreach (string k in remainder)
        {
            if (metadata.TryGetValue(k, out var meta) && meta != null)
            {
                if (meta.LoadOrder == UnassignedLoadOrder)
                    continue;
                if (meta.LoadOrder != orderIndex)
                {
                    meta.LoadOrder = orderIndex;
                    changed = true;
                }
                orderIndex++;
            }
        }

        return changed;
    }

    public void UpdateModOrder(List<string> currentOrder, bool updateMetadataLoadOrder = true)
    {
        try {
            _logger($"[DEPLOY] Initializing deployment... (Path: {GetActiveDataPath()})");
            
            var metadata = LoadMetadata();

            bool packedAny = false;
            foreach (string modName in currentOrder)
            {
                string key = modName;
                if (!metadata.ContainsKey(key))
                {
                    string fileName = Path.GetFileName(modName);
                    if (metadata.ContainsKey(fileName)) key = fileName;
                }
                if (!metadata.TryGetValue(key, out var looseMeta) || looseMeta == null) continue;
                if (!(looseMeta.IsLoose || key.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))) continue;
                if (!FilesHavePackableLooseAssets(looseMeta.Files)) continue;
                if (!looseMeta.IsEnabled) continue;

                if (TryPackLooseModToBa2(key, out var packErr))
                {
                    packedAny = true;
                    _logger($"[DEPLOY] Auto-packed loose pack '{key}' to BA2.");
                }
                else if (!string.IsNullOrWhiteSpace(packErr))
                {
                    _logger($"[DEPLOY] Auto-pack skipped for '{key}': {packErr}");
                }
            }
            if (packedAny)
                metadata = LoadMetadata();

            var archiveMods = new List<string>();
            var pluginMods = new List<string>();
            var processedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            
            if (updateMetadataLoadOrder) {
                _logger($"[ORDER] Refreshing load order for {currentOrder.Count} mods.");

                var enabledKeysInOrder = new List<string>();
                var enabledKeySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (string modName in currentOrder)
                {
                    string key = modName;
                    if (!metadata.ContainsKey(key))
                    {
                        string fileName = Path.GetFileName(modName);
                        if (metadata.ContainsKey(fileName)) key = fileName;
                    }

                    if (!metadata.ContainsKey(key))
                    {
                        metadata[key] = new ModMetadata
                        {
                            Name = Path.GetFileNameWithoutExtension(key),
                            Files = new List<string> { key },
                            IsEnabled = false,
                            LoadOrder = 9999
                        };
                    }

                    if (enabledKeySet.Add(key))
                    {
                        enabledKeysInOrder.Add(key);
                    }
                }

                var fullOrdered = metadata.Keys
                    .OrderBy(k =>
                    {
                        if (metadata.TryGetValue(k, out var m) && m != null) return m.LoadOrder;
                        return 9999;
                    })
                    .ThenBy(k =>
                    {
                        if (metadata.TryGetValue(k, out var m) && m != null && !string.IsNullOrWhiteSpace(m.Name))
                            return m.Name;
                        return Path.GetFileNameWithoutExtension(k);
                    }, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(k => k, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var enabledQueue = new Queue<string>(enabledKeysInOrder);
                int orderIndex = 0;
                foreach (string slotKey in fullOrdered)
                {
                    string assignKey = enabledKeySet.Contains(slotKey) && enabledQueue.Count > 0
                        ? enabledQueue.Dequeue()
                        : slotKey;
                    if (metadata.ContainsKey(assignKey))
                        metadata[assignKey].LoadOrder = orderIndex++;
                }

                SaveMetadata(metadata);
            }
            _logger($"[MODS] Saved metadata with {currentOrder.Count} reordered items.");

            foreach (string modName in currentOrder)
            {
                string key = modName;
                if (!metadata.ContainsKey(key)) {
                    string fileName = Path.GetFileName(modName);
                    if (metadata.ContainsKey(fileName)) key = fileName;
                }

                bool foundInMetadata = false;
                List<string> filesResult = new List<string>();

                if (metadata.ContainsKey(key)) {
                    filesResult.AddRange(metadata[key].Files);
                    if (!VirtualModMode)
                        EnsureModDirectories(AppPaths.DataPath, metadata[key].Directories);
                } 

                if (filesResult.Count == 0) {
                     string potentialPath = Path.Combine(GetActiveDataPath(), modName);
                     if (File.Exists(potentialPath)) {
                         filesResult.Add(modName);
                         _logger($"[DEPLOY] Found file on disk (fallback): {modName}");
                     } else if (IsGameRootInjectorName(Path.GetFileName(modName.Replace("\\", "/"))))
                     {
                         string fn = Path.GetFileName(modName.Replace("\\", "/"));
                         if (modName.Replace("\\", "/").StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase) ||
                             (VirtualModMode && File.Exists(Path.Combine(AppPaths.ManagedStagingGameRootPath, fn))) ||
                             (!VirtualModMode && !string.IsNullOrEmpty(AppPaths.GameInstallRoot) &&
                              File.Exists(Path.Combine(AppPaths.GameInstallRoot, fn))))
                         {
                             filesResult.Add($"GameRoot/{fn}");
                             _logger($"[DEPLOY] Found game-root injector on disk (fallback): {fn}");
                         }
                         else
                             _logger($"[DEPLOY] WARNING: Game-root injector not found on disk: {modName}");
                     } else {
                         _logger($"[DEPLOY] WARNING: Mod not found in metadata or disk: {modName}");
                     }
                }

                foreach (string relativePath in filesResult)
                {
                    string normalizedPath = NormalizeBundleRelativePath(key, relativePath);
                    if (processedFiles.Contains(normalizedPath)) continue;

                    if (normalizedPath.StartsWith("CoreIni/", StringComparison.OrdinalIgnoreCase))
                    {
                        processedFiles.Add(normalizedPath);
                        continue;
                    }

                    if (!VirtualModMode)
                    {
                        if (ConfigFileMerger.IsRootLooseConfigPath(normalizedPath))
                        {
                            try
                            {
                                string sourcePath = GetFullPath(normalizedPath);
                                string destinationPath = GetManagedRuntimeDestinationPath(normalizedPath);
                                if (!string.IsNullOrEmpty(destinationPath) && File.Exists(sourcePath))
                                {
                                    string? destinationDir = Path.GetDirectoryName(destinationPath);
                                    if (!string.IsNullOrEmpty(destinationDir) && !Directory.Exists(destinationDir))
                                    {
                                        Directory.CreateDirectory(destinationDir);
                                    }

                                    if (NeedsRuntimeCopy(sourcePath, destinationPath))
                                    {
                                        TrackManagedFileArtifact(destinationPath);
                                        File.Copy(sourcePath, destinationPath, true);
                                        _logger($"[DEPLOY] Staged loose config: {normalizedPath}");
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                _logger($"[ERROR] Failed to stage loose config {normalizedPath}: {ex.Message}");
                            }

                            processedFiles.Add(normalizedPath);
                            continue;
                        }
                    }

                    if (!VirtualModMode && normalizedPath.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
                    {
                        string sourcePath = GetFullPath(normalizedPath);
                        // Stage into Data root so the game can load the bare filename from the INI.
                        string destPath = Path.Combine(AppPaths.DataPath, Path.GetFileName(normalizedPath));
                        
                        if (File.Exists(sourcePath))
                        {
                            try
                            {
                                string destDir = Path.GetDirectoryName(destPath);
                                if (!Directory.Exists(destDir)) Directory.CreateDirectory(destDir);
                                
                                if (NeedsRuntimeCopy(sourcePath, destPath))
                                {
                                    if (!File.Exists(destPath))
                                    {
                                        TrackManagedFileArtifact(destPath);
                                    }
                                    File.Copy(sourcePath, destPath, true);
                                    _logger($"[DEPLOY] Staged bundle: {normalizedPath} -> {Path.GetFileName(normalizedPath)}");
                                }

                                // Remove stale Data\Bundles\ copy from older deploys.
                                string staleSubfolder = Path.Combine(AppPaths.DataPath, "Bundles", Path.GetFileName(normalizedPath));
                                if (File.Exists(staleSubfolder) &&
                                    !string.Equals(Path.GetFullPath(staleSubfolder), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
                                {
                                    try { File.Delete(staleSubfolder); }
                                    catch (Exception delEx)
                                    {
                                        _logger($"[DEPLOY] Could not remove stale Data\\Bundles copy: {delEx.Message}");
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                _logger($"[ERROR] Failed to stage bundle {normalizedPath}: {ex.Message}");
                            }
                        }
                    }

                    if (normalizedPath.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase))
                    {
                        string injFn = Path.GetFileName(normalizedPath);
                        try
                        {
                            if (VirtualModMode)
                            {
                                if (!Directory.Exists(AppPaths.ManagedStagingGameRootPath))
                                    Directory.CreateDirectory(AppPaths.ManagedStagingGameRootPath);
                                string stagedDest = Path.Combine(AppPaths.ManagedStagingGameRootPath, injFn);
                                string srcDisabled = GetDisabledGameRootFilePath(injFn);
                                string srcStaged = stagedDest;
                                string? copyFrom = null;
                                if (File.Exists(srcDisabled))
                                    copyFrom = srcDisabled;
                                else if (File.Exists(srcStaged))
                                    copyFrom = srcStaged;

                                if (copyFrom != null &&
                                    NeedsRuntimeCopy(copyFrom, stagedDest))
                                {
                                    File.Copy(copyFrom, stagedDest, true);
                                    _logger($"[DEPLOY] Staged game-root file: {injFn}");
                                }
                            }
                            else if (!string.IsNullOrEmpty(AppPaths.GameInstallRoot))
                            {
                                string liveDest = Path.Combine(AppPaths.GameInstallRoot, injFn);
                                string dis = GetDisabledGameRootFilePath(injFn);
                                string staged = Path.Combine(AppPaths.ManagedStagingGameRootPath, injFn);
                                if (File.Exists(dis) &&
                                    NeedsRuntimeCopy(dis, liveDest))
                                {
                                    File.Copy(dis, liveDest, true);
                                    _logger($"[DEPLOY] Placed game-root file from Disabled Mods: {injFn}");
                                }
                                else if (!File.Exists(liveDest) && File.Exists(staged))
                                {
                                    File.Copy(staged, liveDest, true);
                                    _logger($"[DEPLOY] Placed game-root file from staging: {injFn}");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger($"[ERROR] Failed to sync game-root file {injFn}: {ex.Message}");
                        }

                        processedFiles.Add(normalizedPath);
                        continue;
                    }

                    string ext = Path.GetExtension(normalizedPath).ToLowerInvariant();
                    if (ext == ".ba2") 
                    {
                        archiveMods.Add(normalizedPath);
                        processedFiles.Add(normalizedPath);
                    }
                    else if (ext == ".esm" || ext == ".esp") 
                    {
                        string fileName = Path.GetFileName(normalizedPath);
                        pluginMods.Add(fileName);
                        processedFiles.Add(normalizedPath);
                    }
                }
            }

            string archiveKey = DetectArchiveKey();
            _logger($"[DEPLOY] Using INI key: {archiveKey}");

            if (VirtualModMode)
            {
                _logger("[DEPLOY] Virtual Mod Mode enabled: staged mod state saved. Runtime apply happens when launching from F76 Manager.");
                _statusReporter("info", "Virtual Mod Mode: staged mod state saved. Mods are applied only when you launch the game from F76 Manager, then cleaned after exit.");
                return;
            }

            foreach (var mod in archiveMods)
            {
                if (mod.Contains(" "))
                    _logger($"[WARNING] Mod filename '{mod}' contains spaces. This may prevent it from loading in-game. Consider renaming it.");
            }

            SyncArchiveListToCustomIni(archiveMods);
            
            UpdatePluginsTxt(pluginMods);

            UpdateStringMods();

            _logger("[MODS] Load order successfully applied.");
        } catch (Exception ex) {
            _logger($"[ERROR] UpdateModOrder failed: {ex.Message}");
            throw;
        }
    }

    public void PrepareManagedRuntimeState(List<string> currentOrder)
    {
        if (!VirtualModMode) return;

        try
        {
            _logger($"[MANAGED] Preparing runtime state for {currentOrder.Count} mods...");
            var metadata = LoadMetadata();
            var archiveMods = new List<string>();
            var pluginMods = new List<string>();
            var processedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool metadataDirty = false;
            int placedConfigs = 0;

            foreach (string modName in currentOrder)
            {
                string key = modName;
                if (!metadata.ContainsKey(key))
                {
                    string fileName = Path.GetFileName(modName);
                    if (metadata.ContainsKey(fileName)) key = fileName;
                }

                var filesResult = new List<string>();
                if (metadata.ContainsKey(key))
                {
                    filesResult.AddRange(metadata[key].Files);
                    EnsureModDirectories(AppPaths.DataPath, metadata[key].Directories);
                }

                if (IsGameRootModListPath(modName.Replace("\\", "/")))
                {
                    filesResult.Add($"GameRoot/{Path.GetFileName(modName.Replace("\\", "/"))}");
                }
                else if (filesResult.Count == 0)
                {
                    string potentialPath = Path.Combine(AppPaths.ManagedStagingDataPath, modName);
                    if (File.Exists(potentialPath)) filesResult.Add(modName);
                    else if (IsGameRootInjectorName(Path.GetFileName(modName.Replace("\\", "/"))))
                    {
                        string fn = Path.GetFileName(modName.Replace("\\", "/"));
                        string grPath = Path.Combine(AppPaths.ManagedStagingGameRootPath, fn);
                        if (File.Exists(grPath)) filesResult.Add($"GameRoot/{fn}");
                    }
                }

                for (int i = 0; i < filesResult.Count; i++)
                {
                    string normalizedPath = NormalizeBundleRelativePath(key, filesResult[i]);
                    string injectorName = Path.GetFileName(normalizedPath);
                    if (IsGameRootInjectorName(injectorName))
                        normalizedPath = $"GameRoot/{injectorName}";
                    if (processedFiles.Contains(normalizedPath)) continue;

                    string sourcePath = GetManagedRuntimeSourcePath(normalizedPath);
                    string destinationPath = GetManagedRuntimeDestinationPath(normalizedPath);
                    if (string.IsNullOrEmpty(destinationPath))
                    {
                        processedFiles.Add(normalizedPath);
                        continue;
                    }

                    if (!File.Exists(sourcePath))
                    {
                        if (ConfigFileMerger.IsLooseConfigExtension(Path.GetExtension(normalizedPath)) &&
                            !IsGameRootListEntry(normalizedPath) &&
                            TryResolveMissingStagedConfig(normalizedPath, out string foundRel, out string foundAbs))
                        {
                            _logger($"[MANAGED] Resolved missing config '{normalizedPath}' -> '{foundRel}'");
                            if (metadata.TryGetValue(key, out var meta) && meta?.Files != null)
                            {
                                for (int fi = 0; fi < meta.Files.Count; fi++)
                                {
                                    if (string.Equals(meta.Files[fi].Replace("\\", "/"), normalizedPath, StringComparison.OrdinalIgnoreCase))
                                    {
                                        meta.Files[fi] = foundRel;
                                        metadataDirty = true;
                                        break;
                                    }
                                }
                            }
                            normalizedPath = foundRel;
                            sourcePath = foundAbs;
                            destinationPath = GetManagedRuntimeDestinationPath(normalizedPath);
                            if (string.IsNullOrEmpty(destinationPath))
                            {
                                processedFiles.Add(normalizedPath);
                                continue;
                            }
                        }
                        else
                        {
                            _logger($"[MANAGED] Source file missing, skipping: {sourcePath}");
                            processedFiles.Add(normalizedPath);
                            continue;
                        }
                    }

                    if (!PlaceManagedRuntimeFile(sourcePath, destinationPath, normalizedPath, ref placedConfigs))
                        continue;

                    processedFiles.Add(normalizedPath);

                    string ext = Path.GetExtension(normalizedPath).ToLowerInvariant();
                    if (ext == ".ba2")
                    {
                        archiveMods.Add(normalizedPath);
                    }
                    else if (ext == ".esm" || ext == ".esp")
                    {
                        pluginMods.Add(Path.GetFileName(normalizedPath));
                    }
                }
            }

            placedConfigs += PlaceRemainingStagedLooseConfigs(metadata, processedFiles);

            if (metadataDirty)
                SaveMetadata(metadata);

            SyncArchiveListToCustomIni(archiveMods, skipVirtualModeGuard: true);
            UpdatePluginsTxt(pluginMods);

            _logger($"[MANAGED] Runtime state prepared. Archives={archiveMods.Count}, Plugins={pluginMods.Count}, Configs={placedConfigs}");
        }
        catch (Exception ex)
        {
            _logger($"[ERROR] PrepareManagedRuntimeState failed: {ex.Message}");
            throw;
        }
    }

    private bool PlaceManagedRuntimeFile(string sourcePath, string destinationPath, string normalizedPath, ref int placedConfigs)
    {
        try
        {
            string? destinationDir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(destinationDir) && !Directory.Exists(destinationDir))
                Directory.CreateDirectory(destinationDir);

            bool isConfig = ConfigFileMerger.IsLooseConfigExtension(Path.GetExtension(normalizedPath));
            if (NeedsRuntimeCopy(sourcePath, destinationPath))
            {
                TrackManagedFileArtifact(destinationPath);
                File.Copy(sourcePath, destinationPath, true);
                if (isConfig)
                {
                    placedConfigs++;
                    _logger($"[MANAGED] Placed config: {normalizedPath}");
                }
            }
            else if (isConfig)
            {
                TrackManagedFileArtifact(destinationPath);
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger($"[MANAGED] Failed to place '{normalizedPath}': {ex.Message}");
            return false;
        }
    }

    private int PlaceRemainingStagedLooseConfigs(
        Dictionary<string, ModMetadata> metadata,
        HashSet<string> processedFiles)
    {
        int placed = 0;
        string stagingData = AppPaths.ManagedStagingDataPath;
        if (string.IsNullOrWhiteSpace(stagingData) || !Directory.Exists(stagingData))
            return 0;

        foreach (string rel in EnumerateLooseConfigListKeys(stagingData))
        {
            string key = NormalizeMetadataKey(rel);
            if (string.IsNullOrWhiteSpace(key) || processedFiles.Contains(key))
                continue;
            if (IsLooseConfigMarkedDisabled(metadata, key))
                continue;

            string sourcePath = GetManagedRuntimeSourcePath(key);
            string destinationPath = GetManagedRuntimeDestinationPath(key);
            if (string.IsNullOrEmpty(destinationPath) || !File.Exists(sourcePath))
                continue;

            if (PlaceManagedRuntimeFile(sourcePath, destinationPath, key, ref placed))
                processedFiles.Add(key);
        }

        return placed;
    }

    private static bool IsLooseConfigMarkedDisabled(Dictionary<string, ModMetadata> metadata, string key)
    {
        if (metadata.TryGetValue(key, out var meta) && meta != null && !meta.IsEnabled)
            return true;

        string disabledKey = key.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
            ? key
            : $"Disabled/{key}";
        if (metadata.TryGetValue(disabledKey, out var disabledMeta) && disabledMeta != null && !disabledMeta.IsEnabled)
            return true;

        return false;
    }

    private bool TryResolveMissingStagedConfig(string normalizedPath, out string foundRel, out string foundAbs)
    {
        foundRel = "";
        foundAbs = "";
        string stagingData = AppPaths.ManagedStagingDataPath;
        if (string.IsNullOrWhiteSpace(stagingData) || !Directory.Exists(stagingData))
            return false;

        string fileName = Path.GetFileName(normalizedPath);
        if (string.IsNullOrWhiteSpace(fileName))
            return false;

        List<string> matches;
        try
        {
            matches = Directory.EnumerateFiles(stagingData, fileName, SearchOption.AllDirectories)
                .ToList();
        }
        catch
        {
            return false;
        }

        if (matches.Count != 1)
            return false;

        foundAbs = matches[0];
        foundRel = Path.GetRelativePath(stagingData, foundAbs).Replace("\\", "/");
        if (string.IsNullOrWhiteSpace(foundRel) ||
            !ConfigFileMerger.IsLooseConfigExtension(Path.GetExtension(foundRel)))
            return false;

        return true;
    }

    private string GetManagedRuntimeSourcePath(string normalizedPath)
    {
        if (normalizedPath.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
        {
            return GetFullPath(normalizedPath);
        }

        if (normalizedPath.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase))
        {
            string fn = Path.GetFileName(normalizedPath.Substring("GameRoot/".Length));
            return Path.Combine(AppPaths.ManagedStagingGameRootPath, fn);
        }

        return Path.Combine(AppPaths.ManagedStagingDataPath, normalizedPath.Replace("/", "\\"));
    }

    public bool RefreshLiveRuntimeConfigCopy(string relativePath)
    {
        if (!VirtualModMode || string.IsNullOrWhiteSpace(relativePath)) return false;
        string normalizedPath = relativePath.Replace("\\", "/").Trim();
        if (normalizedPath.StartsWith("CoreIni/", StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!ConfigFileMerger.IsLooseConfigExtension(Path.GetExtension(normalizedPath)))
            return false;

        try
        {
            string sourcePath = GetManagedRuntimeSourcePath(normalizedPath);
            string destinationPath = GetManagedRuntimeDestinationPath(normalizedPath);
            if (string.IsNullOrEmpty(destinationPath) || !File.Exists(sourcePath) || !File.Exists(destinationPath))
                return false;
            if (!NeedsRuntimeCopy(sourcePath, destinationPath))
                return false;

            File.Copy(sourcePath, destinationPath, true);
            _logger($"[MANAGED] Refreshed live config copy: {normalizedPath}");
            return true;
        }
        catch (Exception ex)
        {
            _logger($"[MANAGED] Failed to refresh live config copy {normalizedPath}: {ex.Message}");
            return false;
        }
    }

    private static bool NeedsRuntimeCopy(string sourcePath, string destinationPath)
    {
        if (!File.Exists(destinationPath)) return true;
        if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase))
            return false;

        return !HasSameContent(sourcePath, destinationPath);
    }

    /// <summary>
    /// Size alone is not enough: an uncompressed mod keeps its size when it is rebuilt with other settings.
    /// </summary>
    private static bool HasSameContent(string a, string b)
    {
        try
        {
            var fa = new FileInfo(a);
            var fb = new FileInfo(b);
            if (!fa.Exists || !fb.Exists || fa.Length != fb.Length) return false;
            // A copy keeps the original's date, so archives only have to be read when the dates differ.
            if (fa.LastWriteTimeUtc == fb.LastWriteTimeUtc && !ConfigFileMerger.IsLooseConfigExtension(fa.Extension))
                return true;

            using var sa = fa.OpenRead();
            using var sb = fb.OpenRead();
            var bufferA = new byte[1 << 20];
            var bufferB = new byte[1 << 20];
            while (true)
            {
                int read = sa.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
                if (sb.ReadAtLeast(bufferB, bufferB.Length, throwOnEndOfStream: false) != read) return false;
                if (read == 0) return true;
                if (!bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read))) return false;
            }
        }
        catch
        {
            return false;
        }
    }

    private string GetManagedRuntimeDestinationPath(string normalizedPath)
    {
        if (normalizedPath.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(AppPaths.GameInstallRoot)) return "";
            string fn = Path.GetFileName(normalizedPath.Substring("GameRoot/".Length));
            return Path.Combine(AppPaths.GameInstallRoot, fn);
        }

        if (normalizedPath.StartsWith("CoreIni/", StringComparison.OrdinalIgnoreCase))
            return "";

        if (string.IsNullOrEmpty(AppPaths.DataPath)) return "";

        if (normalizedPath.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
        {
            // Game loads archives from Data root, not Data\Bundles.
            return Path.Combine(AppPaths.DataPath, Path.GetFileName(normalizedPath));
        }

        if (normalizedPath.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase))
        {
            string fileName = normalizedPath.Substring("Strings/".Length).Replace("/", "\\");
            return Path.Combine(AppPaths.StringsPath, fileName);
        }

        return Path.Combine(AppPaths.DataPath, normalizedPath.Replace("/", "\\"));
    }

    private void UpdatePluginsTxt(List<string> plugins)
    {
        try {
            string pluginsPath = AppPaths.PluginsFilePath;
            string fallout76Dir = Path.GetDirectoryName(pluginsPath) ?? "";

            if (!string.IsNullOrEmpty(fallout76Dir) && !Directory.Exists(fallout76Dir)) Directory.CreateDirectory(fallout76Dir);
            TrackPluginsSnapshot();

            var lines = plugins.Select(p => "*" + p).ToList();
            File.WriteAllLines(pluginsPath, lines);
            _logger($"[MODS] plugins.txt updated with {plugins.Count} plugins.");
        } catch (Exception ex) {
            _logger($"[ERROR] Failed to update plugins.txt: {ex.Message}");
        }
    }



    private void UpdateStringMods()
    {
        try {
            string stringsDir = Path.Combine(GetActiveDataPath(), "Strings");
            if (!Directory.Exists(stringsDir)) return;

            var stringFiles = Directory.GetFiles(stringsDir, "*.*")
                .Where(f => f.EndsWith(".strings", StringComparison.OrdinalIgnoreCase) || 
                            f.EndsWith(".dlstrings", StringComparison.OrdinalIgnoreCase) || 
                            f.EndsWith(".ilstrings", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileName)
                .ToList();

            _logger($"[MODS] detected {stringFiles.Count} string files in Data/Strings.");
        } catch (Exception ex) {
             _logger($"[ERROR] UpdateStringMods failed: {ex.Message}");
        }
    }

    private bool IsVanillaFile(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath)) return false;
        if (relativePath.Replace("\\", "/").StartsWith("CoreIni/", StringComparison.OrdinalIgnoreCase))
            return false;
        // Game-folder DLL mods (and their configs) tracked under GameRoot/ are always mod files.
        if (IsGameRootListEntry(relativePath))
            return false;
        string name = Path.GetFileName(relativePath);

        if (name.Equals("Fallout76Custom.ini", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Equals("Fallout76Prefs.ini", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Equals("Project76Custom.ini", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Equals("Project76Prefs.ini", StringComparison.OrdinalIgnoreCase)) return false;

        // DLLs: only game-folder shipped libraries are vanilla. Injectors and plugin
        // DLLs (including Fallout76_*.dll under XSCAL) are mod files.
        if (Path.GetExtension(name).Equals(".dll", StringComparison.OrdinalIgnoreCase))
            return IsVanillaGameRootDll(name);

        if (name.StartsWith("SeventySix", StringComparison.OrdinalIgnoreCase)) {
             string ext = Path.GetExtension(name).ToLowerInvariant();
             if (ext != ".strings" && ext != ".dlstrings" && ext != ".ilstrings") return true;
        }

        if (name.Contains("Outline", StringComparison.OrdinalIgnoreCase)) return false; 
        if (name.Contains("ESP_", StringComparison.OrdinalIgnoreCase)) return false;

        if (name.StartsWith("Fallout76", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals("Fallout76.esm", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals("NW.esm", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals("Update.esm", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals("DLCCoast.esm", StringComparison.OrdinalIgnoreCase)) return true;

        var vanilla = GetBaseArchives();
        return vanilla.Any(v => v.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// True when <paramref name="fileName"/> is a DLL that ships beside Fallout76.exe
    /// and is not a managed game-root injector (dxgi.dll / d3d11.dll).
    /// </summary>
    private static bool IsVanillaGameRootDll(string? fileName)
    {
        string name = Path.GetFileName(fileName ?? "");
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (!Path.GetExtension(name).Equals(".dll", StringComparison.OrdinalIgnoreCase)) return false;
        if (IsGameRootInjectorName(name)) return false;

        string installRoot = AppPaths.GameInstallRoot;
        if (string.IsNullOrEmpty(installRoot)) return false;
        return File.Exists(Path.Combine(installRoot, name));
    }

    private List<string> GetBaseArchives()
    {
        return new List<string> {
            "Fallout76 - Animations.ba2",
            "Fallout76 - Interface.ba2",
            "Fallout76 - Main.ba2",
            "Fallout76 - Meshes.ba2",
            "Fallout76 - Meshes2.ba2",
            "Fallout76 - Sounds.ba2",
            "Fallout76 - Startup.ba2",
            "Fallout76 - Textures.ba2",
            "Fallout76 - Textures2.ba2",
            "Fallout76 - Textures3.ba2",
            "Fallout76 - Textures4.ba2",
            "Fallout76 - Textures5.ba2",
            "Fallout76 - Textures6.ba2"
        };
    }

    private string DetectArchiveKey()
    {
        const string archive2Key = "sResourceArchive2List";
        const string indexFileKey = "sResourceIndexFileList";

        if (!string.IsNullOrEmpty(ArchiveKeyPreference) && ArchiveKeyPreference != "auto")
        {
            _logger($"[INI-DETECT] Using user preference: {ArchiveKeyPreference}");
            return ArchiveKeyPreference;
        }

        try
        {
            string customIni = AppPaths.CustomIniPath;
            if (!File.Exists(customIni)) return archive2Key;

            string archive2Val = _configManager.ReadIniValue(customIni, "Archive", archive2Key);
            string indexFileVal = _configManager.ReadIniValue(customIni, "Archive", indexFileKey);

            bool hasArchive2 = archive2Val != null;
            bool hasIndexFile = indexFileVal != null;

            if (hasIndexFile && !hasArchive2)
            {
                _logger($"[INI-DETECT] Found {indexFileKey} only — using it.");
                return indexFileKey;
            }

            return archive2Key;
        }
        catch (Exception ex)
        {
            _logger($"[INI-DETECT] Detection failed, defaulting to {archive2Key}: {ex.Message}");
            return archive2Key;
        }
    }

    private static string NormalizeArchiveForIni(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        string n = path.Replace("\\", "/").Trim();
        if (n.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
            n = n.Substring("Disabled/".Length);
        // Game Data only loads bare archive names (not Bundles/ subpaths).
        return Path.GetFileName(n);
    }

    private List<string> CollectDeployArchivesForModOrder(List<string> modOrder, Dictionary<string, ModMetadata> metadata)
    {
        var archiveMods = new List<string>();
        var processedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string modName in modOrder)
        {
            string key = modName;
            if (!metadata.ContainsKey(key))
            {
                string fileName = Path.GetFileName(modName);
                if (metadata.ContainsKey(fileName)) key = fileName;
            }

            var filesResult = new List<string>();
            if (metadata.ContainsKey(key))
                filesResult.AddRange(metadata[key].Files);

            if (filesResult.Count == 0)
            {
                string potentialPath = Path.Combine(GetActiveDataPath(), modName);
                if (File.Exists(potentialPath))
                    filesResult.Add(modName);
            }

            foreach (string relativePath in filesResult)
            {
                string normalizedPath = relativePath.Replace("\\", "/");
                if (processedFiles.Contains(normalizedPath)) continue;

                if (ConfigFileMerger.IsRootLooseConfigPath(normalizedPath))
                {
                    processedFiles.Add(normalizedPath);
                    continue;
                }

                if (normalizedPath.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase))
                {
                    processedFiles.Add(normalizedPath);
                    continue;
                }

                if (Path.GetExtension(normalizedPath).Equals(".ba2", StringComparison.OrdinalIgnoreCase))
                {
                    archiveMods.Add(NormalizeArchiveForIni(normalizedPath));
                    processedFiles.Add(normalizedPath);
                }
            }
        }

        return archiveMods;
    }

    private List<string> GetEnabledModNamesInLoadOrder()
    {
        return GetModsList()
            .Where(m => m.status == "enabled")
            .OrderBy(m => m.loadOrder)
            .Select(m => m.originalName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();
    }

    public List<string> GetExpectedEnabledArchiveList()
    {
        var metadata = LoadMetadata();
        var modOrder = GetEnabledModNamesInLoadOrder();
        return CollectDeployArchivesForModOrder(modOrder, metadata);
    }

    private static string NormalizeBundleRelativePath(string modKey, string? relativePath)
    {
        string normalized = (relativePath ?? "").Replace("\\", "/").Trim();
        if (string.IsNullOrWhiteSpace(normalized)) return normalized;
        string normalizedKey = (modKey ?? "").Replace("\\", "/").Trim();
        if (normalizedKey.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase) &&
            !normalized.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase) &&
            !normalized.StartsWith("CoreIni/", StringComparison.OrdinalIgnoreCase) &&
            !normalized.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase) &&
            !normalized.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase) &&
            !normalized.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase) &&
            normalized.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase))
        {
            return $"Bundles/{Path.GetFileName(normalized)}";
        }
        return normalized;
    }

    private void CleanupStaleDataCopyAfterBundleRename(
        string oldBundlePath,
        string newBundlePath,
        Dictionary<string, ModMetadata> metadata)
    {
        if (VirtualModMode || string.IsNullOrWhiteSpace(AppPaths.DataPath)) return;
        string oldFileName = Path.GetFileName(oldBundlePath);
        string newFileName = Path.GetFileName(newBundlePath);
        if (string.IsNullOrWhiteSpace(oldFileName) ||
            string.Equals(oldFileName, newFileName, StringComparison.OrdinalIgnoreCase) ||
            IsVanillaFile(oldFileName))
            return;

        if (metadata.ContainsKey(oldFileName)) return;

        string oldDataCopy = Path.Combine(AppPaths.DataPath, oldFileName);
        if (!File.Exists(oldDataCopy)) return;

        try
        {
            if (string.Equals(Path.GetFullPath(oldDataCopy), Path.GetFullPath(newBundlePath), StringComparison.OrdinalIgnoreCase))
                return;
            File.Delete(oldDataCopy);
            _logger($"[MODS] Removed old staged creation from Data: {oldFileName}");
        }
        catch (Exception ex)
        {
            _logger($"[MODS] Could not remove old staged creation '{oldFileName}' from Data: {ex.Message}");
        }
    }

    private void StageEnabledCreationBundlesToData()
    {
        if (VirtualModMode || string.IsNullOrWhiteSpace(AppPaths.DataPath) || !Directory.Exists(AppPaths.DataPath))
            return;

        var metadata = LoadMetadata();
        foreach (var (key, meta) in metadata)
        {
            if (meta is not { IsEnabled: true }) continue;
            string normalizedKey = NormalizeMetadataKey(key);
            if (!normalizedKey.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase)) continue;

            var files = (meta.Files != null && meta.Files.Count > 0)
                ? meta.Files
                : new List<string> { normalizedKey };

            foreach (var raw in files)
            {
                string bundleRel = NormalizeBundleRelativePath(normalizedKey, raw);
                if (!bundleRel.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase) ||
                    !bundleRel.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase))
                    continue;

                string fileName = Path.GetFileName(bundleRel);
                if (string.IsNullOrWhiteSpace(fileName)) continue;

                string sourcePath = GetFullPath(bundleRel);
                if (!File.Exists(sourcePath)) continue;

                string destPath = Path.Combine(AppPaths.DataPath, fileName);
                try
                {
                    if (NeedsRuntimeCopy(sourcePath, destPath))
                    {
                        if (!File.Exists(destPath))
                            TrackManagedFileArtifact(destPath);
                        File.Copy(sourcePath, destPath, true);
                        _logger($"[ARCHIVE-SYNC] Staged creation: {bundleRel} -> {fileName}");
                    }
                }
                catch (Exception ex)
                {
                    _logger($"[ARCHIVE-SYNC] Failed to stage creation {bundleRel}: {ex.Message}");
                }
            }
        }
    }

    private bool AreEnabledCreationBundlesStagedInData()
    {
        if (VirtualModMode || string.IsNullOrWhiteSpace(AppPaths.DataPath) || !Directory.Exists(AppPaths.DataPath))
            return true;

        var metadata = LoadMetadata();
        foreach (var (key, meta) in metadata)
        {
            if (meta is not { IsEnabled: true }) continue;
            string normalizedKey = NormalizeMetadataKey(key);
            if (!normalizedKey.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase)) continue;

            var files = (meta.Files != null && meta.Files.Count > 0)
                ? meta.Files
                : new List<string> { normalizedKey };

            foreach (var raw in files)
            {
                string bundleRel = NormalizeBundleRelativePath(normalizedKey, raw);
                if (!bundleRel.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase) ||
                    !bundleRel.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase))
                    continue;

                string sourcePath = GetFullPath(bundleRel);
                if (!File.Exists(sourcePath)) continue;

                string destPath = Path.Combine(AppPaths.DataPath, Path.GetFileName(bundleRel));
                if (NeedsRuntimeCopy(sourcePath, destPath))
                    return false;
            }
        }
        return true;
    }

    public void SyncArchiveListToCustomIni(IEnumerable<string>? archiveMods = null, bool skipVirtualModeGuard = false)
    {
        if (VirtualModMode && !skipVirtualModeGuard)
        {
            _logger("[ARCHIVE-SYNC] Virtual Mod Mode: skipping live Custom.ini write (applied at launch).");
            return;
        }

        RestoreReplacedShaders();

        try
        {
            StageEnabledCreationBundlesToData();
        }
        catch (Exception ex)
        {
            _logger($"[ARCHIVE-SYNC] Bundle staging failed: {ex.Message}");
        }

        try
        {
            var raw = (archiveMods ?? GetExpectedEnabledArchiveList()).ToList();
            var normalized = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in raw)
            {
                string n = NormalizeArchiveForIni(entry);
                if (string.IsNullOrWhiteSpace(n)) continue;
                if (!seen.Add(n)) continue;
                normalized.Add(n);
            }

            EnsureTextureCompanionsInArchiveList(normalized, seen);

            string archiveKey = DetectArchiveKey();
            string archiveList = string.Join(",", normalized);
            TrackArchiveKeySnapshots(archiveKey);
            _configManager.UpdateBothInis("Archive", archiveKey, archiveList, onlyCustom: true);
            _configManager.EnsureCustomFovStable();
            _logger($"[ARCHIVE-SYNC] Wrote {normalized.Count} archive(s) to Custom.ini ({archiveKey}).");
        }
        catch (Exception ex)
        {
            _logger($"[ARCHIVE-SYNC] Failed: {ex.Message}");
        }
    }

    private void EnsureTextureCompanionsInArchiveList(List<string> archives, HashSet<string> seen)
    {
        for (int i = archives.Count - 1; i >= 0; i--)
        {
            string name = archives[i];
            if (!name.EndsWith(" - Textures.ba2", StringComparison.OrdinalIgnoreCase)) continue;
            string stem = name.Substring(0, name.Length - " - Textures.ba2".Length);
            string[] mainCandidates = { stem + ".ba2", stem + " - Main.ba2" };
            if (mainCandidates.Any(seen.Contains)) continue;
            // Textures-only mods have no main archive at all; only drop when the main one was disabled.
            bool mainIsDisabled = !string.IsNullOrWhiteSpace(AppPaths.DisabledModsPath) &&
                mainCandidates.Any(m => File.Exists(Path.Combine(AppPaths.DisabledModsPath, m)));
            if (!mainIsDisabled) continue;
            seen.Remove(name);
            archives.RemoveAt(i);
        }
    }

    public (bool InSync, string State, string? Detail) GetDeploySyncStatus()
    {
        if (VirtualModMode)
            return (true, "virtual", null);

        try
        {
            var expected = GetExpectedEnabledArchiveList();
            string archiveKey = DetectArchiveKey();
            string customIni = AppPaths.CustomIniPath;

            if (string.IsNullOrWhiteSpace(customIni) || !File.Exists(customIni))
                return (false, "stale", "Custom.ini not found");

            string? currentVal = _configManager.ReadIniValue(customIni, "Archive", archiveKey) ?? "";
            var current = currentVal
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(NormalizeArchiveForIni)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();

            if (current.Count != expected.Count)
                return (false, "stale", $"{current.Count} in INI vs {expected.Count} enabled");

            for (int i = 0; i < expected.Count; i++)
            {
                if (!string.Equals(current[i], expected[i], StringComparison.OrdinalIgnoreCase))
                    return (false, "stale", "Load order in INI differs from manager");
            }

            if (!AreEnabledCreationBundlesStagedInData())
                return (false, "stale", "Creation archive is missing or outdated in Data");

            return (true, "fresh", null);
        }
        catch (Exception ex)
        {
            return (false, "unknown", ex.Message);
        }
    }
}
