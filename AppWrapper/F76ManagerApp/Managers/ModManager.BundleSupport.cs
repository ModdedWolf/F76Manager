using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace F76ManagerApp.Managers;

public partial class ModManager
{
    public string ActiveDataPath => GetActiveDataPath();

    public string ResolveArchiveOnDisk(string keyOrPath)
    {
        if (string.IsNullOrWhiteSpace(keyOrPath))
            throw new FileNotFoundException("BA2 path is empty.");

        string raw = keyOrPath.Trim();
        if (Path.IsPathRooted(raw))
        {
            if (File.Exists(raw)) return Path.GetFullPath(raw);
            string? dataRelative = TryGetDataRelativeKey(raw);
            if (dataRelative == null)
                throw new FileNotFoundException($"BA2 file not found: {keyOrPath}", keyOrPath);
            raw = dataRelative;
        }

        string key = NormalizeMetadataKey(raw);
        string full = GetFullPath(key);
        if (!string.IsNullOrEmpty(full) && File.Exists(full)) return full;

        string? found = FindBundleFileOnDisk(Path.GetFileName(key));
        if (found != null) return found;

        throw new FileNotFoundException($"BA2 file not found: {keyOrPath}", keyOrPath);
    }

    public string ToActiveDataModKey(string keyOrPath)
    {
        if (string.IsNullOrWhiteSpace(keyOrPath)) return keyOrPath;
        if (!Path.IsPathRooted(keyOrPath)) return NormalizeMetadataKey(keyOrPath);

        string full = Path.GetFullPath(keyOrPath);
        if (IsUnderFolder(full, AppPaths.DisabledModsPath))
            return $"Disabled/{NormalizeMetadataKey(Path.GetRelativePath(AppPaths.DisabledModsPath, full))}";
        return TryGetDataRelativeKey(full) ?? keyOrPath;
    }

    private string? TryGetDataRelativeKey(string fullPath)
    {
        foreach (string root in new[] { GetActiveDataPath(), AppPaths.DataPath })
        {
            if (IsUnderFolder(fullPath, root))
                return NormalizeMetadataKey(Path.GetRelativePath(root, Path.GetFullPath(fullPath)));
        }
        return null;
    }

    private static bool IsUnderFolder(string fullPath, string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(fullPath)) return false;
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return Path.GetFullPath(fullPath).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly Regex Ba2PartnerSuffix = new(
        @"^(?<stem>.+?)(?:\s*[-_]\s*|\s+)(?<suffix>textures\d*|tex|t|main|meshes|mesh|m|general|geometry)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly ConcurrentDictionary<string, (string Stem, bool IsTexture)> Ba2PartnerStemCache =
        new(StringComparer.OrdinalIgnoreCase);

    internal static (string Stem, bool IsTexture) GetBa2PartnerStem(string fileName)
    {
        return Ba2PartnerStemCache.GetOrAdd(fileName ?? "", static name =>
        {
            string stemSource = Path.GetFileNameWithoutExtension(name).Trim();
            var match = Ba2PartnerSuffix.Match(stemSource);
            if (!match.Success) return (stemSource.ToLowerInvariant(), false);
            string suffix = match.Groups["suffix"].Value.ToLowerInvariant();
            bool isTexture = suffix.StartsWith("tex", StringComparison.Ordinal) || suffix == "t";
            return (match.Groups["stem"].Value.Trim().ToLowerInvariant(), isTexture);
        });
    }

    private static bool IsPlainBa2ModKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || !key.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase)) return false;
        string rest = key.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
            ? key.Substring("Disabled/".Length)
            : key;
        return !rest.Contains('/');
    }

    private static string StripDisabledKey(string key) =>
        key.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase) ? key.Substring("Disabled/".Length) : key;

    private List<string> FindBa2Partners(
        string modKey,
        IReadOnlyCollection<string> poolKeys,
        Dictionary<string, ModMetadata> metadata)
    {
        var partners = new List<string>();
        string self = NormalizeMetadataKey(modKey);
        if (!IsPlainBa2ModKey(self)) return partners;
        string selfFile = StripDisabledKey(self);

        if (metadata.TryGetValue(self, out var selfMeta) && selfMeta?.Files != null && selfMeta.Files.Count > 1)
        {
            foreach (var f in selfMeta.Files)
            {
                string norm = NormalizeMetadataKey(f ?? "");
                if (!IsPlainBa2ModKey(norm)) continue;
                if (string.Equals(StripDisabledKey(norm), selfFile, StringComparison.OrdinalIgnoreCase)) continue;
                string? poolMatch = poolKeys.FirstOrDefault(p =>
                    string.Equals(StripDisabledKey(p), StripDisabledKey(norm), StringComparison.OrdinalIgnoreCase));
                if (poolMatch != null) partners.Add(poolMatch);
            }
            if (partners.Count > 0) return partners.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        var (stem, selfIsTexture) = GetBa2PartnerStem(selfFile);
        var group = poolKeys
            .Where(p => IsPlainBa2ModKey(p) &&
                        !string.Equals(StripDisabledKey(p), selfFile, StringComparison.OrdinalIgnoreCase))
            .Select(p => (Key: p, Info: GetBa2PartnerStem(StripDisabledKey(p))))
            .Where(p => p.Info.Stem == stem)
            .ToList();

        var textures = group.Where(g => g.Info.IsTexture).Select(g => g.Key).ToList();
        var mains = group.Where(g => !g.Info.IsTexture).Select(g => g.Key).ToList();
        if (selfIsTexture)
        {
            if (mains.Count == 1)
            {
                partners.Add(mains[0]);
                partners.AddRange(textures);
            }
        }
        else
        {
            partners.AddRange(textures);
        }

        if (partners.Count == 0 && selfMeta?.NexusFileId is long fileId)
        {
            foreach (var p in poolKeys)
            {
                if (!IsPlainBa2ModKey(p)) continue;
                if (string.Equals(StripDisabledKey(p), selfFile, StringComparison.OrdinalIgnoreCase)) continue;
                if (metadata.TryGetValue(p, out var pm) && pm != null && !pm.IsBundle && !pm.IsLoose &&
                    pm.NexusFileId == fileId && pm.NexusModId == selfMeta.NexusModId)
                {
                    partners.Add(p);
                }
            }
        }

        return partners.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private List<string> BuildPartnerPoolFromListKeys(IEnumerable<string> listKeys, Dictionary<string, ModMetadata> metadata)
    {
        return listKeys
            .Select(NormalizeMetadataKey)
            .Where(k => IsPlainBa2ModKey(k) && !IsVanillaFile(Path.GetFileName(k)))
            .Where(k => !(metadata.TryGetValue(k, out var m) && m != null && (m.IsBundle || m.IsLoose)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private List<string> GetBundlePartnersForList(
        string normalizedFile,
        bool isBundle,
        bool isLoose,
        IReadOnlyCollection<string> pool,
        Dictionary<string, ModMetadata> metadata)
    {
        if (isBundle || isLoose || !IsPlainBa2ModKey(normalizedFile)) return new List<string>();
        return FindBa2Partners(normalizedFile, pool, metadata);
    }

    private List<string> CollectPlainBa2PoolKeys(Dictionary<string, ModMetadata> metadata)
    {
        var pool = new List<string>();
        string dataPath = GetActiveDataPath();
        if (!string.IsNullOrWhiteSpace(dataPath) && Directory.Exists(dataPath))
        {
            foreach (var f in Directory.GetFiles(dataPath, "*.ba2"))
            {
                string name = Path.GetFileName(f);
                if (IsVanillaFile(name)) continue;
                pool.Add(name);
            }
        }
        if (!string.IsNullOrWhiteSpace(AppPaths.DisabledModsPath) && Directory.Exists(AppPaths.DisabledModsPath))
        {
            foreach (var f in Directory.GetFiles(AppPaths.DisabledModsPath, "*.ba2"))
                pool.Add($"Disabled/{Path.GetFileName(f)}");
        }

        return pool
            .Where(k => !(metadata.TryGetValue(k, out var m) && m != null && (m.IsBundle || m.IsLoose)))
            .ToList();
    }

    private static bool FailKeyed(out string error, out string errorKey, out object[]? errorArgs, string message, string key, params object[] args)
    {
        error = message;
        errorKey = key;
        errorArgs = args.Length > 0 ? args : null;
        return false;
    }

    public bool MoveModToBundles(string originalName, out string error, out string newModKey, out List<string> movedKeys, out string errorKey, out object[]? errorArgs)
    {
        error = "";
        errorKey = "";
        errorArgs = null;
        newModKey = "";
        movedKeys = new List<string>();
        try
        {
            string key = NormalizeMetadataKey(originalName ?? "");
            if (!IsPlainBa2ModKey(key))
                return FailKeyed(out error, out errorKey, out errorArgs, "Only BA2 mods can be moved to BA2 Studio.", "move_bundles_only_ba2");

            string dataPath = GetActiveDataPath();
            if (string.IsNullOrWhiteSpace(dataPath) || !Directory.Exists(dataPath))
                return FailKeyed(out error, out errorKey, out errorArgs, "Game Data folder is not configured or does not exist.", "move_bundles_data_missing");

            var metadata = LoadMetadata();
            string selfMetaKey = ResolveMetadataKey(metadata, key);
            if (!string.IsNullOrEmpty(selfMetaKey) && metadata.TryGetValue(selfMetaKey, out var selfMeta) &&
                selfMeta != null && (selfMeta.IsBundle || selfMeta.IsLoose))
                return FailKeyed(out error, out errorKey, out errorArgs, "This mod is already a bundle or loose pack.", "move_bundles_already");

            var pool = CollectPlainBa2PoolKeys(metadata);
            var group = new List<string> { key };
            group.AddRange(FindBa2Partners(key, pool, metadata));
            group = group.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var moves = new List<(string OldKey, string Src, string Dst, string FileName)>();
            foreach (string k in group)
            {
                string src = GetFullPath(k);
                if (string.IsNullOrEmpty(src) || !File.Exists(src))
                {
                    if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                        return FailKeyed(out error, out errorKey, out errorArgs, $"Mod file not found: {k}", "move_bundles_file_missing", k);
                    continue;
                }
                string fileName = Path.GetFileName(src);
                string dst = Path.Combine(dataPath, fileName);
                if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(dst))
                    return FailKeyed(out error, out errorKey, out errorArgs, $"A file named '{fileName}' already exists in your Data folder.", "move_bundles_name_exists", fileName);
                moves.Add((k, src, dst, fileName));
            }

            bool wasEnabled = !key.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase);

            foreach (var move in moves)
            {
                if (!string.Equals(Path.GetFullPath(move.Src), Path.GetFullPath(move.Dst), StringComparison.OrdinalIgnoreCase))
                {
                    File.Move(move.Src, move.Dst);
                    _logger($"[BUNDLE] Moved to bundles: '{move.OldKey}' -> Data folder");
                }
            }

            string primaryFile = moves
                .Select(m => m.FileName)
                .FirstOrDefault(n => !GetBa2PartnerStem(n).IsTexture)
                ?? moves[0].FileName;

            ModMetadata merged = new ModMetadata { Name = Path.GetFileNameWithoutExtension(primaryFile) };
            var keysToRemove = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var orderedMoves = moves
                .OrderBy(m => string.Equals(m.FileName, primaryFile, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ToList();
            bool first = true;
            foreach (var move in orderedMoves)
            {
                foreach (string candidate in new[] { move.OldKey, move.FileName, $"Disabled/{move.FileName}" })
                {
                    string resolved = metadata.ContainsKey(candidate) ? candidate : "";
                    if (string.IsNullOrEmpty(resolved)) continue;
                    keysToRemove.Add(resolved);
                    var entry = metadata[resolved];
                    if (entry == null) continue;
                    if (first)
                    {
                        merged = entry;
                        first = false;
                    }
                    else
                    {
                        merged = MergeMetadataEntries(merged, entry);
                    }
                }
                movedKeys.Add(move.OldKey);
            }

            foreach (string k in keysToRemove)
                metadata.Remove(k);

            merged.IsBundle = true;
            merged.IsLoose = false;
            merged.IsEnabled = wasEnabled;
            merged.Files = orderedMoves.Select(m => m.FileName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            metadata[primaryFile] = merged;
            SaveMetadata(metadata);

            newModKey = primaryFile;
            SyncArchiveListToCustomIni();
            return true;
        }
        catch (Exception ex)
        {
            error = $"Could not move mod to BA2 Studio: {ex.Message}";
            errorKey = "mod_move_to_bundles_failed";
            errorArgs = new object[] { ex.Message };
            return false;
        }
    }

    private bool IsBundleFilesTarget(Dictionary<string, ModMetadata> metadata, string norm)
    {
        string bare = StripDisabledKey(norm);
        if (bare.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase)) return true;
        string key = ResolveMetadataKey(metadata, norm);
        if (!string.IsNullOrEmpty(key) && IsLoosePackKey(metadata, key)) return false;
        return IsBundleModKey(metadata, string.IsNullOrEmpty(key) ? norm : key);
    }

    private List<(string Rel, string AbsolutePath)> ResolveBundleArchives(BundleEditTarget bundle)
    {
        var archives = new List<(string Rel, string AbsolutePath)>();
        foreach (string file in bundle.OldFiles)
        {
            try
            {
                archives.Add((file, ResolveArchiveOnDisk(file)));
            }
            catch (FileNotFoundException)
            {
                _logger($"[BUNDLE] Bundle archive missing on disk: {file}");
            }
        }
        return archives;
    }

    private AddFilesResult AddFilesToBundle(string norm, IReadOnlyList<string> sources, Action<ImportProgress>? progressReporter)
    {
        var result = new AddFilesResult { OldKey = norm, NewKey = norm };
        AddFilesResult Fail(string message, string? key = null, object[]? args = null)
        {
            result.Ok = false;
            result.Error = message;
            _logger($"[ADDFILES] {message}");
            ReportStatus("error", message, key, args);
            return result;
        }

        var bundle = PrepareBundleEdit(norm, out string prepError);
        if (bundle == null)
            return string.Equals(prepError, "This mod is not a bundle.", StringComparison.Ordinal)
                ? Fail(prepError, "bundle_not_a_bundle")
                : Fail(prepError);
        result.OldKey = bundle.Key;
        result.NewKey = bundle.Key;

        var archives = ResolveBundleArchives(bundle);
        if (archives.Count == 0) return Fail($"Bundle archives not found: {bundle.Key}", "bundle_archives_missing", new object[] { bundle.Key });

        var progress = new ImportProgressContext(sources.Count + 2, progressReporter);
        progressReporter?.Invoke(new ImportProgress { Completed = 0, Total = sources.Count + 2, Percent = 0, Stage = "starting", CurrentItem = "" });

        string tempRoot = Path.Combine(Path.GetTempPath(), "F76Manager_AddFiles_" + Guid.NewGuid().ToString("N"));
        string incomingRoot = Path.Combine(tempRoot, "incoming");
        string workRoot = Path.Combine(tempRoot, "work");
        string gnrlDir = Path.Combine(tempRoot, "gnrl");
        string dx10Dir = Path.Combine(tempRoot, "dx10");
        string outDir = Path.Combine(tempRoot, "out");
        foreach (var dir in new[] { incomingRoot, workRoot, outDir })
            Directory.CreateDirectory(dir);

        try
        {
            var incoming = CollectIncomingFiles(sources, incomingRoot, progress, new List<string>(), out string collectError);
            if (incoming == null) return Fail(collectError);
            if (incoming.Count == 0) return Fail("No files were found to add.", "bundle_add_files_none");

            foreach (var (_, abs) in archives)
            {
                _logger($"[ADDFILES] Extracting bundle archive {abs}");
                BA2Utility.Extract(abs, workRoot, _logger);
            }

            foreach (var (rel, abs) in incoming)
            {
                string dest = Path.Combine(workRoot, rel.Replace("/", "\\"));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(abs, dest, overwrite: true);
                _logger($"[ADDFILES] Add/replace in bundle: {rel}");
            }
            progress.CompleteOne("processing", bundle.BaseName);

            foreach (var file in Directory.GetFiles(workRoot, "*", SearchOption.AllDirectories))
            {
                bool isDds = file.EndsWith(".dds", StringComparison.OrdinalIgnoreCase);
                string dest = Path.Combine(isDds ? dx10Dir : gnrlDir, Path.GetRelativePath(workRoot, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Move(file, dest);
            }

            var packed = new List<(string Packed, string Target, string Name)>();
            if (Directory.Exists(gnrlDir))
            {
                string name = bundle.BaseName + ".ba2";
                string packedPath = Path.Combine(outDir, name);
                BA2Utility.Pack(gnrlDir, packedPath, _logger, "GNRL");
                packed.Add((packedPath, Path.Combine(bundle.OutputDir, name), name));
            }
            if (Directory.Exists(dx10Dir))
            {
                string name = bundle.BaseName + " - Textures.ba2";
                string packedPath = Path.Combine(outDir, name);
                BA2Utility.Pack(dx10Dir, packedPath, _logger, "DX10");
                packed.Add((packedPath, Path.Combine(bundle.OutputDir, name), name));
            }
            if (packed.Count == 0) return Fail("Repacking the bundle produced no archives.", "bundle_repack_empty");

            foreach (var (packedPath, targetPath, _) in packed)
                File.Move(packedPath, targetPath, overwrite: true);

            result.NewKey = FinishBundleEdit(bundle, packed.Select(p => p.Name).ToList());
            result.Ok = true;
            result.FileCount = incoming.Count;
            _logger($"[ADDFILES] Added {incoming.Count} file(s) to bundle {result.NewKey}.");
            ReportStatus("success", $"Added {incoming.Count} file(s) to {bundle.BaseName}", "bundle_add_files_success", new object[] { incoming.Count, bundle.BaseName });
            return result;
        }
        catch (Exception ex)
        {
            return Fail($"Adding files to the bundle failed: {ex.Message}", "bundle_add_files_failed", new object[] { ex.Message });
        }
        finally
        {
            progress.CompleteAll("");
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); }
            catch (Exception cleanupEx) { _logger($"[ADDFILES] Temp cleanup failed: {cleanupEx.Message}"); }
        }
    }

    public BundleEditTarget? PrepareBundleEdit(string bundleKey, out string error)
    {
        error = "";
        try
        {
            string key = NormalizeMetadataKey(bundleKey ?? "");
            var metadata = LoadMetadata();
            string metaKey = ResolveMetadataKey(metadata, key);
            bool inBundlesFolder = key.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase);
            ModMetadata? meta = !string.IsNullOrEmpty(metaKey) && metadata.TryGetValue(metaKey, out var m) ? m : null;
            if (!(meta?.IsBundle ?? false) && !inBundlesFolder)
            {
                error = "This mod is not a bundle.";
                return null;
            }

            string primaryPath = ResolveArchiveOnDisk(string.IsNullOrEmpty(metaKey) ? key : metaKey);
            string sourceDir = Path.GetDirectoryName(primaryPath) ?? "";
            try { Directory.CreateDirectory(AppPaths.LiveBundlesPath); }
            catch (Exception dirEx) { _logger($"[BUNDLE] Could not create the shared Bundles folder: {dirEx.Message}"); }
            string baseName = Path.GetFileNameWithoutExtension(primaryPath);
            const string textureSuffix = " - Textures";
            if (baseName.EndsWith(textureSuffix, StringComparison.OrdinalIgnoreCase))
                baseName = baseName.Substring(0, baseName.Length - textureSuffix.Length);

            var oldFiles = (meta?.Files ?? new List<string>())
                .Select(f => NormalizeMetadataKey(f ?? ""))
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .ToList();
            if (oldFiles.Count == 0) oldFiles.Add(string.IsNullOrEmpty(metaKey) ? key : metaKey);

            return new BundleEditTarget
            {
                Key = string.IsNullOrEmpty(metaKey) ? key : metaKey,
                OutputDir = AppPaths.LiveBundlesPath,
                SourceDir = sourceDir,
                BaseName = baseName,
                OldFiles = oldFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            };
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    public BundleEditTarget? PrepareModArchiveEdit(string modKey, out string error)
    {
        error = "";
        try
        {
            string key = NormalizeMetadataKey(modKey ?? "");
            if (!IsPlainBa2ModKey(key))
            {
                error = "Only BA2 mods can be edited in BA2 Studio.";
                return null;
            }

            var metadata = LoadMetadata();
            string metaKey = ResolveMetadataKey(metadata, key);
            ModMetadata? meta = !string.IsNullOrEmpty(metaKey) && metadata.TryGetValue(metaKey, out var m) ? m : null;
            if (meta?.IsBundle == true || key.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
            {
                error = "Use Edit Mod on the Creations tab for creations.";
                return null;
            }
            if (meta?.IsLoose == true)
            {
                error = "Loose mods cannot be edited as BA2 archives.";
                return null;
            }

            string resolvedKey = string.IsNullOrEmpty(metaKey) ? key : metaKey;
            string primaryPath = ResolveArchiveOnDisk(resolvedKey);
            string sourceDir = Path.GetDirectoryName(primaryPath) ?? "";
            if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
            {
                error = "Mod archive folder was not found.";
                return null;
            }

            string baseName = Path.GetFileNameWithoutExtension(primaryPath);
            const string textureSuffix = " - Textures";
            if (baseName.EndsWith(textureSuffix, StringComparison.OrdinalIgnoreCase))
                baseName = baseName.Substring(0, baseName.Length - textureSuffix.Length);

            var oldFiles = (meta?.Files ?? new List<string>())
                .Select(f => NormalizeMetadataKey(f ?? ""))
                .Where(f => !string.IsNullOrWhiteSpace(f) && f.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (oldFiles.Count == 0) oldFiles.Add(resolvedKey);

            return new BundleEditTarget
            {
                Key = resolvedKey,
                OutputDir = sourceDir,
                SourceDir = sourceDir,
                BaseName = baseName,
                OldFiles = oldFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                KeepAsMod = true
            };
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    public string FinishBundleEdit(BundleEditTarget target, List<string> generatedFiles)
    {
        var metadata = LoadMetadata();
        string oldKey = ResolveMetadataKey(metadata, target.Key);
        ModMetadata meta = !string.IsNullOrEmpty(oldKey) && metadata.TryGetValue(oldKey, out var existing) && existing != null
            ? existing
            : new ModMetadata { Name = target.BaseName, Author = "F76 Manager", IsEnabled = false };

        var generatedNames = new HashSet<string>(generatedFiles, StringComparer.OrdinalIgnoreCase);
        foreach (string old in target.OldFiles)
        {
            string fileName = Path.GetFileName(old);
            if (generatedNames.Contains(fileName)) continue;
            string stale = Path.Combine(target.OutputDir, fileName);
            try
            {
                if (File.Exists(stale))
                {
                    File.Delete(stale);
                    _logger($"[BUNDLE] Removed archive no longer produced by bundle: {fileName}");
                }
            }
            catch (Exception ex)
            {
                _logger($"[BUNDLE] Could not remove old bundle archive '{fileName}': {ex.Message}");
            }
        }

        if (!string.IsNullOrWhiteSpace(target.SourceDir))
        {
            string sourceFull = "";
            string outputFull = "";
            try
            {
                sourceFull = Path.GetFullPath(target.SourceDir);
                outputFull = Path.GetFullPath(target.OutputDir);
            }
            catch { }

            if (!string.IsNullOrEmpty(sourceFull) &&
                !string.Equals(sourceFull, outputFull, StringComparison.OrdinalIgnoreCase))
            {
                foreach (string old in target.OldFiles)
                {
                    string fileName = Path.GetFileName(old);
                    if (string.IsNullOrWhiteSpace(fileName)) continue;
                    string previous = Path.Combine(target.SourceDir, fileName);
                    try
                    {
                        if (!File.Exists(previous)) continue;
                        File.Delete(previous);
                        _logger($"[BUNDLE] Moved creation archive out of the platform folder: {fileName}");
                    }
                    catch (Exception ex)
                    {
                        _logger($"[BUNDLE] Could not remove the old creation archive '{fileName}': {ex.Message}");
                    }
                }
            }
        }

        string prefix = target.Key.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase) ? "Bundles/" : "";
        string keepFile = generatedFiles.FirstOrDefault(f =>
            string.Equals(f, Path.GetFileName(target.Key), StringComparison.OrdinalIgnoreCase)) ?? generatedFiles[0];
        string newKey = prefix + keepFile;

        if (!string.IsNullOrEmpty(oldKey) && !string.Equals(oldKey, newKey, StringComparison.OrdinalIgnoreCase))
            metadata.Remove(oldKey);

        meta.IsBundle = true;
        meta.IsLoose = false;
        meta.Files = generatedFiles.Select(f => prefix + f).ToList();
        metadata[newKey] = meta;
        SaveMetadata(metadata);
        SyncArchiveListToCustomIni();
        return newKey;
    }

    public string FinishModArchiveEdit(BundleEditTarget target, List<string> generatedFiles)
    {
        var metadata = LoadMetadata();
        string oldKey = ResolveMetadataKey(metadata, target.Key);
        ModMetadata meta = !string.IsNullOrEmpty(oldKey) && metadata.TryGetValue(oldKey, out var existing) && existing != null
            ? existing
            : new ModMetadata
            {
                Name = target.BaseName,
                Author = "F76 Manager",
                IsEnabled = !target.Key.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
            };

        var generatedNames = new HashSet<string>(generatedFiles, StringComparer.OrdinalIgnoreCase);
        foreach (string old in target.OldFiles)
        {
            string fileName = Path.GetFileName(old.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(fileName) || generatedNames.Contains(fileName)) continue;
            string stale = Path.Combine(target.OutputDir, fileName);
            try
            {
                if (File.Exists(stale))
                {
                    File.Delete(stale);
                    _logger($"[BUNDLE] Removed archive no longer produced by mod edit: {fileName}");
                }
            }
            catch (Exception ex)
            {
                _logger($"[BUNDLE] Could not remove old mod archive '{fileName}': {ex.Message}");
            }
        }

        string prefix = target.Key.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase) ? "Disabled/" : "";
        string keepFile = generatedFiles.FirstOrDefault(f =>
            string.Equals(f, Path.GetFileName(target.Key.Replace('\\', '/')), StringComparison.OrdinalIgnoreCase))
            ?? generatedFiles[0];
        string newKey = prefix + keepFile;

        if (!string.IsNullOrEmpty(oldKey) && !string.Equals(oldKey, newKey, StringComparison.OrdinalIgnoreCase))
            metadata.Remove(oldKey);

        meta.IsBundle = false;
        meta.IsLoose = false;
        meta.Files = generatedFiles.Select(f => prefix + f).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        metadata[newKey] = meta;
        SaveMetadata(metadata);
        SyncArchiveListToCustomIni();
        _logger($"[BUNDLE] Saved mod archive edit in place: {newKey}");
        return newKey;
    }

    public BundleEditTarget? PrepareLooseModEdit(string looseKey, out string error)
    {
        error = "";
        try
        {
            string key = NormalizeMetadataKey(looseKey ?? "");
            var metadata = LoadMetadata();
            string metaKey = ResolveMetadataKey(metadata, key);
            if (string.IsNullOrEmpty(metaKey) || !metadata.TryGetValue(metaKey, out var meta) || meta == null)
            {
                error = $"Loose mod not found: {looseKey}";
                return null;
            }
            if (!meta.IsLoose && !metaKey.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase))
            {
                error = "Not a loose mod.";
                return null;
            }

            var items = CollectLoosePackFilesForBundle(metaKey, out string displayName, out var archives, out string collectError);
            if (items == null)
            {
                error = string.IsNullOrWhiteSpace(collectError) ? "Could not read the loose pack." : collectError;
                return null;
            }

            string baseName = SanitizeLoosePackName(!string.IsNullOrWhiteSpace(displayName) ? displayName : meta.Name);
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = SanitizeLoosePackName(metaKey);
            baseName = ArchiveNaming.ToSafeBaseName(baseName);

            var oldFiles = new List<string>();
            string outputDir;
            if (archives.Count > 0)
            {
                string primary = archives[0];
                outputDir = Path.GetDirectoryName(primary) ?? "";
                foreach (string archive in archives)
                {
                    string name = Path.GetFileName(archive);
                    if (!string.IsNullOrWhiteSpace(name)) oldFiles.Add(name);
                }
            }
            else
            {
                string safeKey = GetLoosePackSafeKey(metaKey);
                outputDir = meta.IsEnabled
                    ? GetActiveDataPath()
                    : Path.Combine(AppPaths.DisabledModsPath, "Loose", safeKey);
                foreach (var raw in meta.Files ?? new List<string>())
                {
                    string rel = NormalizeMetadataKey(raw ?? "");
                    if (rel.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase))
                        oldFiles.Add(Path.GetFileName(rel));
                }
            }

            if (string.IsNullOrWhiteSpace(outputDir))
            {
                error = "Loose pack output folder was not found.";
                return null;
            }
            Directory.CreateDirectory(outputDir);

            return new BundleEditTarget
            {
                Key = metaKey,
                OutputDir = outputDir,
                SourceDir = outputDir,
                BaseName = baseName,
                OldFiles = oldFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                KeepAsLoose = true,
                LooseAssetsToRemove = items.Select(i => i.AbsolutePath).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            };
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    public string FinishLooseModEdit(BundleEditTarget target, List<string> generatedFiles)
    {
        var metadata = LoadMetadata();
        string keepKey = ResolveMetadataKey(metadata, target.Key);
        if (string.IsNullOrEmpty(keepKey)) keepKey = NormalizeMetadataKey(target.Key);

        ModMetadata meta = !string.IsNullOrEmpty(keepKey) && metadata.TryGetValue(keepKey, out var existing) && existing != null
            ? existing
            : new ModMetadata
            {
                Name = target.BaseName,
                Author = "F76 Manager",
                IsEnabled = true,
                IsLoose = true
            };

        var generatedNames = new HashSet<string>(generatedFiles, StringComparer.OrdinalIgnoreCase);
        foreach (string old in target.OldFiles)
        {
            string fileName = Path.GetFileName((old ?? "").Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(fileName) || generatedNames.Contains(fileName)) continue;
            string stale = Path.Combine(target.OutputDir, fileName);
            try
            {
                if (File.Exists(stale))
                {
                    File.Delete(stale);
                    _logger($"[BUNDLE] Removed archive no longer produced by loose edit: {fileName}");
                }
            }
            catch (Exception ex)
            {
                _logger($"[BUNDLE] Could not remove old loose archive '{fileName}': {ex.Message}");
            }
        }

        foreach (string asset in target.LooseAssetsToRemove ?? new List<string>())
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(asset) && File.Exists(asset))
                {
                    File.Delete(asset);
                    _logger($"[BUNDLE] Removed packed loose asset after edit: {asset}");
                }
            }
            catch (Exception ex)
            {
                _logger($"[BUNDLE] Could not remove packed loose asset '{asset}': {ex.Message}");
            }
        }

        var keepRels = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in meta.Files ?? new List<string>())
        {
            string rel = NormalizeMetadataKey(raw ?? "");
            if (string.IsNullOrWhiteSpace(rel)) continue;
            if (rel.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase)) continue;
            if (!ShouldKeepLooseOutsideBa2(rel)) continue;
            if (seen.Add(rel)) keepRels.Add(rel);
        }

        foreach (string ba2 in generatedFiles)
        {
            string name = Path.GetFileName(ba2);
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (seen.Add(name)) keepRels.Add(name);
        }

        meta.IsBundle = false;
        meta.IsLoose = true;
        meta.Files = keepRels;
        metadata[keepKey] = meta;
        SaveMetadata(metadata);
        SyncArchiveListToCustomIni();
        _logger($"[BUNDLE] Saved loose mod edit in place: {keepKey}");
        return keepKey;
    }

    public enum CreationTransferResult
    {
        Copied,
        AlreadyPresent,
        NotFound
    }

    public Dictionary<string, ModMetadata> LoadOtherSteamBranchMetadata()
    {
        if (AppPaths.IsXbox)
            return new Dictionary<string, ModMetadata>(StringComparer.OrdinalIgnoreCase);
        return LoadMetadataFrom(AppPaths.GetModsMetadataFile(!AppPaths.IsPts));
    }

    internal static bool MetadataReferencesCreationFile(IReadOnlyDictionary<string, ModMetadata>? metadata, string keyOrFileName)
    {
        if (metadata == null || metadata.Count == 0) return false;
        string fileName = Path.GetFileName(NormalizeMetadataKey(keyOrFileName ?? ""));
        if (string.IsNullOrWhiteSpace(fileName)) return false;

        foreach (var kvp in metadata)
        {
            if (string.Equals(Path.GetFileName(NormalizeMetadataKey(kvp.Key)), fileName, StringComparison.OrdinalIgnoreCase))
                return true;
            if (kvp.Value?.Files == null) continue;
            foreach (var file in kvp.Value.Files)
            {
                if (string.Equals(Path.GetFileName(NormalizeMetadataKey(file ?? "")), fileName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    internal static bool ShouldListCreation(
        IReadOnlyDictionary<string, ModMetadata>? currentBranch,
        IReadOnlyDictionary<string, ModMetadata>? otherBranch,
        string bundleKey)
    {
        return MetadataReferencesCreationFile(currentBranch, bundleKey) ||
               !MetadataReferencesCreationFile(otherBranch, bundleKey);
    }

    internal static CreationTransferResult CopyCreationEntry(
        IReadOnlyDictionary<string, ModMetadata> source,
        Dictionary<string, ModMetadata> target,
        string sourceKey,
        string targetKey)
    {
        if (string.IsNullOrWhiteSpace(sourceKey) ||
            string.IsNullOrWhiteSpace(targetKey) ||
            !source.TryGetValue(sourceKey, out var entry) ||
            entry == null)
            return CreationTransferResult.NotFound;

        if (MetadataReferencesCreationFile(target, targetKey))
            return CreationTransferResult.AlreadyPresent;

        target[targetKey] = new ModMetadata
        {
            Name = entry.Name,
            Author = entry.Author,
            Details = entry.Details,
            Version = entry.Version,
            Category = entry.Category,
            URL = entry.URL,
            Files = entry.Files != null && entry.Files.Count > 0
                ? new List<string>(entry.Files)
                : new List<string> { targetKey },
            IsBundle = true,
            IsEnabled = false
        };
        return CreationTransferResult.Copied;
    }

    public CreationTransferResult CopyCreationToOtherBranch(string key, bool targetPts)
    {
        string normalized = NormalizeMetadataKey(key ?? "");
        if (!normalized.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
            return CreationTransferResult.NotFound;

        var source = ReadMetadataFile(AppPaths.GetModsMetadataFile(!targetPts));
        string sourceKey = ResolveMetadataKey(source, normalized);
        string targetPath = AppPaths.GetModsMetadataFile(targetPts);
        var target = ReadMetadataFile(targetPath);

        var result = CopyCreationEntry(source, target, sourceKey, normalized);
        if (result == CreationTransferResult.Copied)
        {
            WriteMetadataFile(targetPath, target);
            _logger($"[BUNDLE] Copied creation '{normalized}' to {(targetPts ? "Steam PTS" : "Steam Live")}.");
        }
        return result;
    }

    internal static List<string> PlanPtsCreationCleanup(
        IReadOnlyDictionary<string, ModMetadata> ptsMetadata,
        IReadOnlyDictionary<string, ModMetadata> liveMetadata,
        Func<string, bool> creationFileExists)
    {
        var liveKeys = new HashSet<string>(
            liveMetadata.Keys.Select(NormalizeMetadataKey),
            StringComparer.OrdinalIgnoreCase);
        var remove = new List<string>();
        foreach (var kvp in ptsMetadata)
        {
            string key = NormalizeMetadataKey(kvp.Key);
            if (!key.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase)) continue;
            string fileName = Path.GetFileName(key);
            bool missing = string.IsNullOrWhiteSpace(fileName) || !creationFileExists(fileName);
            bool disabledLiveCopy = liveKeys.Contains(key) && kvp.Value?.IsEnabled != true;
            if (missing || disabledLiveCopy)
                remove.Add(kvp.Key);
        }
        return remove;
    }

    public List<string> RunPtsCreationSeparationCleanup()
    {
        string ptsPath = AppPaths.PtsModsMetadataFile;
        if (!File.Exists(ptsPath)) return new List<string>();

        var pts = ReadMetadataFile(ptsPath);
        var live = ReadMetadataFile(AppPaths.LiveModsMetadataFile);
        var remove = PlanPtsCreationCleanup(pts, live, CreationFileExistsInAnyBundleFolder);
        if (remove.Count == 0) return remove;

        foreach (var key in remove)
            pts.Remove(key);
        WriteMetadataFile(ptsPath, pts);
        return remove;
    }

    /// <summary>The creation files the last mod list scan found, or null before the first scan.</summary>
    internal string? ListedCreationFiles
    {
        get { lock (_modsListCacheLock) return _listedCreationFiles; }
    }

    /// <summary>The creation files on disk right now, in the same form as <see cref="ListedCreationFiles"/>.</summary>
    internal static string CurrentCreationFiles() => JoinCreationFileNames(ReadCreationFileNames());

    private static HashSet<string> ReadCreationFileNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in AppPaths.CreationBundleDirectories())
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            foreach (var path in Directory.GetFiles(dir, "*.ba2"))
                names.Add(Path.GetFileName(path));
        }
        return names;
    }

    private static string JoinCreationFileNames(IEnumerable<string> names) =>
        string.Join('|', names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase));

    private static bool CreationFileExistsInAnyBundleFolder(string fileName)
    {
        foreach (var dir in AppPaths.CreationBundleDirectories())
        {
            if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, fileName)))
                return true;
        }
        return false;
    }

    internal static bool RekeyCreationEntry(
        Dictionary<string, ModMetadata> metadata,
        string oldKey,
        string newKey,
        IReadOnlyList<(string From, string To)>? companionRenames,
        string? displayName = null)
    {
        if (string.IsNullOrWhiteSpace(oldKey) || string.IsNullOrWhiteSpace(newKey)) return false;
        if (!metadata.TryGetValue(oldKey, out var meta) || meta == null) return false;

        var fileMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Map(string from, string to)
        {
            string fromName = Path.GetFileName(NormalizeMetadataKey(from ?? ""));
            string toName = Path.GetFileName(NormalizeMetadataKey(to ?? ""));
            if (!string.IsNullOrWhiteSpace(fromName) && !string.IsNullOrWhiteSpace(toName))
                fileMap[fromName] = toName;
        }
        Map(oldKey, newKey);
        foreach (var (from, to) in companionRenames ?? Array.Empty<(string, string)>())
            Map(from, to);

        metadata.Remove(oldKey);
        if (string.Equals(meta.Name, Path.GetFileNameWithoutExtension(NormalizeMetadataKey(oldKey)), StringComparison.OrdinalIgnoreCase))
            meta.Name = displayName ?? Path.GetFileNameWithoutExtension(NormalizeMetadataKey(newKey));
        meta.Files = (meta.Files ?? new List<string>())
            .Select(f =>
            {
                string norm = NormalizeMetadataKey(f ?? "");
                string name = Path.GetFileName(norm);
                return fileMap.TryGetValue(name, out var renamed)
                    ? norm.Substring(0, norm.Length - name.Length) + renamed
                    : norm;
            })
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        metadata[newKey] = meta;
        return true;
    }

    private void RekeyCreationOnOtherBranch(string oldKey, string newKey, IReadOnlyList<(string From, string To)> companionRenames, string? displayName = null)
    {
        if (AppPaths.IsXbox) return;
        string otherPath = AppPaths.GetModsMetadataFile(!AppPaths.IsPts);
        if (!File.Exists(otherPath)) return;
        try
        {
            var other = ReadMetadataFile(otherPath);
            if (!RekeyCreationEntry(other, NormalizeMetadataKey(oldKey), NormalizeMetadataKey(newKey), companionRenames, displayName))
                return;
            WriteMetadataFile(otherPath, other);
            _logger($"[MODS] Renamed {oldKey} to {newKey} on the other Steam branch too.");
        }
        catch (Exception ex)
        {
            _logger($"[MODS] Could not rename {oldKey} on the other Steam branch: {ex.Message}");
        }
    }
}
