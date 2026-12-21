using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
using System.IO;
using Microsoft.Web.WebView2.Core;
using System.IO.Compression;
using System.Net.Http;
using System.Globalization;
using F76ManagerApp.Managers;

namespace F76ManagerApp;

public partial class Form1
{
    private static readonly HashSet<string> EditableModConfigExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json",
        ".txt",
        ".ini",
        ".toml"
    };

    private readonly object _importDropLock = new();
    private bool _isImportRunning = false;
    private readonly List<string> _queuedImportFiles = new();
    private string? _modFileDropTarget;

    private static string BuildNexusDownloadArchivePath(long modId, string fileName)
    {
        string downloadsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Nexus", "downloads");
        return Path.GetFullPath(Path.Combine(downloadsDir, $"{modId}_{fileName}"));
    }

    private PendingNexusImport BuildPendingNexusImport(
        long modId,
        long fileId,
        string fileName,
        string fileVersion,
        long? fileUploaded,
        string modName = "",
        string author = "",
        string details = "",
        string category = "",
        string replaceOriginalName = "")
    {
        return new PendingNexusImport
        {
            ModId = modId,
            FileId = fileId,
            FileVersion = fileVersion ?? "",
            FileUploaded = fileUploaded,
            ModName = modName ?? "",
            Author = author ?? "",
            Details = details ?? "",
            Category = category ?? "",
            ExpectedArchivePath = BuildNexusDownloadArchivePath(modId, fileName),
            ReplaceOriginalName = replaceOriginalName ?? ""
        };
    }

    private static string GetPendingReplaceOriginalName(PendingNexusImport? existing, long modId)
    {
        if (existing == null || modId <= 0) return "";
        if (existing.ModId != modId) return "";
        return existing.ReplaceOriginalName ?? "";
    }

    private void RegisterPendingNexusImport(PendingNexusImport pending, bool registerReplacement = false)
    {
        if (pending == null) return;
        lock (_pendingNexusImportLock)
        {
            _pendingNexusImport = pending;
            if (!string.IsNullOrWhiteSpace(pending.ExpectedArchivePath))
            {
                try
                {
                    _pendingNexusImportsByPath[Path.GetFullPath(pending.ExpectedArchivePath)] = pending;
                }
                catch
                {
                    _pendingNexusImportsByPath[pending.ExpectedArchivePath] = pending;
                }
            }

            if (registerReplacement && pending.ModId > 0 && !string.IsNullOrWhiteSpace(pending.ReplaceOriginalName))
            {
                _pendingNexusReplacements[(pending.ModId, pending.FileId)] = pending;
            }
        }
    }

    private PendingNexusImport? ResolvePendingReplacementForMod(long modId, long fileId)
    {
        if (modId <= 0) return null;
        lock (_pendingNexusImportLock)
        {
            if (fileId > 0 && _pendingNexusReplacements.TryGetValue((modId, fileId), out var exact))
                return exact;

            foreach (var kvp in _pendingNexusReplacements)
            {
                if (kvp.Key.ModId == modId)
                    return kvp.Value;
            }

            if (_pendingNexusImport != null && _pendingNexusImport.ModId == modId)
                return _pendingNexusImport;
        }
        return null;
    }

    private PendingNexusImport? ConsumePendingNexusImport(IReadOnlyList<string> normalizedFiles)
    {
        lock (_pendingNexusImportLock)
        {
            PendingNexusImport? matched = null;
            string? matchedPathKey = null;

            foreach (var f in normalizedFiles)
            {
                string fullPath;
                try { fullPath = Path.GetFullPath(f); }
                catch { fullPath = f; }

                if (_pendingNexusImportsByPath.TryGetValue(fullPath, out var byPath))
                {
                    matched = byPath;
                    matchedPathKey = fullPath;
                    break;
                }
            }

            if (matched != null)
            {
                if (matchedPathKey != null)
                    _pendingNexusImportsByPath.Remove(matchedPathKey);
                if (ReferenceEquals(_pendingNexusImport, matched))
                    _pendingNexusImport = null;
                RemovePendingReplacementEntryLocked(matched);
                return matched;
            }

            if (_pendingNexusImport != null)
            {
                var candidate = _pendingNexusImport;
                bool pathMatches = string.IsNullOrEmpty(candidate.ExpectedArchivePath) ||
                    normalizedFiles.Any(f => string.Equals(Path.GetFullPath(f), candidate.ExpectedArchivePath, StringComparison.OrdinalIgnoreCase));
                bool isUpdateReplace = !string.IsNullOrWhiteSpace(candidate.ReplaceOriginalName);

                if (pathMatches || isUpdateReplace)
                {
                    _pendingNexusImport = null;
                    if (!string.IsNullOrWhiteSpace(candidate.ExpectedArchivePath))
                    {
                        try { _pendingNexusImportsByPath.Remove(Path.GetFullPath(candidate.ExpectedArchivePath)); }
                        catch { _pendingNexusImportsByPath.Remove(candidate.ExpectedArchivePath); }
                    }
                    RemovePendingReplacementEntryLocked(candidate);
                    return candidate;
                }
            }
        }
        return null;
    }

    private void RemovePendingReplacementEntryLocked(PendingNexusImport consumed)
    {
        if (consumed.ModId <= 0 || string.IsNullOrWhiteSpace(consumed.ReplaceOriginalName))
            return;

        var keysToRemove = new List<(long ModId, long FileId)>();
        foreach (var kvp in _pendingNexusReplacements)
        {
            if (kvp.Key.ModId == consumed.ModId &&
                string.Equals(kvp.Value.ReplaceOriginalName, consumed.ReplaceOriginalName, StringComparison.OrdinalIgnoreCase))
            {
                keysToRemove.Add(kvp.Key);
            }
        }

        foreach (var key in keysToRemove)
            _pendingNexusReplacements.Remove(key);
    }

    private void CompleteModUpdateReplace(
        string replaceOriginalName,
        IReadOnlyList<string> importedKeys,
        bool fromBulkUpdate,
        bool? preserveDisabledOverride = null)
    {
        if (string.IsNullOrWhiteSpace(replaceOriginalName) || importedKeys == null || importedKeys.Count == 0)
            return;

        var replacedKeys = _modManager.ReplaceModAfterNexusUpdate(
            replaceOriginalName,
            importedKeys,
            preserveDisabledOverride);
        if (replacedKeys.Count > 0)
        {
            PropagateModUpdateToPresets(
                replaceOriginalName,
                replacedKeys,
                fromBulkUpdate,
                preserveDisabledOverride == true);
            if (updateModsInAllPresets)
                ReplaceModInAllProfiles(replaceOriginalName, replacedKeys);
            else
                ReplaceModInActiveProfile(replaceOriginalName, replacedKeys);
            LogActivity($"[NEXUS] Update replaced '{replaceOriginalName}' with {replacedKeys.Count} file(s).");
            SendStatusMessage(
                "success",
                $"Mod update installed. Removed previous version of {Path.GetFileName(replaceOriginalName)}.",
                "mod_update_replaced",
                new object[] { Path.GetFileName(replaceOriginalName) });
        }
        else
        {
            AddImportedKeysToActivePreset(importedKeys);
            PlaceImportedModsWithSetting(importedKeys);
        }

        _modUpdateCache.Clear();
        if (fromBulkUpdate && _bulkUpdateInProgress)
            AdvanceBulkUpdateQueue(replacedKeys.Count > 0);
    }

    private void PlaceImportedModsWithSetting(IEnumerable<string> keys, bool addedToList = false)
    {
        if (!_modManager.PlaceImportedMods(keys, importModPlacement, addedToList)) return;

        // Applying the preset again must not undo the new spot.
        var presets = LoadModPresetsDictionary();
        string active = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;
        if (presets.TryGetValue(active, out var preset) && preset?.LoadOrder?.Count > 0)
            RecordActivePresetLoadOrder(_modManager.GetOrderedModKeys());
    }

    private void PropagateModUpdateToPresets(string oldKey, IReadOnlyList<string> newKeys, bool fromBulk, bool preserveDisabled = false)
    {
        if (string.IsNullOrWhiteSpace(oldKey) || newKeys == null || newKeys.Count == 0)
            return;

        try
        {
            EnsureModPresetsInitialized();
            var presets = LoadModPresetsDictionary();
            string activeName = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;
            string oldNorm = NormalizePresetModKey(oldKey);
            if (string.IsNullOrWhiteSpace(oldNorm)) return;

            var newNormKeys = newKeys
                .Select(NormalizePresetModKey)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (newNormKeys.Count == 0) return;

            bool changed = false;
            foreach (var kvp in presets)
            {
                string name = kvp.Key;
                var preset = kvp.Value;
                if (preset == null) continue;

                bool isActive = string.Equals(name, activeName, StringComparison.OrdinalIgnoreCase);
                bool shouldUpdate;
                if (updateModsInAllPresets)
                    shouldUpdate = true;
                else if (fromBulk)
                    shouldUpdate = isActive;
                else
                    shouldUpdate = isActive || preset.ReceiveUpdates;

                if (!shouldUpdate) continue;

                preset.Mods ??= new List<string>();
                preset.Enabled ??= new List<string>();
                preset.LoadOrder ??= new List<string>();

                bool hadOldInMods = preset.Mods.Any(m =>
                    string.Equals(NormalizePresetModKey(m), oldNorm, StringComparison.OrdinalIgnoreCase));
                bool hadOldInEnabled = preset.Enabled.Any(m =>
                    string.Equals(NormalizePresetModKey(m), oldNorm, StringComparison.OrdinalIgnoreCase));

                if (hadOldInMods)
                {
                    int oldLoadOrderIdx = preset.LoadOrder.FindIndex(m =>
                        string.Equals(NormalizePresetModKey(m), oldNorm, StringComparison.OrdinalIgnoreCase));
                    preset.Mods.RemoveAll(m =>
                        string.Equals(NormalizePresetModKey(m), oldNorm, StringComparison.OrdinalIgnoreCase));
                    preset.Enabled.RemoveAll(m =>
                        string.Equals(NormalizePresetModKey(m), oldNorm, StringComparison.OrdinalIgnoreCase));
                    preset.LoadOrder.RemoveAll(m =>
                        string.Equals(NormalizePresetModKey(m), oldNorm, StringComparison.OrdinalIgnoreCase));

                    var modsSet = new HashSet<string>(
                        preset.Mods.Select(NormalizePresetModKey).Where(s => !string.IsNullOrWhiteSpace(s)),
                        StringComparer.OrdinalIgnoreCase);
                    var enabledSet = new HashSet<string>(
                        preset.Enabled.Select(NormalizePresetModKey).Where(s => !string.IsNullOrWhiteSpace(s)),
                        StringComparer.OrdinalIgnoreCase);
                    var loadOrderSet = new HashSet<string>(
                        preset.LoadOrder.Select(NormalizePresetModKey).Where(s => !string.IsNullOrWhiteSpace(s)),
                        StringComparer.OrdinalIgnoreCase);

                    int insertIdx = oldLoadOrderIdx >= 0 && oldLoadOrderIdx <= preset.LoadOrder.Count
                        ? oldLoadOrderIdx
                        : -1;
                    foreach (var nk in newNormKeys)
                    {
                        if (modsSet.Add(nk))
                            preset.Mods.Add(nk);
                        if (hadOldInEnabled && !(isActive && preserveDisabled) && enabledSet.Add(nk))
                            preset.Enabled.Add(nk);
                        if (insertIdx >= 0 && loadOrderSet.Add(nk))
                            preset.LoadOrder.Insert(insertIdx++, nk);
                    }
                    changed = true;
                }
                else if (isActive)
                {
                    var modsSet = new HashSet<string>(
                        preset.Mods.Select(NormalizePresetModKey).Where(s => !string.IsNullOrWhiteSpace(s)),
                        StringComparer.OrdinalIgnoreCase);
                    var enabledSet = new HashSet<string>(
                        preset.Enabled.Select(NormalizePresetModKey).Where(s => !string.IsNullOrWhiteSpace(s)),
                        StringComparer.OrdinalIgnoreCase);
                    foreach (var nk in newNormKeys)
                    {
                        if (modsSet.Add(nk))
                        {
                            preset.Mods.Add(nk);
                            changed = true;
                        }
                        if (!preserveDisabled && enabledSet.Add(nk))
                        {
                            preset.Enabled.Add(nk);
                            changed = true;
                        }
                    }
                }
            }

            if (changed)
            {
                PersistModPresets(presets);
                LogActivity($"[PRESETS] Propagated update of '{oldNorm}' to selected presets.");
            }
        }
        catch (Exception ex)
        {
            LogError($"[PRESETS] Failed to propagate mod update: {ex.Message}");
        }
    }

    private void PromptModUpdateReplace(string replaceOriginalName, IReadOnlyList<string> importedKeys, bool? preserveDisabled = null)
    {
        if (preserveDisabled.HasValue && !string.IsNullOrWhiteSpace(replaceOriginalName))
            _pendingUpdateReplaceDisabled[replaceOriginalName] = preserveDisabled.Value;

        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "CONFIRM_MOD_UPDATE_REPLACE",
            originalName = replaceOriginalName,
            importedKeys,
            displayName = Path.GetFileName(replaceOriginalName.Replace("Disabled/", "").Replace("Bundles/", ""))
        }));
    }

    private bool _collectionImportInProgress;

    private sealed class CollectionImportProgress
    {
        public long TotalBytes;
        public long DownloadedBytes;
        public long CurrentModBaseBytes;
        public int CurrentIndex;
        public int TotalMods;
        public int LastReportedPercent = -1;
        public readonly HashSet<long> CountedUnknownFileIds = new();
    }

    private CollectionImportProgress? _collectionProgress;
    private readonly object _collectionProgressLock = new();

    private void SendCollectionDownloadProgress(bool force = false)
    {
        CollectionImportProgress? progress;
        lock (_collectionProgressLock)
            progress = _collectionProgress;
        if (progress == null)
            return;

        int percent;
        int current;
        int total;
        long downloaded;
        long totalBytes;

        lock (_collectionProgressLock)
        {
            current = progress.CurrentIndex;
            total = progress.TotalMods;
            downloaded = progress.DownloadedBytes;
            totalBytes = progress.TotalBytes;

            if (totalBytes > 0)
                percent = (int)Math.Min(100, downloaded * 100L / totalBytes);
            else if (total > 0)
                percent = current > 0 ? (int)Math.Min(99, (current - 1) * 100L / total) : 0;
            else
                percent = 0;

            if (!force && percent == progress.LastReportedPercent && percent < 100)
                return;
            progress.LastReportedPercent = percent;
        }

        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "NEXUS_COLLECTION_DOWNLOAD_PROGRESS",
            percent,
            downloadedBytes = downloaded,
            totalBytes,
            current,
            total
        }));
    }


    private CancellationTokenSource? _nexusDownloadCts;
    private readonly object _nexusDownloadLock = new();

    private CancellationToken BeginNexusDownload(string fileName)
    {
        CancellationToken token;
        lock (_nexusDownloadLock)
        {
            try { _nexusDownloadCts?.Cancel(); } catch {  }
            _nexusDownloadCts?.Dispose();
            _nexusDownloadCts = new CancellationTokenSource();
            token = _nexusDownloadCts.Token;
        }

        SafeInvoke(() => SendNexusDownloadBanner(
            $"Preparing download: {fileName}…", percent: 0, cancelable: true, done: false));
        return token;
    }

    private void EndNexusDownload()
    {
        lock (_nexusDownloadLock)
        {
            _nexusDownloadCts?.Dispose();
            _nexusDownloadCts = null;
        }
        SafeInvoke(() => SendNexusDownloadBanner("", percent: 100, cancelable: false, done: true));
    }

    private void CancelNexusDownload()
    {
        lock (_nexusDownloadLock)
        {
            if (_nexusDownloadCts == null)
                return;
            LogActivity("[NEXUS] Cancel requested for active download.");
            try { _nexusDownloadCts.Cancel(); } catch {  }
        }
    }

    private void SendNexusDownloadBanner(string text, int percent, bool cancelable, bool done)
    {
        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "STATUS",
            status = new
            {
                type = "info",
                text,
                isProgress = true,
                progressId = "nexus-download",
                cancelable,
                percent = Math.Clamp(percent, 0, 100),
                done
            }
        }));
    }

    private void SafeInvoke(Action action)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) { return; }
            this.Invoke(action);
        }
        catch {  }
    }

    private NexusManager.DownloadProgressOptions BuildSingleDownloadProgressOptions(string fileName)
    {
        long? knownTotal = null;
        int lastPercent = -1;
        DateTime lastUi = DateTime.MinValue;
        DateTime lastLog = DateTime.MinValue;

        return new NexusManager.DownloadProgressOptions
        {
            SuppressInfoMessages = true,
            OnContentLengthDiscovered = len => { if (len > 0) knownTotal = len; },
            OnBytesProgress = (read, total) =>
            {
                long? effectiveTotal = (total.HasValue && total.Value > 0) ? total : knownTotal;
                int percent = (effectiveTotal.HasValue && effectiveTotal.Value > 0)
                    ? (int)Math.Min(100, read * 100L / effectiveTotal.Value)
                    : -1;

                var now = DateTime.UtcNow;

                bool shouldLog = percent >= 0
                    ? (percent / 5 != (lastPercent < 0 ? -1 : lastPercent) / 5)
                    : (now - lastLog).TotalSeconds >= 3;
                if (shouldLog)
                {
                    lastLog = now;
                    string sizePart = effectiveTotal.HasValue
                        ? $"{FormatSize(read)} / {FormatSize(effectiveTotal.Value)}"
                        : FormatSize(read);
                    LogActivity($"[NEXUS] Downloading {fileName}: {(percent >= 0 ? percent + "% " : "")}({sizePart})");
                }

                bool uiDue = (percent >= 0 && percent != lastPercent) ||
                             (now - lastUi).TotalMilliseconds >= 250;
                if (!uiDue) return;
                lastUi = now;
                lastPercent = percent;

                string text = effectiveTotal.HasValue
                    ? (percent >= 0
                        ? $"Downloading {fileName}… {percent}% ({FormatSize(read)} / {FormatSize(effectiveTotal.Value)})"
                        : $"Downloading {fileName}… ({FormatSize(read)} / {FormatSize(effectiveTotal.Value)})")
                    : $"Downloading {fileName}… {FormatSize(read)}";

                SafeInvoke(() => SendNexusDownloadBanner(text, percent < 0 ? 0 : percent, cancelable: true, done: false));
            }
        };
    }

    private async Task DownloadSingleModWithProgressAsync(
        long modId, long fileId, string fileName, string? nxmKey = null, string? nxmExpires = null)
    {
        if (_nexusManager == null) return;

        CancellationToken token = BeginNexusDownload(fileName);
        try
        {
            var options = BuildSingleDownloadProgressOptions(fileName);
            await _nexusManager.DownloadMod(modId, fileId, fileName, nxmKey, nxmExpires, options, token);
        }
        finally
        {
            EndNexusDownload();
        }
    }

    private NexusManager.DownloadProgressOptions BuildCollectionDownloadProgressOptions(long fileId)
    {
        return new NexusManager.DownloadProgressOptions
        {
            SuppressInfoMessages = true,
            OnContentLengthDiscovered = contentLength =>
            {
                if (contentLength <= 0)
                    return;

                lock (_collectionProgressLock)
                {
                    if (_collectionProgress == null || _collectionProgress.CountedUnknownFileIds.Contains(fileId))
                        return;
                    _collectionProgress.CountedUnknownFileIds.Add(fileId);
                    _collectionProgress.TotalBytes += contentLength;
                }

                this.Invoke(SendCollectionDownloadProgress);
            },
            OnBytesProgress = (bytesReadThisFile, _) =>
            {
                lock (_collectionProgressLock)
                {
                    if (_collectionProgress == null)
                        return;
                    _collectionProgress.DownloadedBytes = _collectionProgress.CurrentModBaseBytes + bytesReadThisFile;
                }

                this.Invoke(SendCollectionDownloadProgress);
            }
        };
    }

    private static string RedactNxmLink(string url)
    {
        int q = url.IndexOf('?');
        return q >= 0 ? url[..q] : url;
    }

    private static readonly TimeSpan NxmDuplicateWindow = TimeSpan.FromSeconds(30);
    private readonly Dictionary<string, DateTime> _recentNxmLinks = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _recentNxmLinksLock = new();

    private bool IsDuplicateNxmLink(string url)
    {
        string key = RedactNxmLink(url).Trim().TrimEnd('/');
        var now = DateTime.UtcNow;
        lock (_recentNxmLinksLock)
        {
            foreach (var stale in _recentNxmLinks.Where(kv => now - kv.Value > NxmDuplicateWindow).Select(kv => kv.Key).ToList())
                _recentNxmLinks.Remove(stale);

            if (_recentNxmLinks.ContainsKey(key))
                return true;

            _recentNxmLinks[key] = now;
            return false;
        }
    }

    private async Task HandleNxmLinkAsync(string url)
    {
        if (IsDuplicateNxmLink(url))
        {
            LogActivity($"[NEXUS] Ignored duplicate NXM link: {RedactNxmLink(url)}");
            return;
        }

        LogActivity($"[NEXUS] NXM link received: {RedactNxmLink(url)}");

        var readyDeadline = DateTime.UtcNow.AddSeconds(60);
        while ((!_applicationReady || _nexusManager == null) && !IsDisposed && DateTime.UtcNow < readyDeadline)
            await Task.Delay(100);

        if (_nexusManager == null)
        {
            LogError("[NEXUS] NXM link dropped: Nexus integration was not ready within 60s.");
            SendStatusMessage("error", "Could not start the Nexus download. Try the link again.", "nexus_download_failed");
            return;
        }

        if (NexusManager.TryParseNxmCollectionLink(url, out var collectionSlug, out var collectionRevision))
        {
            _ = Task.Run(async () => await HandleCollectionImportAsync(collectionSlug, collectionRevision));
            return;
        }

        if (NexusManager.TryParseCollectionUrl(url, out collectionSlug, out collectionRevision))
        {
            _ = Task.Run(async () => await HandleCollectionImportAsync(collectionSlug, collectionRevision));
            return;
        }

        if (!NexusManager.TryParseNxmLink(url, out var modId, out var fileId, out var nxmKey, out var nxmExpires))
        {
            string message = url.Contains("collection", StringComparison.OrdinalIgnoreCase)
                ? "Unsupported collection link. Log in to Nexus Mods and try again, or paste the collection URL in Settings."
                : "Invalid NXM link.";
            string key = url.Contains("collection", StringComparison.OrdinalIgnoreCase)
                ? "nexus_collection_invalid_link"
                : "nexus_download_failed";
            SendStatusMessage("error", message, key);
            return;
        }

        if (modId == NexusManager.AppNexusModId)
        {
            HandleAppUpdateFromNxm(fileId, nxmKey, nxmExpires);
            return;
        }

        SendStatusMessage("info", $"Processing NXM Link: Mod {modId}, File {fileId}...");

        await Task.Run(async () =>
        {
            var info = await _nexusManager.ResolveImportInfoAsync(modId, fileId);
            if (info == null)
            {
                LogError($"[NEXUS] Could not resolve mod info for mod={modId}, file={fileId}.");
                this.Invoke(() => SendStatusMessage("error", "Could not resolve Nexus mod info.", "nexus_download_failed"));
                return;
            }

            info.NxmKey = nxmKey;
            info.NxmExpires = nxmExpires;

            this.Invoke(() =>
            {
                var existingPending = ResolvePendingReplacementForMod(info.ModId, info.FileId);
                string replaceOriginalName = existingPending?.ReplaceOriginalName ?? "";
                var pending = BuildPendingNexusImport(
                    info.ModId,
                    info.FileId,
                    info.FileName,
                    info.FileVersion,
                    info.FileUploaded,
                    info.ModName,
                    info.Author,
                    info.Details,
                    info.Category,
                    replaceOriginalName: replaceOriginalName);
                pending.IsBulkUpdate = existingPending?.IsBulkUpdate == true;
                RegisterPendingNexusImport(pending);
            });

            await DownloadSingleModWithProgressAsync(
                info.ModId,
                info.FileId,
                info.FileName,
                info.NxmKey,
                info.NxmExpires);
        });
    }

    private async Task HandleCollectionImportAsync(string slug, int? revision)
    {
        if (_nexusManager == null)
            return;

        if (_collectionImportInProgress)
        {
            SendStatusMessage("warning", "A collection import is already in progress.", "nexus_collection_in_progress");
            return;
        }

        if (!nexusLoggedIn)
        {
            SendStatusMessage("error", "Log in to Nexus Mods in Settings before importing a collection.", "nexus_collection_login_required");
            return;
        }

        _collectionImportInProgress = true;

        try
        {
            SendStatusMessage("info", "Fetching collection from Nexus...", "nexus_collection_fetching");

            var collection = await _nexusManager.FetchCollectionModsAsync(slug, revision);
            if (!string.IsNullOrWhiteSpace(collection.Error))
            {
                SendStatusMessage("error", collection.Error, "nexus_collection_fetch_failed");
                return;
            }

            if (collection.Mods.Count == 0)
            {
                SendStatusMessage("error", "Collection has no downloadable mods.", "nexus_collection_empty");
                return;
            }

            string collectionLabel = string.IsNullOrWhiteSpace(collection.CollectionName)
                ? collection.Slug
                : collection.CollectionName;

            var downloadQueue = new List<(NexusManager.CollectionModEntry Entry, NexusManager.NexusImportInfo Info, int CollectionIndex)>();
            long totalBytes = 0;
            int unknownSizeCount = 0;
            int failed = 0;
            int collectionIndex = 0;

            foreach (var entry in collection.Mods)
            {
                collectionIndex++;
                long modId = entry.ModId;
                long fileId = entry.FileId;

                if (modId <= 0)
                {
                    failed++;
                    LogError($"[NEXUS] Collection mod skipped: missing mod ID for file {fileId}.");
                    SendStatusMessage(
                        "warning",
                        $"Skipped a collection mod (file {fileId}) — missing mod ID.",
                        "nexus_collection_mod_skipped",
                        new object[] { fileId });
                    continue;
                }

                try
                {
                    var info = await _nexusManager.ResolveImportInfoAsync(modId, fileId);
                    if (info == null || info.ModId <= 0 || info.FileId <= 0)
                    {
                        failed++;
                        LogError($"[NEXUS] Collection mod skipped: could not resolve mod/file for file {fileId}.");
                        SendStatusMessage(
                            "warning",
                            $"Skipped a collection mod (file {fileId}) — could not resolve mod info.",
                            "nexus_collection_mod_skipped",
                            new object[] { fileId });
                        continue;
                    }

                    if (info.FileSizeBytes > 0)
                        totalBytes += info.FileSizeBytes;
                    else
                        unknownSizeCount++;

                    downloadQueue.Add((entry, info, collectionIndex));
                }
                catch (Exception ex)
                {
                    failed++;
                    LogError($"[NEXUS] Collection resolve failed (file {fileId}): {ex.Message}");
                    SendStatusMessage(
                        "warning",
                        $"Failed to queue mod file {fileId}: {ex.Message}",
                        "nexus_collection_mod_failed",
                        new object[] { fileId, ex.Message });
                }
            }

            if (unknownSizeCount > 0)
                LogActivity($"[NEXUS] Collection import: {unknownSizeCount} mod file(s) have unknown size; progress will update when downloads begin.");

            lock (_collectionProgressLock)
            {
                _collectionProgress = new CollectionImportProgress
                {
                    TotalBytes = totalBytes,
                    TotalMods = collection.Mods.Count
                };
            }

            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "NEXUS_COLLECTION_STARTED",
                collectionName = collectionLabel,
                slug = collection.Slug,
                revision = collection.RevisionNumber,
                total = collection.Mods.Count,
                totalBytes
            }));

            SendCollectionDownloadProgress(force: true);

            int queued = 0;

            foreach (var (entry, info, orderIndex) in downloadQueue)
            {
                long modId = info.ModId;
                long fileId = info.FileId;
                string fileName = string.IsNullOrWhiteSpace(entry.FileName) ? info.FileName : entry.FileName;
                string fileVersion = string.IsNullOrWhiteSpace(entry.FileVersion) ? info.FileVersion : entry.FileVersion;

                lock (_collectionProgressLock)
                {
                    if (_collectionProgress != null)
                        _collectionProgress.CurrentIndex = orderIndex;
                }
                SendCollectionDownloadProgress(force: true);

                try
                {
                    lock (_collectionProgressLock)
                    {
                        if (_collectionProgress != null)
                            _collectionProgress.CurrentModBaseBytes = _collectionProgress.DownloadedBytes;
                    }

                    this.Invoke(() =>
                    {
                        _pendingNexusImport = BuildPendingNexusImport(
                            modId,
                            fileId,
                            fileName,
                            fileVersion,
                            info.FileUploaded,
                            info.ModName,
                            info.Author,
                            info.Details,
                            info.Category);
                    });

                    var progressOptions = BuildCollectionDownloadProgressOptions(fileId);
                    await _nexusManager.DownloadMod(modId, fileId, fileName, progressOptions: progressOptions);
                    queued++;
                }
                catch (Exception ex)
                {
                    failed++;
                    LogError($"[NEXUS] Collection mod download failed (file {fileId}): {ex.Message}");
                    SendStatusMessage(
                        "warning",
                        $"Failed to queue mod file {fileId}: {ex.Message}",
                        "nexus_collection_mod_failed",
                        new object[] { fileId, ex.Message });
                }

                SendCollectionDownloadProgress(force: true);
            }

            SendCollectionDownloadProgress(force: true);

            lock (_collectionProgressLock)
            {
                if (_collectionProgress != null && _collectionProgress.TotalBytes > 0)
                    _collectionProgress.DownloadedBytes = _collectionProgress.TotalBytes;
            }
            SendCollectionDownloadProgress(force: true);

            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "NEXUS_COLLECTION_COMPLETE",
                collectionName = collectionLabel,
                queued,
                failed,
                total = collection.Mods.Count
            }));

            if (failed == 0)
            {
                SendStatusMessage(
                    "success",
                    $"Collection \"{collectionLabel}\" queued: {queued} mod{(queued == 1 ? "" : "s")} downloading.",
                    "nexus_collection_complete",
                    new object[] { collectionLabel, queued });
            }
            else
            {
                SendStatusMessage(
                    "warning",
                    $"Collection \"{collectionLabel}\" finished with {queued} queued and {failed} skipped/failed.",
                    "nexus_collection_complete_partial",
                    new object[] { collectionLabel, queued, failed });
            }

            PersistImportedCollection(collection, collectionLabel);
        }
        finally
        {
            _collectionImportInProgress = false;
            lock (_collectionProgressLock)
                _collectionProgress = null;
        }
    }

    private List<string> NormalizeImportPaths(List<string> files)
    {
        return files
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => {
                try { return Path.GetFullPath(f).Trim(); }
                catch (Exception ex) { LogError($"[IMPORT] Failed to normalize path '{f}': {ex.Message}"); return f.Trim(); }
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private bool TryGetString(JsonElement root, string propertyName, out string value, bool required = false)
    {
        value = string.Empty;
        if (!root.TryGetProperty(propertyName, out var prop))
        {
            if (required) LogError($"[RCV] Missing required property '{propertyName}'.");
            return !required;
        }
        if (prop.ValueKind == JsonValueKind.String)
        {
            value = prop.GetString() ?? string.Empty;
            return true;
        }
        if (required) LogError($"[RCV] Invalid type for '{propertyName}'. Expected string.");
        return false;
    }

    private bool TryGetBool(JsonElement root, string propertyName, out bool value)
    {
        value = false;
        if (!root.TryGetProperty(propertyName, out var prop))
        {
            LogError($"[RCV] Missing required property '{propertyName}'.");
            return false;
        }
        if (prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False)
        {
            value = prop.GetBoolean();
            return true;
        }
        LogError($"[RCV] Invalid type for '{propertyName}'. Expected boolean.");
        return false;
    }

    private bool TryGetInt32(JsonElement root, string propertyName, out int value)
    {
        value = 0;
        if (!root.TryGetProperty(propertyName, out var prop))
        {
            LogError($"[RCV] Missing required property '{propertyName}'.");
            return false;
        }
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out value))
        {
            return true;
        }
        LogError($"[RCV] Invalid type/value for '{propertyName}'. Expected int.");
        return false;
    }

    private bool TryGetInt64(JsonElement root, string propertyName, out long value)
    {
        value = 0;
        if (!root.TryGetProperty(propertyName, out var prop))
        {
            LogError($"[RCV] Missing required property '{propertyName}'.");
            return false;
        }
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out value))
        {
            return true;
        }
        LogError($"[RCV] Invalid type/value for '{propertyName}'. Expected long.");
        return false;
    }

    private bool TryGetArray(JsonElement root, string propertyName, out JsonElement arrayElement, bool required = true)
    {
        arrayElement = default;
        if (!root.TryGetProperty(propertyName, out var prop))
        {
            if (required) LogError($"[RCV] Missing required property '{propertyName}'.");
            return false;
        }
        if (prop.ValueKind == JsonValueKind.Array)
        {
            arrayElement = prop;
            return true;
        }
        LogError($"[RCV] Invalid type for '{propertyName}'. Expected array.");
        return false;
    }

    private List<string> GetStringList(JsonElement root, string propertyName, bool required = false)
    {
        if (!TryGetArray(root, propertyName, out var arr, required)) return new List<string>();
        return arr.EnumerateArray()
            .Where(v => v.ValueKind == JsonValueKind.String)
            .Select(v => v.GetString() ?? string.Empty)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .ToList();
    }

    private List<F76ManagerApp.Managers.Ba2PartialSelection> ParseBa2PartialList(JsonElement root)
    {
        var result = new List<F76ManagerApp.Managers.Ba2PartialSelection>();
        if (!TryGetArray(root, "ba2Partial", out var arr, required: false)) return result;

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (!TryGetString(item, "archive", out var archive) || string.IsNullOrWhiteSpace(archive)) continue;

            var paths = GetStringList(item, "paths");
            if (paths.Count == 0) continue;

            result.Add(new F76ManagerApp.Managers.Ba2PartialSelection
            {
                Archive = archive,
                Paths = paths
            });
        }

        return result;
    }

    private List<F76ManagerApp.Managers.Ba2Replacement> ParseBa2ReplacementList(JsonElement root)
    {
        var result = new List<F76ManagerApp.Managers.Ba2Replacement>();
        if (!TryGetArray(root, "replacements", out var arr, required: false)) return result;

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (!TryGetString(item, "path", out var entryPath) || string.IsNullOrWhiteSpace(entryPath)) continue;
            if (!TryGetString(item, "source", out var source) || string.IsNullOrWhiteSpace(source)) continue;
            string archive = TryGetString(item, "archive", out var archiveValue) ? archiveValue : "";

            result.Add(new F76ManagerApp.Managers.Ba2Replacement
            {
                Archive = archive,
                Path = entryPath,
                Source = source
            });
        }

        return result;
    }

    private List<F76ManagerApp.Managers.FolderPartialSelection> ParseFolderPartialList(JsonElement root)
    {
        var result = new List<F76ManagerApp.Managers.FolderPartialSelection>();
        if (!TryGetArray(root, "folderPartial", out var arr, required: false)) return result;

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (!TryGetString(item, "folder", out var folder) || string.IsNullOrWhiteSpace(folder)) continue;

            var paths = GetStringList(item, "paths");
            if (paths.Count == 0) continue;

            result.Add(new F76ManagerApp.Managers.FolderPartialSelection
            {
                Folder = folder,
                Paths = paths
            });
        }

        return result;
    }

    private bool TryGetRgb(JsonElement root, out int r, out int g, out int b)
    {
        r = 0; g = 0; b = 0;
        return TryGetInt32(root, "r", out r) &&
               TryGetInt32(root, "g", out g) &&
               TryGetInt32(root, "b", out b);
    }

    private void HandleAddOrImportFilesMessage(JsonElement root, bool fallbackToPicker)
    {
        var files = GetStringList(root, "files", required: false);
        if (files.Count > 0)
        {
            this.Invoke(new Action(() => HandleAddModFiles(files)));
            return;
        }

        if (fallbackToPicker)
        {
            this.Invoke(HandleAddMod);
        }
    }

    private static readonly HashSet<string> QuietWebMessageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "NAVIGATE_TO",
        "GET_DATA",
        "LOAD_LANGUAGE",
        "JS_LOG",
        "SYNC_TWEAKS_FROM_INI",
    };

    private static bool ShouldLogWebMessage(string type) =>
        !string.IsNullOrWhiteSpace(type) && !QuietWebMessageTypes.Contains(type);

    private bool TryHandleStartupWebMessage(JsonElement root, string type)
    {
        if (_applicationReady) return false;

        switch (type)
        {
            case "LOAD_LANGUAGE":
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    string reqLang = TryGetString(root, "lang", out var lang) ? lang : "en-US";
                    HandleLoadLanguage(reqLang);
                    StartupTrace.Mark($"LOAD_LANGUAGE({reqLang}) handled before ready in {sw.ElapsedMilliseconds}ms");
                }
                return true;
            case "GET_DATA":
                StartupTrace.Mark("GET_DATA received before ready → queued");
                _pendingGetDataRequest = true;
                return true;
            case "JS_LOG":
                if (TryGetString(root, "message", out var logMessage))
                {
                    if (logMessage.StartsWith("[BOOT]", StringComparison.Ordinal)) StartupTrace.Mark("JS " + logMessage);
                    LogActivity($"[JS-LOG] {logMessage}");
                }
                return true;
        }

        return false;
    }

    private async void OnWebMessageReceived(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e)
    {
        try 
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("type", out var typeProp))
            {
                string type = typeProp.GetString() ?? "";
                if (TryHandleStartupWebMessage(root, type)) return;
                if (!_applicationReady) return;

                if (ShouldLogWebMessage(type))
                    LogActivity($"[RCV] {type}");

                switch (type)
                {
                    case "GET_DATA":
                        bool isInitial = !_initialGetDataHandled;
                        if (!isInitial)
                            _modManager.InvalidateModsListCache();
                        _initialGetDataHandled = true;
                        SendDataToWeb(deferHeavyWork: true, deferModScan: false, allowPrewarmed: isInitial);
                        break;
                    case "SYNC_TWEAKS_FROM_INI":
                        SyncTweakValuesFromIni();
                        SendDataToWeb();
                        break;
                    case "CLEAR_ERROR_LOG": HandleClearErrorLog(); break;
                    case "CLEAR_ACTIVITY_LOG": HandleClearActivityLog(); break;
                    case "SHARE_LOGS": HandleShareLogs(root); break;
                    case "OPEN_LOGS_FOLDER": HandleOpenLogsFolder(); break;
                    case "OPEN_LOGS_POPOUT": HandleOpenLogsPopout(); break;
                    case "GET_LOGS":
                        if (webView?.CoreWebView2 != null) HandleGetLogs(webView.CoreWebView2);
                        break;
                    case "DEPLOY_MODS": HandleDeploy(root); break;
                    case "ADD_MOD":
                        HandleAddOrImportFilesMessage(root, fallbackToPicker: true);
                        break;
                    case "DELETE_MOD": 
                        if (TryGetString(root, "name", out var dModName, required: true))
                        {
                            LogActivity($"[RCV-DELETE] Request to delete: '{dModName}'");
                            HandleDeleteMod(dModName);
                        }
                        break;
                    case "DELETE_ALL_MODS":
                        HandleDeleteAllMods();
                        break;
                    case "LAUNCH_GAME": await HandleLaunchGame(); break;
                    case "APPLY_CHANGES": await HandleApplyChanges(); break;
                    case "TEST_CONFIG": HandleTestConfig(); break;
                    case "DEPLOY_ALL": HandleDeployAll(root); break;
                    case "UPDATE_SETTING":
                        if (TryGetString(root, "key", out var key, required: true) && root.TryGetProperty("value", out var value))
                        {
                            await HandleUpdateSetting(key, value);
                        }
                        else
                        {
                            LogError("[RCV] UPDATE_SETTING ignored due to missing/invalid payload.");
                        }
                        break;
                    case "SAVE_CONFIG_EDITOR_FONT":
                        HandleSaveConfigEditorFont(root);
                        break;
                    case "CONFIG_EDITOR_FIND_ACTIVE":
                        SetConfigEditorFindActive(root.TryGetProperty("active", out var findActive) && findActive.ValueKind == JsonValueKind.True);
                        break;
                    case "UPDATE_SETTINGS_BATCH": 
                        string? pn = null;
                        if (root.TryGetProperty("presetName", out var pElem) && pElem.ValueKind == JsonValueKind.String) pn = pElem.GetString();
                        if (root.TryGetProperty("settings", out var settingsElem))
                        {
                            await HandleUpdateSettingsBatch(settingsElem, pn);
                        }
                        else
                        {
                            LogError("[RCV] UPDATE_SETTINGS_BATCH missing 'settings'.");
                        }
                        break;
                    case "UPDATE_MOD_ORDER":
                        if (root.TryGetProperty("order", out var orderElem)) HandleUpdateModOrder(orderElem);
                        else LogError("[RCV] UPDATE_MOD_ORDER missing 'order'.");
                        break;
                    case "TOGGLE_MOD":
                        if (TryGetString(root, "name", out var toggleName, required: true) &&
                            TryGetBool(root, "enabled", out var toggleEnabled))
                        {
                            HandleToggleMod(toggleName, toggleEnabled);
                        }
                        break;
                    case "BULK_TOGGLE_MODS":
                        if (TryGetBool(root, "enabled", out var bulkEnabled) &&
                            root.TryGetProperty("names", out var namesElem) &&
                            namesElem.ValueKind == JsonValueKind.Array)
                        {
                            HandleBulkToggleMods(bulkEnabled, namesElem);
                        }
                        else
                        {
                            LogError("[RCV] BULK_TOGGLE_MODS missing 'enabled' or 'names' array.");
                        }
                        break;
                    case "UPDATE_MOD_GROUPS":
                        if (root.TryGetProperty("groups", out var groupsElem)) HandleUpdateModPresets(groupsElem);
                        else if (root.TryGetProperty("presets", out var groupsAsPresets)) HandleUpdateModPresets(groupsAsPresets);
                        else LogError("[RCV] UPDATE_MOD_GROUPS missing 'groups'.");
                        break;
                    case "UPDATE_MOD_PRESETS":
                        if (root.TryGetProperty("presets", out var presetsElem)) HandleUpdateModPresets(presetsElem);
                        else LogError("[RCV] UPDATE_MOD_PRESETS missing 'presets'.");
                        break;
                    case "SET_ACTIVE_MOD_PRESET":
                        HandleSetActiveModPreset(TryGetString(root, "name", out var setPresetName) ? setPresetName : "");
                        break;
                    case "APPLY_MOD_PRESET":
                        HandleApplyModPreset(
                            TryGetString(root, "name", out var applyPresetName) ? applyPresetName : "",
                            root.TryGetProperty("presets", out var applyPresetsElem) ? applyPresetsElem : (JsonElement?)null);
                        break;
                    case "EXPORT_MOD_PRESET":
                        HandleExportModPreset(TryGetString(root, "name", out var exportPresetName) ? exportPresetName : "");
                        break;
                    case "IMPORT_MOD_PRESET":
                        HandleImportModPreset();
                        break;
                    case "UPDATE_MOD_METADATA":
                        if (TryGetString(root, "originalName", out var originalName, required: true) &&
                            root.TryGetProperty("metadata", out var metadataElem))
                        {
                            HandleUpdateModMetadata(originalName, metadataElem);
                        }
                        else
                        {
                            LogError("[RCV] UPDATE_MOD_METADATA missing fields.");
                        }
                        break;
                    case "NAVIGATE_TO":
                        HandleNavigation(TryGetString(root, "section", out var section) ? section : "dashboard");
                        break;
                    case "BROWSE_FOLDER":
                        HandleBrowseFolder(
                            TryGetString(root, "target", out var target) ? target : "",
                            TryGetString(root, "path", out var browsePath) ? browsePath : null);
                        break;
                    case "BROWSE_EXECUTABLE":
                        HandleBrowseExecutable(
                            TryGetString(root, "target", out var fileTarget) ? fileTarget : "",
                            TryGetString(root, "path", out var fileBrowsePath) ? fileBrowsePath : null);
                        break;
                    case "IMPORT_USER_THEME":
                        HandleImportUserTheme();
                        break;
                    case "OPEN_THEME_CREATOR":
                    {
                        string? editThemeId = null;
                        if (TryGetString(root, "editThemeId", out var etid) && !string.IsNullOrWhiteSpace(etid))
                            editThemeId = etid.Trim();
                        HandleOpenThemeCreator(editThemeId);
                        break;
                    }
                    case "HERO_BANNER_SIZE":
                    {
                        try
                        {
                            int w = root.TryGetProperty("width", out var wEl) && wEl.TryGetInt32(out var wi) ? Math.Clamp(wi, 1, 10000) : 0;
                            int h = root.TryGetProperty("height", out var hEl) && hEl.TryGetInt32(out var hi) ? Math.Clamp(hi, 1, 10000) : 0;
                            if (w > 0 && h > 0 && _themeCreator?.CoreWebView != null)
                            {
                                _themeCreator.CoreWebView.PostWebMessageAsJson(JsonSerializer.Serialize(new
                                {
                                    type = "HERO_BANNER_SIZE",
                                    width = w,
                                    height = h,
                                }));
                            }
                        }
                        catch { }
                        break;
                    }
                    case "SAVE_THEME_PACKAGE":
                        HandleSaveThemePackage(root);
                        break;
                    case "OPEN_THEMES_FOLDER":
                        HandleOpenThemesFolder();
                        break;
                    case "RELOAD_USER_THEMES":
                        HandleReloadUserThemes();
                        break;
                    case "DELETE_USER_THEME":
                        if (TryGetString(root, "id", out var deleteThemeId, required: true)) HandleDeleteUserTheme(deleteThemeId);
                        break;
                    case "SAVE_MANAGER_SETTINGS":
                        if (root.TryGetProperty("settings", out var managerSettingsElem)) HandleSaveManagerSettings(managerSettingsElem);
                        else LogError("[RCV] SAVE_MANAGER_SETTINGS missing 'settings'.");
                        break;
                    case "CREATE_PROFILE": 
                        if (TryGetString(root, "name", out var cpName, required: true))
                        {
                            string cpMode = (root.TryGetProperty("mode", out var mProp) && mProp.ValueKind == JsonValueKind.String) ? (mProp.GetString() ?? "clone") : "clone";
                            HandleCreateProfile(cpName, cpMode);
                        }
                        break;
                    case "DELETE_PROFILE":
                        if (TryGetString(root, "name", out var deleteProfileName, required: true)) HandleDeleteProfile(deleteProfileName);
                        break;
                    case "SWITCH_PROFILE":
                        if (TryGetString(root, "name", out var switchProfileName, required: true)) HandleSwitchProfile(switchProfileName);
                        break;
                    case "CHECK_CONFLICTS": RefreshConflictCount(true); break;
                    case "OPEN_IN_BROWSER":
                        if (TryGetString(root, "url", out var browserUrl, required: true)) HandleOpenInBrowser(browserUrl);
                        break;
                    case "SET_WINDOW_CHROME":
                        HandleSetWindowChrome(root);
                        break;
                    case "BACKUP_ALL":
                        HandleBackupIni();
                        HandleBackupConfigs();
                        HandleBackupMods();
                        break;
                    case "BACKUP_INI": HandleBackupIni(); break;
                    case "BACKUP_MODS": HandleBackupMods(); break;
                    case "BACKUP_CONFIGS": HandleBackupConfigs(); break;
                    case "DELETE_ALL_CONFIGS": HandleDeleteAllConfigs(); break;
                    case "RESET_CONFIG": HandleResetConfig(); break;
                    case "CLEAR_CACHE": await HandleClearCacheTask(); break;
                    case "SWITCH_PLATFORM": HandleSwitchPlatform(); break;
                    case "SWITCH_STEAM_BRANCH": HandleSwitchSteamBranch(); break;
                    case "TRANSFER_MODS_ACROSS_PLATFORMS":
                    {
                        bool transferOverwrite = !TryGetBool(root, "overwrite", out var tOw) || tOw;
                        string transferScope = TryGetString(root, "scope", out var tScope) ? tScope : "mods";
                        string transferSource = NormalizeInstallId(TryGetString(root, "source", out var tSrc) ? tSrc : null);
                        string transferTarget = NormalizeInstallId(TryGetString(root, "target", out var tDst) ? tDst : null);
                        if (transferSource.Length == 0 || transferTarget.Length == 0)
                        {
                            string currentInstall = GetCurrentInstallId();
                            string otherInstall = GetLegacyOtherInstallId(currentInstall);
                            bool fromOther = TryGetString(root, "direction", out var tDir)
                                && string.Equals(tDir, "from-other", StringComparison.OrdinalIgnoreCase);
                            transferSource = fromOther ? otherInstall : currentInstall;
                            transferTarget = fromOther ? currentInstall : otherInstall;
                        }
                        HandleTransferModsBetweenInstalls(transferSource, transferTarget, transferScope, transferOverwrite);
                        break;
                    }
                    case "SAVE_PIPBOY_COLORS":
                        if (TryGetRgb(root, out var r, out var g, out var b))
                        {
                            HandleSavePipboyColors(r, g, b);
                        }
                        break;
                    case "GET_INTERFACE_COLORS": HandleGetInterfaceColors(); break;
                    case "SAVE_INTERFACE_COLORS":
                        {
                            string icTarget = TryGetString(root, "target", out var targetColor) ? targetColor : "pipboy";
                            if (TryGetRgb(root, out var icR, out var icG, out var icB))
                            {
                                HandleSaveInterfaceColors(icTarget, icR, icG, icB);
                            }
                        }
                        break;
                    case "SAVE_INTERFACE_COLORS_BATCH":
                        if (root.TryGetProperty("colors", out var colorsElem)) HandleSaveInterfaceColorsBatch(colorsElem);
                        else LogError("[RCV] SAVE_INTERFACE_COLORS_BATCH missing 'colors'.");
                        break;
                    case "JS_LOG":
                        if (TryGetString(root, "message", out var logMessage))
                        {
                            if (logMessage.StartsWith("[BOOT]", StringComparison.Ordinal))
                            {
                                if (logMessage.Contains("UPDATE_DATA applied (first=true", StringComparison.Ordinal))
                                    StartupTrace.Stop("JS " + logMessage);
                                else
                                    StartupTrace.Mark("JS " + logMessage);
                            }
                            LogActivity($"[JS-LOG] {logMessage}");
                        }
                        break;
                    case "ENDORSEMENT_CONFIRMED": _endorsementManager.ConfirmEndorsement(); break;
                    case "ENDORSEMENT_DISMISSED": _endorsementManager.DismissEndorsement(); break;
                    case "LOAD_LANGUAGE":
                        {
                            var swLang = System.Diagnostics.Stopwatch.StartNew();
                            string reqLang = TryGetString(root, "lang", out var lang) ? lang : "en-US";
                            HandleLoadLanguage(reqLang);
                            StartupTrace.Mark($"LOAD_LANGUAGE({reqLang}) handled in {swLang.ElapsedMilliseconds}ms");
                        }
                        break;
                    case "CREATE_BUNDLE":
                        {
                            string bName = TryGetString(root, "name", out var name) ? name : "Bundle";
                            var bMods = GetStringList(root, "mods");
                            var bFolders = GetStringList(root, "folders");
                            var bPartial = ParseBa2PartialList(root);
                            var bFolderPartial = ParseFolderPartialList(root);
                            var bReplacements = ParseBa2ReplacementList(root);
                            if (bMods.Count == 0 && bFolders.Count == 0 && bPartial.Count == 0 && bFolderPartial.Count == 0)
                            {
                                LogError("[RCV] CREATE_BUNDLE missing or empty 'mods', 'folders', 'ba2Partial', and 'folderPartial'.");
                                break;
                            }
                            string bCompression = (root.TryGetProperty("compression", out var cProp) && cProp.ValueKind == JsonValueKind.String) ? (cProp.GetString() ?? "0") : "0";
                            string bFormat = (root.TryGetProperty("format", out var formatProp) && formatProp.ValueKind == JsonValueKind.String) ? (formatProp.GetString() ?? "Auto") : "Auto";

                            if (TryGetString(root, "editLoose", out var editLooseKey) && !string.IsNullOrWhiteSpace(editLooseKey))
                            {
                                var editLooseTarget = _modManager.PrepareLooseModEdit(editLooseKey, out string editLooseError);
                                if (editLooseTarget == null)
                                {
                                    SendStatusMessage("error", $"Could not edit mod: {editLooseError}", "bundle_edit_failed", new object[] { editLooseError ?? "" });
                                    break;
                                }
                                _bundleManager.CreateBundle(editLooseTarget.BaseName, bMods, bFolders, bPartial, bFolderPartial, bReplacements, editLooseTarget, bCompression, bFormat, generatedFiles => this.Invoke(() => {
                                    _modManager.FinishLooseModEdit(editLooseTarget, generatedFiles);
                                    RefreshConflictCount();
                                    SendDataToWeb();
                                }));
                                break;
                            }

                            if (TryGetString(root, "editMod", out var editModKey) && !string.IsNullOrWhiteSpace(editModKey))
                            {
                                var editModTarget = _modManager.PrepareModArchiveEdit(editModKey, out string editModError);
                                if (editModTarget == null)
                                {
                                    SendStatusMessage("error", $"Could not edit mod: {editModError}", "bundle_edit_failed", new object[] { editModError ?? "" });
                                    break;
                                }
                                _bundleManager.CreateBundle(editModTarget.BaseName, bMods, bFolders, bPartial, bFolderPartial, bReplacements, editModTarget, bCompression, bFormat, generatedFiles => this.Invoke(() => {
                                    string newKey = _modManager.FinishModArchiveEdit(editModTarget, generatedFiles);
                                    if (!string.Equals(newKey, editModTarget.Key, StringComparison.OrdinalIgnoreCase))
                                        ReplaceModKeyEverywhere(editModTarget.Key, newKey);
                                    RefreshConflictCount();
                                    SendDataToWeb();
                                }));
                                break;
                            }

                            if (TryGetString(root, "editBundle", out var editBundleKey) && !string.IsNullOrWhiteSpace(editBundleKey))
                            {
                                var editTarget = _modManager.PrepareBundleEdit(editBundleKey, out string editError);
                                if (editTarget == null)
                                {
                                    if (string.Equals(editError, "This mod is not a bundle.", StringComparison.Ordinal))
                                        SendStatusMessage("error", editError, "bundle_not_a_bundle");
                                    else
                                        SendStatusMessage("error", $"Could not edit bundle: {editError}", "bundle_edit_failed", new object[] { editError ?? "" });
                                    break;
                                }
                                _bundleManager.CreateBundle(editTarget.BaseName, bMods, bFolders, bPartial, bFolderPartial, bReplacements, editTarget, bCompression, bFormat, generatedFiles => this.Invoke(() => {
                                    string newKey = _modManager.FinishBundleEdit(editTarget, generatedFiles);
                                    if (!string.Equals(newKey, editTarget.Key, StringComparison.OrdinalIgnoreCase))
                                        SyncProfileAfterModMovedToBundles(new List<string> { editTarget.Key }, newKey);
                                    RefreshConflictCount();
                                    SendDataToWeb();
                                }));
                                break;
                            }

                            _bundleManager.CreateBundle(bName, bMods, bFolders, bPartial, bFolderPartial, bReplacements, bCompression, bFormat, generatedFiles => this.Invoke(() => {
                                AddNewBundleToActiveProfileAndPreset(generatedFiles);
                                RefreshConflictCount();
                                SendDataToWeb();
                            }));
                        }
                        break;
                    case "BUNDLE_BROWSE_FOLDER":
                        {
                            string? mergeInto = TryGetString(root, "mergeInto", out var mergeArchive) ? mergeArchive : null;
                            HandleBundleBrowseFolder(mergeInto);
                        }
                        break;
                    case "BUNDLE_PICK_OVERLAY":
                        if (TryGetString(root, "archive", out var overlayArchive, required: true))
                        {
                            string overlayMode = TryGetString(root, "mode", out var overlayModeVal) ? overlayModeVal : "files";
                            string targetDir = TryGetString(root, "targetDir", out var overlayTarget) ? overlayTarget : "";
                            HandleBundlePickOverlay(overlayArchive, targetDir, overlayMode);
                        }
                        break;
                    case "BUNDLE_OVERLAY_FROM_FOLDERS":
                        if (TryGetString(root, "archive", out var overlayFromArchive, required: true))
                        {
                            var overlayFolders = GetStringList(root, "folders");
                            string overlayFromTarget = TryGetString(root, "targetDir", out var overlayFromDir) ? overlayFromDir : "";
                            HandleBundleOverlayFromFolders(overlayFromArchive, overlayFolders, overlayFromTarget);
                        }
                        break;
                    case "BUNDLE_EXTRACT":
                        if (TryGetString(root, "archive", out var extractArchive, required: true))
                        {
                            var extractPaths = GetStringList(root, "paths");
                            if (extractPaths.Count == 1)
                                HandleBundleExtractSingle(extractArchive, extractPaths[0]);
                            else
                                HandleBundleExtract(extractArchive, extractPaths);
                        }
                        break;
                    case "BUNDLE_ISOLATE_SELECTION":
                        if (TryGetString(root, "archive", out var isolateArchive, required: true))
                        {
                            var isolatePaths = GetStringList(root, "paths");
                            var isolateReplacements = ParseBa2ReplacementList(root);
                            HandleBundleIsolateSelection(isolateArchive, isolatePaths, isolateReplacements);
                        }
                        break;
                    case "BUNDLE_STAGE_LOOSE":
                        if (TryGetString(root, "key", out var stageLooseKey, required: true))
                            HandleBundleStageLoose(stageLooseKey);
                        break;
                    case "BUNDLE_DISCARD_ISOLATED":
                        if (TryGetString(root, "path", out var discardIsolatedPath, required: true))
                            HandleBundleDiscardIsolated(discardIsolatedPath);
                        break;
                    case "BUNDLE_LIST_BA2":
                        if (TryGetString(root, "path", out var listBa2Path, required: true))
                            HandleBundleListBa2(listBa2Path);
                        break;
                    case "BUNDLE_ADD_DROPPED_FILES":
                        {
                            var dropSources = new List<(string Kind, string Ref)>();
                            if (TryGetArray(root, "sources", out var sourcesArr, required: false))
                            {
                                foreach (var item in sourcesArr.EnumerateArray())
                                {
                                    if (item.ValueKind != JsonValueKind.Object) continue;
                                    string kind = TryGetString(item, "kind", out var kindVal) ? (kindVal ?? "") : "";
                                    string srcRef = TryGetString(item, "ref", out var refVal) ? (refVal ?? "") : "";
                                    if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(srcRef)) continue;
                                    dropSources.Add((kind.Trim().ToLowerInvariant(), srcRef));
                                }
                            }
                            HandleBundleDroppedFiles(e.AdditionalObjects, dropSources);
                        }
                        break;
                    case "BUNDLE_PREVIEW_FILE":
                        if (TryGetString(root, "source", out var previewSource, required: true) &&
                            TryGetString(root, "path", out var previewEntryPath, required: true))
                        {
                            string previewMode = TryGetString(root, "mode", out var previewModeValue) ? previewModeValue : "ba2";
                            int previewRequestId = 0;
                            if (root.TryGetProperty("requestId", out var previewRequestProp) &&
                                previewRequestProp.ValueKind == JsonValueKind.Number &&
                                previewRequestProp.TryGetInt32(out var previewRequestValue))
                            {
                                previewRequestId = previewRequestValue;
                            }
                            bool previewWantModel = root.TryGetProperty("model", out var previewModelProp) &&
                                (previewModelProp.ValueKind == JsonValueKind.True ||
                                 (previewModelProp.ValueKind == JsonValueKind.String &&
                                  string.Equals(previewModelProp.GetString(), "true", StringComparison.OrdinalIgnoreCase)));
                            HandleBundlePreviewFile(previewSource, previewMode, previewEntryPath, previewRequestId, wantModel: previewWantModel);
                        }
                        break;
                    case "BUNDLE_LOAD_TEXT_EDIT":
                        HandleBundleLoadTextEdit(root, SendMessageToWeb);
                        break;
                    case "BUNDLE_SAVE_TEXT_EDIT":
                        HandleBundleSaveTextEdit(root, SendMessageToWeb);
                        break;
                    case "BUNDLE_SOUND_PICK_SOURCE":
                        HandleBundleSoundPickSource(root);
                        break;
                    case "BUNDLE_SOUND_DECODED":
                        HandleBundleSoundDecoded(root);
                        break;
                    case "BUNDLE_SOUND_REPLACE":
                        HandleBundleSoundReplace(root);
                        break;
                    case "BUNDLE_SOUND_CANCEL":
                        _soundReplaceCancel?.Cancel();
                        break;
                    case "ANIM_STUDIO_SET_OPEN":
                    case "ANIM_STUDIO_CATALOG":
                    case "ANIM_STUDIO_LOAD_TARGET":
                    case "ANIM_STUDIO_PICK_TARGET_FILE":
                    case "ANIM_STUDIO_PICK_SOURCE":
                    case "ANIM_STUDIO_LOAD_FILE_SOURCE":
                    case "ANIM_STUDIO_LOAD_GAME_SOURCE":
                    case "ANIM_STUDIO_PREVIEW_TWEAK":
                    case "ANIM_STUDIO_APPLY":
                    case "ANIM_STUDIO_SAVE_PROJECT":
                    case "ANIM_STUDIO_LOAD_PROJECT":
                        HandleAnimationStudioMessage(type, root);
                        break;
                    case "OPEN_BUNDLE_PREVIEW_POPOUT":
                        HandleOpenBundlePreviewPopout(root);
                        break;
                    case "BUNDLE_LIST_GAME_BA2S":
                        HandleBundleListGameBa2s();
                        break;
                    case "BUNDLE_LIST_FOLDER":
                        if (TryGetString(root, "path", out var listFolderPath, required: true))
                            HandleBundleListFolder(listFolderPath);
                        break;
                    case "ESP_SCAN_CATALOG":
                    case "ESP_GET_CATALOG":
                    case "ESP_QUERY":
                    case "ESP_ENTRY":
                    case "ESP_MATCH_IDS":
                    case "ESP_PREVIEW_MESH":
                    case "ESP_BUILD":
                    case "ESP_LIST_INSTALLED":
                    case "ESP_UNINSTALL":
                    case "ESP_IMPORT_BA2":
                    case "ESP_SAVE_PROJECT":
                    case "ESP_LOAD_PROJECT":
                    case "ESP_LIST_PROJECTS":
                    case "ESP_PICK_IMPORT_BA2":
                        HandleEspMessages(type, root);
                        break;
                    case "RENAME_MOD": 
                        if (TryGetString(root, "currentName", out var oldN, required: true) &&
                            TryGetString(root, "newName", out var newN, required: true))
                        {
                            string renameDetails = TryGetString(root, "details", out var detailsValue) ? detailsValue : "";
                            HandleRenameMod(oldN, newN, renameDetails);
                        }
                        break;
                    case "SAVE_MOD_DETAILS":
                        if (TryGetString(root, "name", out var detailsName, required: true))
                        {
                            string modDetails = TryGetString(root, "details", out var detailsText) ? detailsText : "";
                            HandleSaveModDetails(detailsName, modDetails);
                        }
                        break;
                    case "READ_MOD_FILE":
                        if (TryGetString(root, "name", out var readModName, required: true) &&
                            TryGetString(root, "relativePath", out var readRelativePath, required: true))
                        {
                            HandleReadModFile(readModName, readRelativePath);
                        }
                        break;
                    case "WRITE_MOD_FILE":
                        if (TryGetString(root, "name", out var writeModName, required: true) &&
                            TryGetString(root, "relativePath", out var writeRelativePath, required: true) &&
                            TryGetString(root, "content", out var writeContent, required: true))
                        {
                            bool applyToIni = false;
                            if (root.TryGetProperty("applyToIni", out var applyToIniEl) &&
                                (applyToIniEl.ValueKind == JsonValueKind.True || applyToIniEl.ValueKind == JsonValueKind.False))
                            {
                                applyToIni = applyToIniEl.GetBoolean();
                            }
                            string writeEncoding = TryGetString(root, "encoding", out var writeEncodingText) ? writeEncodingText : "";
                            HandleWriteModFile(writeModName, writeRelativePath, writeContent, applyToIni, writeEncoding);
                        }
                        break;
                    case "ADD_FILES_TO_MOD":
                        if (TryGetString(root, "name", out var addFilesModName, required: true))
                        {
                            string addFilesMode = TryGetString(root, "mode", out var modeValue) ? modeValue : "archive";
                            HandleAddFilesToModPicker(addFilesModName, addFilesMode);
                        }
                        break;
                    case "LIST_MOD_CONTENTS":
                        if (TryGetString(root, "name", out var listContentsModName, required: true))
                            HandleListModContents(listContentsModName);
                        break;
                    case "SET_MOD_FILE_DROP_TARGET":
                        _modFileDropTarget = TryGetString(root, "name", out var dropTargetName) && !string.IsNullOrWhiteSpace(dropTargetName)
                            ? dropTargetName
                            : null;
                        break;
                    case "ADOPT_DATA_FILE":
                        if (TryGetString(root, "relativePath", out var adoptRelativePath, required: true) &&
                            TryGetString(root, "targetMod", out var adoptTargetMod, required: true))
                        {
                            HandleAdoptDataFile(adoptRelativePath, adoptTargetMod);
                        }
                        break;
                    case "GET_INI_CONTENT":
                        if (TryGetString(root, "iniType", out var iniType, required: true)) HandleGetIniContent(iniType);
                        break;
                    case "SAVE_INI_CONTENT":
                        if (TryGetString(root, "iniType", out var saveIniType, required: true) &&
                            TryGetString(root, "content", out var iniContent, required: true))
                        {
                            HandleSaveIniContent(saveIniType, iniContent);
                        }
                        break;
                    case "DELETE_BUNDLE_FILE":
                        try {
                            string bundleName = TryGetString(root, "name", out var rawBundleName) ? rawBundleName : "";
                            if (!string.IsNullOrEmpty(bundleName)) {
                                _modManager.DeleteBundleFile(bundleName);
                                SendStatusMessage("success", $"Deleted bundle file: {bundleName}", "delete_success", new object[] { bundleName });
                            }
                            SendDataToWeb(); 
                        } catch (Exception ex) {
                             LogError($"Delete Bundle Error: {ex.Message}");
                             SendStatusMessage("error", "Failed to delete bundle file.", "delete_failed");
                        }
                        break;
                    case "TRANSFER_CREATION":
                        HandleTransferCreation(
                            TryGetString(root, "name", out var transferCreationName) ? transferCreationName : "",
                            TryGetString(root, "target", out var transferCreationTarget) ? transferCreationTarget : "");
                        break;
                    case "COPY_MOD_TO_INSTALL":
                        HandleCopyModToInstall(
                            TryGetString(root, "name", out var copyModName) ? copyModName : "",
                            TryGetString(root, "target", out var copyModTarget) ? copyModTarget : "");
                        break;
                    case "OPEN_BUNDLE_FOLDER":
                        if (TryGetString(root, "name", out var openBundleName, required: true))
                            HandleOpenBundleFolder(openBundleName);
                        break;
                    case "OPEN_MOD_FOLDER":
                        if (TryGetString(root, "name", out var openModName, required: true))
                            HandleOpenModFolder(openModName);
                        break;
                    case "SHARE_BUNDLE":
                        if (TryGetString(root, "name", out var shareBundleName, required: true))
                            HandleShareBundle(shareBundleName);
                        break;
                    case "PROMOTE_BUNDLE_TO_MOD":
                        if (TryGetString(root, "name", out var promoteBundleName, required: true))
                            HandlePromoteBundleToMod(promoteBundleName);
                        break;
                    case "MOVE_MOD_TO_BUNDLES":
                        if (TryGetString(root, "name", out var moveToBundlesName, required: true))
                            HandleMoveModToBundles(moveToBundlesName);
                        break;
                    case "BUNDLE_PICK_REPLACEMENT":
                        if (TryGetString(root, "archive", out var replaceArchive, required: true) &&
                            TryGetString(root, "path", out var replaceEntryPath, required: true))
                        {
                            HandleBundlePickReplacement(replaceArchive, replaceEntryPath);
                        }
                        break;
                    case "BROWSE_FILE":
                        try {
                            string title = (root.TryGetProperty("title", out var tProp) && tProp.ValueKind == JsonValueKind.String) ? (tProp.GetString() ?? "Select File") : "Select File";
                            string filter = (root.TryGetProperty("filter", out var fProp) && fProp.ValueKind == JsonValueKind.String) ? (fProp.GetString() ?? "All files (*.*)|*.*") : "All files (*.*)|*.*";
                            string? initialDir = null;
                            if (root.TryGetProperty("initialDirectory", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                                initialDir = idProp.GetString();
                            SyncAppPaths();
                            if (string.IsNullOrWhiteSpace(initialDir) || !Directory.Exists(initialDir))
                                initialDir = Directory.Exists(AppPaths.DataPath) ? AppPaths.DataPath : null;
                            this.Invoke(() => {
                                using (var ofd = new OpenFileDialog { Title = title, Filter = filter, Multiselect = true }) {
                                    if (!string.IsNullOrWhiteSpace(initialDir))
                                        ofd.InitialDirectory = initialDir;
                                    if (ofd.ShowDialog() == DialogResult.OK) {
                                        SendMessageToWeb(JsonSerializer.Serialize(new {
                                            type = "FILE_SELECTED",
                                            files = ofd.FileNames
                                        }));
                                    }
                                }
                            });
                        } catch (Exception ex) {
                            LogError($"Browse File Error: {ex.Message}");
                        }
                        break;
                    case "IMPORT_FILES":
                        HandleAddOrImportFilesMessage(root, fallbackToPicker: false);
                        break;
                    
                    case "NEXUS_SEARCH":
                        if (_nexusManager != null) {
                            if (TryGetString(root, "query", out var query, required: true))
                            {
                                Task.Run(async () => {
                                    string res = await _nexusManager.SearchMods(query);
                                    SendMessageToWeb(JsonSerializer.Serialize(new { type = "NEXUS_SEARCH_RESULT", data = res }));
                                });
                            }
                        }
                        break;
                        
                    case "NEXUS_GET_FILES":
                        if (_nexusManager != null) {
                            if (TryGetInt64(root, "modId", out var modId))
                            {
                                Task.Run(async () => {
                                    string res = await _nexusManager.GetModFiles(modId);
                                    SendMessageToWeb(JsonSerializer.Serialize(new { type = "NEXUS_FILES_RESULT", modId = modId, data = res }));
                                });
                            }
                        }
                        break;

                    case "NEXUS_RESOLVE_MOD_LINK":
                        HandleNexusResolveModLink(root);
                        break;
                        
                    case "NEXUS_LOGIN":
                        HandleNexusLogin();
                        break;

                    case "NEXUS_LOGOUT":
                        HandleNexusLogout();
                        break;

                    case "NEXUS_IMPORT_COLLECTION":
                        if (_nexusManager != null)
                        {
                            string importUrl = "";
                            string importSlug = "";
                            int? importRevision = null;

                            if (TryGetString(root, "url", out var collectionUrl) &&
                                !string.IsNullOrWhiteSpace(collectionUrl))
                            {
                                importUrl = collectionUrl.Trim();
                            }

                            if (TryGetString(root, "slug", out var slugValue) &&
                                !string.IsNullOrWhiteSpace(slugValue))
                            {
                                importSlug = slugValue.Trim();
                            }

                            if (root.TryGetProperty("revision", out var revisionProp) &&
                                revisionProp.ValueKind == JsonValueKind.Number &&
                                revisionProp.TryGetInt32(out int revisionValue) &&
                                revisionValue > 0)
                            {
                                importRevision = revisionValue;
                            }

                            Task.Run(async () =>
                            {
                                if (!string.IsNullOrWhiteSpace(importUrl))
                                {
                                    if (NexusManager.TryParseNxmCollectionLink(importUrl, out importSlug, out importRevision) ||
                                        NexusManager.TryParseCollectionUrl(importUrl, out importSlug, out importRevision))
                                    {
                                        await HandleCollectionImportAsync(importSlug, importRevision);
                                        return;
                                    }

                                    this.Invoke(() => SendStatusMessage(
                                        "error",
                                        "Invalid Nexus collection URL.",
                                        "nexus_collection_invalid_url"));
                                    return;
                                }

                                if (!string.IsNullOrWhiteSpace(importSlug))
                                {
                                    await HandleCollectionImportAsync(importSlug, importRevision);
                                    return;
                                }

                                this.Invoke(() => SendStatusMessage(
                                    "error",
                                    "Provide a collection URL or slug.",
                                    "nexus_collection_missing_input"));
                            });
                        }
                        break;
                        
                    case "NEXUS_DOWNLOAD":
                        if (_nexusManager != null) {
                            if (TryGetInt64(root, "modId", out var modId) &&
                                TryGetInt64(root, "fileId", out var fileId))
                            {
                                string fileName = TryGetString(root, "fileName", out var nexusFileName) ? nexusFileName : "unknown_file";
                                string fileVersion = TryGetString(root, "fileVersion", out var nexusFileVer) ? nexusFileVer : "";
                                long? fileUploaded = null;
                                if (root.TryGetProperty("fileUploaded", out var upProp) && upProp.ValueKind == JsonValueKind.Number)
                                    fileUploaded = upProp.GetInt64();
                                string modName = TryGetString(root, "modName", out var nexusModName) ? nexusModName : "";
                                string author = TryGetString(root, "author", out var nexusAuthor) ? nexusAuthor : "";
                                string details = TryGetString(root, "details", out var nexusDetails) ? nexusDetails : "";
                                string category = TryGetString(root, "category", out var nexusCategory) ? nexusCategory : "";
                                _pendingNexusImport = BuildPendingNexusImport(
                                    modId,
                                    fileId,
                                    fileName,
                                    fileVersion,
                                    fileUploaded,
                                    modName,
                                    author,
                                    details,
                                    category);
                                Task.Run(async () => {
                                    if (string.IsNullOrWhiteSpace(modName))
                                    {
                                        var info = await _nexusManager.ResolveImportInfoAsync(modId, fileId);
                                        if (info != null)
                                        {
                                            this.Invoke(() =>
                                            {
                                                string replaceOriginalName = GetPendingReplaceOriginalName(_pendingNexusImport, info.ModId);
                                                _pendingNexusImport = BuildPendingNexusImport(
                                                    info.ModId,
                                                    info.FileId,
                                                    string.IsNullOrWhiteSpace(info.FileName) ? fileName : info.FileName,
                                                    string.IsNullOrWhiteSpace(info.FileVersion) ? fileVersion : info.FileVersion,
                                                    info.FileUploaded ?? fileUploaded,
                                                    info.ModName,
                                                    info.Author,
                                                    info.Details,
                                                    info.Category,
                                                    replaceOriginalName: replaceOriginalName);
                                            });
                                            await DownloadSingleModWithProgressAsync(
                                                modId,
                                                fileId,
                                                string.IsNullOrWhiteSpace(info.FileName) ? fileName : info.FileName);
                                            return;
                                        }
                                    }
                                    await DownloadSingleModWithProgressAsync(modId, fileId, fileName);
                                });
                            }
                        }
                        break;

                    case "CANCEL_NEXUS_DOWNLOAD":
                        CancelNexusDownload();
                        break;

                    case "CHECK_MOD_UPDATES":
                        HandleCheckModUpdates(root);
                        break;

                    case "INSTALL_APP_UPDATE":
                        HandleInstallAppUpdate();
                        break;

                    case "CANCEL_APP_UPDATE":
                        HandleCancelAppUpdate();
                        break;

                    case "OPEN_APP_UPDATE_PAGE":
                        HandleOpenAppUpdatePage();
                        break;

                    case "REPLAY_APP_UPDATE":
                        ReplayAppUpdateStatus();
                        break;

                    case "MOD_UPDATE_REPLACE_RESPONSE":
                        if (TryGetString(root, "originalName", out var replaceOrigResp, required: true))
                        {
                            bool confirmed = TryGetBool(root, "confirmed", out var replaceConfirmed) && replaceConfirmed;
                            var importedKeys = new List<string>();
                            if (root.TryGetProperty("importedKeys", out var importedKeysElem) &&
                                importedKeysElem.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var item in importedKeysElem.EnumerateArray())
                                {
                                    if (item.ValueKind == JsonValueKind.String)
                                    {
                                        string importedKey = item.GetString() ?? "";
                                        if (!string.IsNullOrWhiteSpace(importedKey)) importedKeys.Add(importedKey);
                                    }
                                }
                            }

                            if (confirmed && importedKeys.Count > 0)
                            {
                                bool? preserveDisabled = null;
                                if (_pendingUpdateReplaceDisabled.TryGetValue(replaceOrigResp, out var wasDisabled))
                                {
                                    preserveDisabled = wasDisabled;
                                    _pendingUpdateReplaceDisabled.Remove(replaceOrigResp);
                                }
                                CompleteModUpdateReplace(replaceOrigResp, importedKeys, fromBulkUpdate: false, preserveDisabledOverride: preserveDisabled);
                                RefreshConflictCount(false, sendDataUpdate: false);
                                SendDataToWeb();
                            }
                            else if (!confirmed)
                            {
                                _pendingUpdateReplaceDisabled.Remove(replaceOrigResp);
                                if (importedKeys.Count > 0)
                                {
                                    AddImportedKeysToActivePreset(importedKeys);
                                    PlaceImportedModsWithSetting(importedKeys);
                                }
                                SendStatusMessage(
                                    "info",
                                    $"Kept the previous version of {Path.GetFileName(replaceOrigResp)}.",
                                    "mod_update_remove_cancelled",
                                    new object[] { Path.GetFileName(replaceOrigResp) });
                                SendDataToWeb(deferHeavyWork: true);
                            }
                        }
                        break;

                    case "UPDATE_MOD_FROM_NEXUS":
                        if (_bulkUpdateInProgress || _bulkUpdatePreflightInProgress)
                        {
                            SendStatusMessage("warning", "Bulk update already in progress.", "bulk_update_in_progress");
                            break;
                        }
                        if (_nexusManager != null &&
                            TryGetString(root, "originalName", out var updateOrigName, required: true))
                        {
                            long updateModId = 0;
                            long updateFileId = 0;
                            string updateFileName = "mod_update";
                            if (TryGetInt64(root, "modId", out var uModId)) updateModId = uModId;
                            if (TryGetInt64(root, "fileId", out var uFileId)) updateFileId = uFileId;
                            if (TryGetString(root, "fileName", out var uFn)) updateFileName = uFn;
                            string uVer = TryGetString(root, "fileVersion", out var uVerVal) ? uVerVal : "";
                            long? uUploaded = null;
                            if (root.TryGetProperty("fileUploaded", out var uUp) && uUp.ValueKind == JsonValueKind.Number)
                                uUploaded = uUp.GetInt64();

                            if (updateModId <= 0 || updateFileId <= 0)
                            {
                                var meta = _modManager.GetMetadataForMod(updateOrigName);
                                if (meta != null)
                                {
                                    if (updateModId <= 0 && meta.NexusModId.HasValue) updateModId = meta.NexusModId.Value;
                                }
                                if (_modUpdateCache.TryGetValue(updateOrigName, out var cached) && cached.HasUpdate)
                                {
                                    if (updateFileId <= 0 && cached.LatestFileId.HasValue) updateFileId = cached.LatestFileId.Value;
                                    if (string.IsNullOrEmpty(updateFileName) && !string.IsNullOrEmpty(cached.LatestFileName))
                                        updateFileName = cached.LatestFileName;
                                    if (string.IsNullOrEmpty(uVer) && !string.IsNullOrEmpty(cached.LatestVersion))
                                        uVer = cached.LatestVersion;
                                    if (!uUploaded.HasValue && cached.LatestUploaded.HasValue)
                                        uUploaded = cached.LatestUploaded;
                                }
                            }

                            if (updateModId > 0 && updateFileId > 0)
                            {
                                string uModName = "";
                                string uAuthor = "";
                                string uDetails = "";
                                string uCategory = "";
                                var existingMeta = _modManager.GetMetadataForMod(updateOrigName);
                                if (existingMeta != null)
                                {
                                    if (!string.IsNullOrWhiteSpace(existingMeta.Name)) uModName = existingMeta.Name;
                                    if (!string.IsNullOrWhiteSpace(existingMeta.Author)) uAuthor = existingMeta.Author;
                                    if (!string.IsNullOrWhiteSpace(existingMeta.Details)) uDetails = existingMeta.Details;
                                    if (!string.IsNullOrWhiteSpace(existingMeta.Category)) uCategory = existingMeta.Category;
                                }

                                var pendingUpdate = BuildPendingNexusImport(
                                    updateModId,
                                    updateFileId,
                                    updateFileName,
                                    uVer,
                                    uUploaded,
                                    uModName,
                                    uAuthor,
                                    uDetails,
                                    uCategory,
                                    replaceOriginalName: updateOrigName);
                                RegisterPendingNexusImport(pendingUpdate, registerReplacement: true);
                                Task.Run(async () => {
                                    await DownloadSingleModWithProgressAsync(updateModId, updateFileId, updateFileName);
                                });
                            }
                            else
                            {
                                SendStatusMessage("error", "This mod is not linked to Nexus or no update file is available.", "mod_update_unavailable");
                            }
                        }
                        break;
                    case "BULK_UPDATE_MODS":
                        HandleBulkUpdateMods();
                        break;
                    case "LIST_BACKUPS":
                        HandleListBackups();
                        break;
                    case "PREVIEW_BACKUP":
                        HandlePreviewBackup(root);
                        break;
                    case "RESTORE_BACKUP":
                        HandleRestoreBackup(root);
                        break;
                    case "DELETE_BACKUP":
                        HandleDeleteBackup(root);
                        break;
                    case "DELETE_ALL_BACKUPS":
                        HandleDeleteAllBackups();
                        break;
                    case "CHECK_COLLECTION_REVISION":
                        HandleCheckCollectionRevision();
                        break;
                    case "APPLY_COLLECTION_REVISION":
                        HandleApplyCollectionRevision(root);
                        break;
                    default:
                        LogActivity($"[RCV] Unknown message type: '{type}'");
                        break;
                }
            }
            else
            {
                LogError("[RCV] Ignored non-object message or message without 'type'.");
            }
        } catch (Exception ex) { LogError($"Message parsing error: {ex}"); }
    }

    private void HandleNavigation(string section)
    {
        lastSection = section;
        if (string.Equals(section, "update", StringComparison.OrdinalIgnoreCase))
            ReplayAppUpdateStatus();
        else if (string.Equals(section, "bundle", StringComparison.OrdinalIgnoreCase))
            RefreshCreationsIfFilesChanged();
    }

    private void HandleDeploy(JsonElement root)
    {
        try {
            bool force = root.TryGetProperty("force", out var fProp) && fProp.GetBoolean();
            var modsArray = root.GetProperty("mods");
            var modsList = new List<string>();
            foreach (var m in modsArray.EnumerateArray()) modsList.Add(m.GetString() ?? "");
            LogActivity($"[DEPLOY_MODS] Parsed {modsList.Count} mods from message. Force={force}. Mods: [{string.Join(", ", modsList.Take(5))}]");
            HandleDeploy(modsList, force);
        } catch (Exception ex) { LogError($"Deploy Request Parse Failed: {ex.Message}"); }
    }

    private void HandleDeploy(List<string> mods, bool force)
    {
        Task.Run(() => {
            try {
                SyncAppPaths();
                LogActivity($"[DEPLOY] HandleDeploy called. ModCount={mods.Count}, Force={force}");

                ApplyDeployEnabledSet(mods);
                LogActivity($"[DEPLOY] Enabled set applied for {mods.Count} mod(s).");

                if (!force) {
                    var searchPaths = new List<string> { Path.Combine(gamePath, "Data") };
                    var enabledModPaths = _modManager.GetEnabledModPaths();
                    
                    LogActivity($"[UI] Pre-deploy conflict check for {enabledModPaths.Count} mods.");
                    var conflicts = _conflictManager.DetectConflicts(enabledModPaths, searchPaths);
                    var realConflicts = conflicts?.Where(c =>
                        !string.Equals(c.Status, "identical", StringComparison.OrdinalIgnoreCase)).ToList()
                        ?? new List<ConflictManager.Conflict>();

                    if (realConflicts.Count > 0) {
                        LogActivity($"[UI] Conflicts detected before deploy. Showing modal. requestedMods count={mods.Count}");
                        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
                        string json = JsonSerializer.Serialize(new { 
                            type = "conflicts_found", 
                            conflicts = conflicts,
                            identicalDuplicates = conflicts?.Count(c => string.Equals(c.Status, "identical", StringComparison.OrdinalIgnoreCase)) ?? 0,
                            requestedMods = mods,
                            isFromDeploy = true
                        }, options);
                        LogActivity($"[DEPLOY] conflicts_found JSON length={json.Length}");
                        SendMessageToWeb(json);
                        return;
                    }
                }

                if (virtualModMode)
                {
                    LogActivity("[DEPLOY] Virtual Mod Mode active: performing staging-only deployment.");
                    _modManager.UpdateModOrder(mods, true);
                    this.Invoke(() => SendStatusMessage(
                        "info",
                        "Virtual Mod Mode is enabled. Deployment is staged now. Mods are applied only when you launch the game from F76 Manager, then cleaned after exit.",
                        "virtual_mod_mode_deploy_staged"
                    ));
                    SendDataToWeb();
                    return;
                }

                LogActivity($"[DEPLOY] Proceeding with UpdateModOrder for {mods.Count} mods.");
                _modManager.UpdateModOrder(mods, true);
                LogActivity($"[DEPLOY] UpdateModOrder completed. Sending success message with count={mods.Count}.");
                if (mods.Count == 0)
                {
                    this.Invoke(() => SendStatusMessage(
                        "warning",
                        "Deployed an empty loadout (no mods in the active preset).",
                        "deploy_empty_preset"));
                }
                else
                {
                    int modCount = mods.Count(m => !IsConfigListKey(NormalizePresetModKey(m)) && !IsCoreIniHealthKey(m));
                    this.Invoke(() => SendStatusMessage("success", $"Successfully deployed {modCount} mod{(modCount == 1 ? "" : "s")}!", "deploy_success", new object[] { modCount }));
                }
                SendDataToWeb();
            } catch (Exception ex) {
                LogError($"[DEPLOY] HandleDeploy exception: {ex}");
                this.Invoke(() => SendStatusMessage("error", $"Deployment failed: {ex.Message}", "deploy_failed", new object[] { ex.Message }));
            }
        });
    }

    private void ApplyDeployEnabledSet(List<string> deployMods)
    {
        var want = (deployMods ?? new List<string>())
            .Select(NormalizePresetModKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var presetMembers = GetActivePresetMemberKeys();

        foreach (dynamic m in _modManager.GetModsList().ToList())
        {
            string original = (string)m.originalName;
            if (string.IsNullOrWhiteSpace(original)) continue;
            if (IsStringModFileName(Path.GetFileName(original.Replace('\\', '/')))) continue;
            if (IsConfigListKey(NormalizePresetModKey(original))) continue;
            string key = NormalizePresetModKey(original);
            bool currentlyEnabled = string.Equals((string)m.status, "enabled", StringComparison.OrdinalIgnoreCase);
            bool shouldEnable = want.Contains(key);
            if (currentlyEnabled == shouldEnable) continue;
            if (!shouldEnable && IsUnlistedGameRootInjector(key, presetMembers)) continue;
            if (!_modManager.ToggleModEnabled(original, shouldEnable, out string? err) &&
                !string.IsNullOrWhiteSpace(err))
            {
                LogActivity($"[DEPLOY] Toggle '{original}' → {shouldEnable} failed: {err}");
            }
        }

        ReconcileActiveProfileEnabledMods();
    }

    private void HandleDeployAll(JsonElement root)
    {
        try {
            bool forceDeploy = root.TryGetProperty("force", out var fElem) && fElem.GetBoolean();
            bool presetScoped = !root.TryGetProperty("presetScoped", out var psElem)
                || psElem.ValueKind != JsonValueKind.False;
            List<string> enabledMods = new List<string>();

            if (root.TryGetProperty("mods", out var mElem) && mElem.ValueKind == JsonValueKind.Array) {
                enabledMods = mElem.EnumerateArray()
                    .Select(m => m.GetString() ?? "")
                    .Where(m => !string.IsNullOrWhiteSpace(m))
                    .ToList();
            }

            enabledMods = FilterDeployListToActivePreset(enabledMods, presetScoped);
            LogActivity($"[DEPLOY_ALL] Active preset '{activeModPreset}': deploying {enabledMods.Count} mod(s).");

            HandleDeploy(enabledMods, forceDeploy);
        } catch (Exception ex) {
            LogError($"DEPLOY_ALL Case Error: {ex.Message}");
            SendStatusMessage("error", $"Failed to start deployment: {ex.Message}", "deploy_failed", new object[] { ex.Message });
        }
    }

    private List<string> FilterDeployListToActivePreset(List<string> clientMods, bool presetScoped)
    {
        var resolved = ResolveActivePresetDeployList();
        if (!presetScoped)
            return clientMods?.Count > 0 ? clientMods : resolved;

        EnsureModPresetsInitialized();
        var presets = LoadModPresetsDictionary();
        string name = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;
        if (!presets.TryGetValue(name, out var preset) || preset == null)
            return new List<string>();

        var members = (preset.Mods ?? new List<string>())
            .Select(NormalizePresetModKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (members.Count == 0)
        {
            LogActivity($"[DEPLOY_ALL] Active preset '{name}' has empty membership; deploying nothing.");
            return new List<string>();
        }

        if (clientMods == null || clientMods.Count == 0)
            return resolved;

        return clientMods
            .Where(m => members.Contains(NormalizePresetModKey(m)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private HashSet<string> GetActivePresetMemberKeys()
    {
        EnsureModPresetsInitialized();
        var presets = LoadModPresetsDictionary();
        string name = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;
        if (!presets.TryGetValue(name, out var preset) || preset == null)
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return (preset.Mods ?? new List<string>())
            .Select(NormalizePresetModKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // dxgi.dll / d3d11.dll in the game folder are often installed by other tools (ReShade, overlays),
    // so presets only disable them when the preset actually lists them.
    private static bool IsUnlistedGameRootInjector(string key, HashSet<string> presetMembers)
    {
        if (!key.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase)) return false;
        string fileName = Path.GetFileName(key);
        if (!ModManager.IsGameRootInjectorName(fileName)) return false;
        return !presetMembers.Contains(key) && !presetMembers.Contains(fileName);
    }

    private static string NormalizePresetModKey(string? name)
    {
        string n = (name ?? "").Replace("\\", "/").Trim();
        if (n.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
            n = n.Substring("Disabled/".Length);
        return n;
    }

    private List<string> ResolveActivePresetDeployList()
    {
        try
        {
            EnsureModPresetsInitialized();
            var presets = LoadModPresetsDictionary();
            string name = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;
            if (!presets.TryGetValue(name, out var preset) || preset == null)
            {
                LogActivity($"[DEPLOY_ALL] Unknown active preset '{name}'; deploying nothing.");
                return new List<string>();
            }

            var members = (preset.Mods ?? new List<string>())
                .Select(NormalizePresetModKey)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (members.Count == 0)
            {
                LogActivity($"[DEPLOY_ALL] Active preset '{name}' has empty membership; deploying nothing.");
                return new List<string>();
            }

            var enabledSnap = (preset.Enabled ?? new List<string>())
                .Select(NormalizePresetModKey)
                .Where(s => !string.IsNullOrWhiteSpace(s) && members.Contains(s))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var liveEnabled = new List<string>();
            foreach (dynamic m in _modManager.GetModsList())
            {
                string original = (string)m.originalName;
                if (string.IsNullOrWhiteSpace(original)) continue;
                if (!string.Equals((string)m.status, "enabled", StringComparison.OrdinalIgnoreCase)) continue;
                string key = NormalizePresetModKey(original);
                if (!members.Contains(key)) continue;
                liveEnabled.Add(original);
            }

            if (liveEnabled.Count > 0)
                return liveEnabled;

            var byKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (dynamic m in _modManager.GetModsList())
            {
                string original = (string)m.originalName;
                if (string.IsNullOrWhiteSpace(original)) continue;
                string key = NormalizePresetModKey(original);
                if (members.Contains(key))
                    byKey[key] = original;
            }

            return enabledSnap
                .Select(k => byKey.TryGetValue(k, out var orig) ? orig : k)
                .ToList();
        }
        catch (Exception ex)
        {
            LogError($"[DEPLOY_ALL] ResolveActivePresetDeployList failed: {ex.Message}");
            return new List<string>();
        }
    }

    private async Task HandleLaunchGame()
    {
        try {
            bool preparedManagedRuntime = false;

            if (virtualModMode)
            {
                int staleCleanup = _modManager.CleanupManagedArtifacts();
                LogActivity($"[LAUNCH] Managed stale cleanup completed. Entries processed: {staleCleanup}");
                int hydrated = _modManager.EnsureManagedStagingHydrated();
                LogActivity($"[LAUNCH] Managed staging hydration copied {hydrated} files.");
                int moved = _modManager.MoveLiveModsIntoStaging();
                LogActivity($"[LAUNCH] Self-heal moved {moved} leftover live file(s) into staging.");
                _modManager.ClearLiveLoadState();
                RepairUnsafeArchiveNames();

                var enabledMods = _modManager.GetModsList()
                    .Where(m => (string)((dynamic)m).status == "enabled")
                    .Select(m => (string)((dynamic)m).originalName)
                    .ToList();

                _modManager.PrepareManagedRuntimeState(enabledMods);
                preparedManagedRuntime = true;
                SendStatusMessage("info", "Managed mode runtime state prepared. Cleanup will run after confirmed game exit.");
            }

            if (!virtualModMode)
            {
                RepairUnsafeArchiveNames();
                try
                {
                    var (inSync, _, detail) = _modManager.GetDeploySyncStatus();
                    if (!inSync)
                    {
                        LogActivity($"[LAUNCH] Shared archive list out of sync for {_platformManager.GetGameLabel()}; redeploying. Detail: {detail}");
                        _modManager.RedeployDirect();
                    }
                }
                catch (Exception syncEx)
                {
                    LogActivity($"[LAUNCH] Pre-launch deploy sync skipped: {syncEx.Message}");
                }
            }

            try { _configManager.EnsureCustomFovStable(); }
            catch (Exception fovEx) { LogActivity($"[FOV] Launch Camera align skipped: {fovEx.Message}"); }

            string exeName = _platformManager.GetGameExeName();
            string fullPath = Path.Combine(gamePath, exeName);
            bool launched = false;
            bool launchPtsViaSteam = _platformManager.CurrentPlatform == GamePlatform.Steam && _platformManager.IsPts;
            string platformLabel = _platformManager.GetGameLabel();

            if (launchPtsViaSteam)
            {
                int? ptsState = _platformManager.GetPtsManifestState();
                if (ptsState.HasValue && ptsState.Value != 4)
                {
                    SendStatusMessage("info",
                        "Steam is updating the PTS first; it will start when the update finishes.",
                        "pts_updating_first");
                }

                SendStatusMessage("info", $"Launching Fallout 76 through {platformLabel}...", "launching_game_via_platform", new object[] { platformLabel });
                try
                {
                    Process.Start(new ProcessStartInfo($"steam://rungameid/{PlatformManager.SteamPtsAppId}") { UseShellExecute = true });
                    launched = true;
                    LogActivity($"[LAUNCH] PTS via steam://rungameid/{PlatformManager.SteamPtsAppId}");
                }
                catch (Exception steamEx)
                {
                    LogActivity($"[LAUNCH] steam URL launch failed, falling back to exe: {steamEx.Message}");
                    if (File.Exists(fullPath))
                    {
                        Process.Start(new ProcessStartInfo(fullPath) { WorkingDirectory = gamePath });
                        launched = true;
                    }
                }
            }
            else if (File.Exists(fullPath)) {
                SendStatusMessage("info", $"Launching Fallout 76 through {platformLabel}...", "launching_game_via_platform", new object[] { platformLabel });

                Process.Start(new ProcessStartInfo(fullPath) { WorkingDirectory = gamePath });
                launched = true;
            }

            if (launched) {
                lastGameLaunch = DateTime.Now.ToString("g");
                SendDataToWeb();

                Task.Run(async () =>
                {
                    try
                    {
                        DateTime launchUtc = DateTime.UtcNow;
                        bool gameDetected = await WaitForGameProcessStart(TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(1));

                        if (gameDetected)
                        {
                            DateTime detectedAt = DateTime.UtcNow;
                            string detectedExe = TryGetRunningGameExePath();
                            LogActivity($"[LAUNCH] Game process detected at {detectedAt:O}" +
                                (string.IsNullOrWhiteSpace(detectedExe) ? "" : $" path={detectedExe}"));
                            bool ptsWrongGame = _platformManager.IsPts
                                && !string.IsNullOrWhiteSpace(detectedExe)
                                && !string.IsNullOrWhiteSpace(ptsGamePath)
                                && !IsPathUnderFolder(detectedExe, ptsGamePath);
                            this.Invoke(() =>
                            {
                                if (ptsWrongGame)
                                {
                                    SendStatusMessage("warning",
                                        "Steam started the Live game instead of the PTS.",
                                        "pts_launched_wrong_game");
                                }
                                else
                                {
                                    SendStatusMessage("success", "Game launched successfully!", "game_launched");
                                }
                            });
                        }
                        else
                        {
                            LogActivity("[LAUNCH] Game process was not detected within start timeout.");
                        }

                        if (preparedManagedRuntime)
                        {
                            if (gameDetected)
                            {
                                bool stableExit = await WaitForGameProcessStableExit(
                                    minimumRuntimeFromLaunch: TimeSpan.FromSeconds(20),
                                    absenceGraceWindow: TimeSpan.FromSeconds(5),
                                    pollInterval: TimeSpan.FromMilliseconds(500),
                                    maxWaitAfterDetect: TimeSpan.FromHours(8),
                                    launchUtc: launchUtc
                                );

                                if (stableExit)
                                {
                                    RunManagedCleanup("stable game exit detected");
                                }
                                else
                                {
                                    LogActivity("[LAUNCH] Stable exit not confirmed within max wait window. Cleanup deferred.");
                                }
                            }
                            else
                            {
                                LogActivity("[LAUNCH] Managed runtime kept because process detection timed out without hard failure.");
                                this.Invoke(() =>
                                {
                                    SendStatusMessage("warning", "Managed mode launch detection timed out; cleanup was deferred to avoid premature removal.");
                                });
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogError($"[LAUNCH] Managed launch watcher failed: {ex.Message}");
                        if (preparedManagedRuntime)
                        {
                            RunManagedCleanup("watcher exception recovery");
                        }
                    }
                });
            } else {
                if (preparedManagedRuntime)
                {
                    RunManagedCleanup("executable not found");
                }
                SendStatusMessage("error", "Game executable not found. Please check your path in Settings.", "game_exe_not_found");
            }
        } catch (Exception ex) {
            LogError($"Launch Error: {ex.Message}");
            if (virtualModMode)
            {
                RunManagedCleanup("launch exception");
            }
        }
        await Task.CompletedTask;
    }

    private static string TryGetRunningGameExePath()
    {
        try
        {
            foreach (var proc in Process.GetProcessesByName("Fallout76"))
            {
                try
                {
                    string path = proc.MainModule?.FileName ?? "";
                    if (!string.IsNullOrWhiteSpace(path))
                        return path;
                }
                catch
                {
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
        }
        return "";
    }

    private static bool IsPathUnderFolder(string filePath, string folder)
    {
        try
        {
            string fullFile = Path.GetFullPath(filePath);
            string fullFolder = Path.GetFullPath(folder)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            return fullFile.StartsWith(fullFolder, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private async Task<bool> WaitForGameProcessStart(TimeSpan timeout, TimeSpan pollInterval)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (IsGameRunning()) return true;
            await Task.Delay(pollInterval);
        }
        return false;
    }

    private async Task<bool> WaitForGameProcessStableExit(
        TimeSpan minimumRuntimeFromLaunch,
        TimeSpan absenceGraceWindow,
        TimeSpan pollInterval,
        TimeSpan maxWaitAfterDetect,
        DateTime launchUtc)
    {
        DateTime detectWaitDeadline = DateTime.UtcNow + maxWaitAfterDetect;
        DateTime? firstAbsentAt = null;
        bool graceLogged = false;

        while (DateTime.UtcNow < detectWaitDeadline)
        {
            bool running = IsGameRunning();
            DateTime now = DateTime.UtcNow;

            if (running)
            {
                if (firstAbsentAt.HasValue)
                {
                    LogActivity("[LAUNCH] Game process resumed during exit grace period. Resetting grace timer.");
                }
                firstAbsentAt = null;
                graceLogged = false;
                await WaitForAnyGameProcessExit(TimeSpan.FromSeconds(30));
                continue;
            }

            if (!firstAbsentAt.HasValue)
            {
                firstAbsentAt = now;
                LogActivity($"[LAUNCH] Game process became absent at {now:O}. Starting {absenceGraceWindow.TotalSeconds:0}s grace window.");
            }

            if (!graceLogged)
            {
                TimeSpan runtime = now - launchUtc;
                if (runtime < minimumRuntimeFromLaunch)
                {
                    LogActivity($"[LAUNCH] Exit seen before minimum runtime ({minimumRuntimeFromLaunch.TotalSeconds:0}s). Waiting for stability.");
                }
                graceLogged = true;
            }

            bool absenceStable = (now - firstAbsentAt.Value) >= absenceGraceWindow;
            bool minimumRuntimeMet = (now - launchUtc) >= minimumRuntimeFromLaunch;
            if (absenceStable && minimumRuntimeMet)
            {
                LogActivity("[LAUNCH] Stable game exit confirmed.");
                return true;
            }

            await Task.Delay(pollInterval);
        }

        return false;
    }

    private async Task WaitForAnyGameProcessExit(TimeSpan fallback)
    {
        string exeName = _platformManager.GetGameExeName().Replace(".exe", "");
        Process[] procs = Array.Empty<Process>();
        try
        {
            procs = Process.GetProcessesByName(exeName);
            if (procs.Length == 0) return;

            var waits = new List<Task>();
            foreach (var p in procs)
            {
                try { waits.Add(p.WaitForExitAsync()); }
                catch { }
            }
            waits.Add(Task.Delay(fallback));
            await Task.WhenAny(waits);
        }
        catch
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        finally
        {
            foreach (var p in procs)
            {
                try { p.Dispose(); } catch { }
            }
        }
    }

    private void RunManagedCleanup(string reason)
    {
        int cleaned = _modManager.CleanupManagedArtifacts();
        LogActivity($"[LAUNCH] Managed cleanup triggered ({reason}). Entries processed: {cleaned}");
        this.Invoke(() =>
        {
            SendStatusMessage("info", $"Managed mode cleanup complete ({reason}). Restored/removed {cleaned} runtime artifacts.");
        });
    }

    private async Task HandleApplyChanges()
    {
        SendStatusMessage("success", "Changes applied successfully.", "changes_applied");
        await Task.CompletedTask;
    }

    private void HandleTestConfig()
    {
        SyncAppPaths();
        LogActivity("[CONFIG-TEST] Running configuration check...");

        if (string.IsNullOrWhiteSpace(gamePath))
        {
            LogActivity("[CONFIG-TEST] Failed: game path is empty.");
            SendStatusMessage("error", "Game path is not set. Choose your Fallout 76 folder in Settings.", "config_test_game_path_empty");
            return;
        }

        if (!Directory.Exists(gamePath))
        {
            LogActivity($"[CONFIG-TEST] Failed: game path does not exist: {gamePath}");
            SendStatusMessage("error", "Game folder not found.", "config_test_game_path_missing", new object[] { gamePath });
            return;
        }

        string dataDir = Path.Combine(gamePath, "Data");
        if (!Directory.Exists(dataDir))
        {
            LogActivity("[CONFIG-TEST] Failed: Data folder missing under game path.");
            SendStatusMessage("error", "Game Data folder not found.", "config_test_data_missing", new object[] { gamePath });
            return;
        }

        string exeName = _platformManager.GetGameExeName();
        string exeFull = Path.Combine(gamePath, exeName);
        if (!File.Exists(exeFull))
        {
            LogActivity($"[CONFIG-TEST] Failed: executable not found: {exeFull}");
            SendStatusMessage("error", "Game executable not found. Please check your path in Settings.", "game_exe_not_found");
            return;
        }

        bool hasOptionalIssues = false;

        if (string.IsNullOrWhiteSpace(documentsPath))
        {
            hasOptionalIssues = true;
            LogActivity("[CONFIG-TEST] Warning: documents (INI) path is empty.");
        }
        else if (!Directory.Exists(documentsPath))
        {
            hasOptionalIssues = true;
            LogActivity($"[CONFIG-TEST] Warning: documents folder does not exist: {documentsPath}");
        }
        else
        {
            string iniPrefix = _platformManager.GetIniPrefix();
            string customIni = Path.Combine(documentsPath, $"{iniPrefix}Custom.ini");
            if (!File.Exists(customIni))
                LogActivity($"[CONFIG-TEST] Note: {iniPrefix}Custom.ini not found (normal before the first game run).");
        }

        if (!string.IsNullOrWhiteSpace(localAppDataPath) && !Directory.Exists(localAppDataPath))
        {
            hasOptionalIssues = true;
            LogActivity($"[CONFIG-TEST] Warning: Local AppData folder does not exist: {localAppDataPath}");
        }

        if (!nexusLoggedIn)
            LogActivity("[CONFIG-TEST] Note: Nexus sign-in not active (optional; use Mod Manager Download / NXM links).");

        string s7 = sevenZipPath.Trim();
        if (!string.IsNullOrEmpty(s7) && !File.Exists(s7))
        {
            hasOptionalIssues = true;
            LogActivity($"[CONFIG-TEST] Warning: 7-Zip path invalid: {s7}");
        }

        string rar = rarExtractorPath.Trim();
        if (!string.IsNullOrEmpty(rar) && !File.Exists(rar))
        {
            hasOptionalIssues = true;
            LogActivity($"[CONFIG-TEST] Warning: RAR extractor path invalid: {rar}");
        }

        if (hasOptionalIssues)
        {
            SendStatusMessage("warning",
                "Game install looks valid, but some optional paths or tools need attention. See the activity log for details.",
                "config_test_success_with_warnings");
        }
        else
        {
            SendStatusMessage("success", "Configuration test successful.", "config_test_success");
        }

        LogActivity("[CONFIG-TEST] Check complete.");
    }

    private async Task HandleUpdateSetting(string key, JsonElement value)
    {
        ApplyIndividualSettingObject(key, value);
        SaveSettings();
        SendStatusMessage("success", "Settings saved successfully.", "settings_saved");
        SendDataToWeb();
        await Task.CompletedTask;
    }

    private void MirrorTweakBatchToOtherPlatform(JsonElement settings)
    {
        var current = _platformManager.CurrentPlatform;
        var other = current == GamePlatform.Steam ? GamePlatform.Xbox : GamePlatform.Steam;
        string otherDocs = ResolvePlatformModLocation(other).docs;
        if (string.IsNullOrWhiteSpace(otherDocs) || !Directory.Exists(otherDocs))
        {
            LogActivity($"[SYNC] Skipped mirroring tweaks to {other}: Documents folder not found ({otherDocs}).");
            return;
        }

        var props = settings.EnumerateObject()
            .Where(p => IsTweakSettingKey(p.Name)
                && !p.Name.Equals("activeTweaksPreset", StringComparison.OrdinalIgnoreCase)
                && !p.Name.StartsWith("steam", StringComparison.OrdinalIgnoreCase)
                && !p.Name.StartsWith("xbox", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (props.Count == 0) return;

        RunWithPlatformIniContext(other, otherDocs, () =>
        {
            foreach (var prop in props)
                ApplyIndividualSettingObject(prop.Name, prop.Value, writeIni: true);
        });
        LogActivity($"[SYNC] Mirrored {props.Count} tweak(s) to {other}.");
    }

    private void RunWithPlatformIniContext(GamePlatform platform, string docs, Action action)
    {
        var prevPlatform = _platformManager.CurrentPlatform;
        bool prevPts = _platformManager.IsPts;
        string prevDocs = documentsPath;
        string prevAppDocs = AppPaths.DocumentsPath;
        bool prevAppIsXbox = AppPaths.IsXbox;
        bool prevAppIsPts = AppPaths.IsPts;
        try
        {
            _platformManager.SetPlatform(platform);
            documentsPath = docs;
            AppPaths.DocumentsPath = docs;
            AppPaths.SetPlatform(platform == GamePlatform.Xbox);
            action();
        }
        finally
        {
            _platformManager.SetPlatform(prevPlatform);
            _platformManager.SetPts(prevPts);
            documentsPath = prevDocs;
            AppPaths.DocumentsPath = prevAppDocs;
            AppPaths.SetPlatform(prevAppIsXbox, prevAppIsPts);
        }
    }

    private static int NormalizeConfigEditorFontSize(JsonElement val, int fallback)
    {
        int size;
        if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var n)) size = n;
        else if (val.ValueKind == JsonValueKind.Number && val.TryGetDouble(out var d)) size = (int)Math.Round(d);
        else if (val.ValueKind == JsonValueKind.String && int.TryParse(val.GetString(), out var s)) size = s;
        else return fallback;
        return Math.Clamp(size, 9, 28);
    }

    private static string NormalizeConfigEditorFontFamily(JsonElement val, string fallback)
    {
        if (val.ValueKind != JsonValueKind.String) return fallback;
        string id = (val.GetString() ?? "").Trim().ToLowerInvariant();
        return Array.IndexOf(ConfigEditorFontFamilies, id) >= 0 ? id : "default";
    }

    private void HandleSaveConfigEditorFont(JsonElement root)
    {
        if (root.TryGetProperty("fontSize", out var fs))
            configEditorFontSize = NormalizeConfigEditorFontSize(fs, configEditorFontSize);
        if (root.TryGetProperty("fontFamily", out var ff))
            configEditorFontFamily = NormalizeConfigEditorFontFamily(ff, configEditorFontFamily);
        SaveSettings();
        PostToPreviewPopout(BuildConfigEditorFontChangedJson());
    }

    private string BuildConfigEditorFontChangedJson() => JsonSerializer.Serialize(new
    {
        type = "CONFIG_EDITOR_FONT_CHANGED",
        fontSize = configEditorFontSize,
        fontFamily = configEditorFontFamily
    });

    private async Task HandleUpdateSettingsBatch(JsonElement settings, string presetName)
    {
        if (!string.IsNullOrEmpty(presetName)) activeTweaksPreset = presetName;
        foreach (var prop in settings.EnumerateObject()) {
            ApplyIndividualSettingObject(prop.Name, prop.Value, writeIni: true);
        }
        if (syncPlatforms) MirrorTweakBatchToOtherPlatform(settings);
        SaveSettings();
        SendDataToWeb();
        if (!string.IsNullOrEmpty(presetName)) {
             SendStatusMessage("success", "Presets applied successfully.", "applied_preset_banner", new object[] { presetName });
        } else {
             SendStatusMessage("success", "Settings saved successfully.", "tweak_saved_msg");
        }
        await Task.CompletedTask;
    }

    private void HandleSaveManagerSettings(JsonElement settings)
    {
        try {
            bool previousVirtualMode = virtualModMode;

            string previousGamePath = gamePath;
            string previousDocsPath = documentsPath;
            string previousLocalPath = localAppDataPath;
            string previousStringsPath = stringsPath;

            // Settings lists Live and PTS side by side. The active one goes through the normal path
            // change below; for the other one only the saved folders change.
            bool ptsActive = ActivePresetSlotIsPts;
            bool foldersUsable = true;

            bool hasIncomingDocs = settings.TryGetProperty("documentsPath", out var dp);
            string incomingDocs = hasIncomingDocs ? (dp.GetString() ?? documentsPath) : documentsPath;
            bool docsExplicitlyChanged = hasIncomingDocs && !string.Equals(incomingDocs.Trim(), previousDocsPath.Trim(), StringComparison.OrdinalIgnoreCase);

            bool hasIncomingLocal = settings.TryGetProperty("localAppDataPath", out var lap);
            string incomingLocal = hasIncomingLocal ? (lap.GetString() ?? localAppDataPath) : localAppDataPath;
            bool localExplicitlyChanged = hasIncomingLocal && !string.Equals(incomingLocal.Trim(), previousLocalPath.Trim(), StringComparison.OrdinalIgnoreCase);

            bool hasIncomingStrings = settings.TryGetProperty(ptsActive ? "ptsStringsPath" : "stringsPath", out var sp);
            string incomingStrings = hasIncomingStrings ? (sp.GetString() ?? stringsPath) : stringsPath;
            bool stringsExplicitlyChanged = hasIncomingStrings && !string.Equals(incomingStrings.Trim(), previousStringsPath.Trim(), StringComparison.OrdinalIgnoreCase);

            bool gamePathChanged = false;
            if (settings.TryGetProperty(ptsActive ? "ptsGamePath" : "gamePath", out var gp)) {
                string nextGamePath = gp.GetString() ?? gamePath;
                if (ptsActive) {
                    if (string.IsNullOrWhiteSpace(nextGamePath)) nextGamePath = _platformManager.GetDefaultPtsGamePath();
                    if (!IsUsableSteamFolder(nextGamePath.Trim())) {
                        foldersUsable = false;
                        nextGamePath = gamePath;
                    }
                }
                gamePathChanged = !string.Equals(nextGamePath.Trim(), previousGamePath.Trim(), StringComparison.OrdinalIgnoreCase);
                ApplyUserSelectedGamePath(
                    nextGamePath,
                    docsExplicitlyChanged,
                    localExplicitlyChanged,
                    stringsExplicitlyChanged);
            }
            if (hasIncomingDocs && (docsExplicitlyChanged || !gamePathChanged)) {
                documentsPath = incomingDocs;
                if (_platformManager.CurrentPlatform == GamePlatform.Steam) steamDocsPath = documentsPath;
                else xboxDocsPath = documentsPath;
            }
            if (hasIncomingLocal && (localExplicitlyChanged || !gamePathChanged)) {
                localAppDataPath = incomingLocal;
                if (_platformManager.CurrentPlatform == GamePlatform.Steam) steamLocalPath = localAppDataPath;
                else xboxLocalPath = localAppDataPath;
            }
            if (hasIncomingStrings && (stringsExplicitlyChanged || !gamePathChanged)) {
                stringsPath = incomingStrings;
                if (_platformManager.CurrentPlatform == GamePlatform.Steam && _platformManager.IsPts) ptsStringsPath = stringsPath;
                else if (_platformManager.CurrentPlatform == GamePlatform.Steam) steamStringsPath = stringsPath;
                else xboxStringsPath = stringsPath;
            }

            string? otherGame = settings.TryGetProperty(ptsActive ? "gamePath" : "ptsGamePath", out var ogp) ? ogp.GetString() : null;
            string? otherStrings = settings.TryGetProperty(ptsActive ? "stringsPath" : "ptsStringsPath", out var osp) ? osp.GetString() : null;
            if (otherGame != null || otherStrings != null)
                foldersUsable &= SetInactiveSteamBranchFolders(!ptsActive, otherGame, otherStrings);

            if (settings.TryGetProperty("minimizeToTray", out var mt)) minimizeToTray = mt.GetBoolean();
            if (settings.TryGetProperty("uiAnimations", out var ua)) uiAnimations = ua.GetBoolean();
            if (settings.TryGetProperty("hideKofi", out var hk)) hideKofi = hk.GetBoolean();
            if (settings.TryGetProperty("logsPopoutReopenOnLaunch", out var lpr)) logsPopoutReopenOnLaunch = lpr.GetBoolean();
            if (settings.TryGetProperty("logsPopoutKeepOpen", out var lpk)) logsPopoutKeepOpen = lpk.GetBoolean();
            if (settings.TryGetProperty("platformBadgeGlow", out var pbg)) platformBadgeGlow = pbg.GetBoolean();
            if (settings.TryGetProperty("syncPlatforms", out var spr)) syncPlatforms = spr.GetBoolean();
            if (settings.TryGetProperty("autoForceDeploy", out var afd)) autoForceDeploy = afd.GetBoolean();
            if (settings.TryGetProperty("ignoreArchiveIniFiles", out var iaif)) ignoreArchiveIniFiles = iaif.GetBoolean();
            if (settings.TryGetProperty("virtualModMode", out var vmm)) virtualModMode = vmm.GetBoolean();
            else if (settings.TryGetProperty("managedVanillaMode", out var mvm)) virtualModMode = mvm.GetBoolean();
            if (settings.TryGetProperty("configEditorSpellCheck", out var cesc)) configEditorSpellCheck = cesc.GetBoolean();
            if (settings.TryGetProperty("configEditorKeepOpen", out var ceko)) configEditorKeepOpen = ceko.GetBoolean();
            if (settings.TryGetProperty("configEditorFontSize", out var cefs)) configEditorFontSize = NormalizeConfigEditorFontSize(cefs, configEditorFontSize);
            if (settings.TryGetProperty("configEditorFontFamily", out var ceff)) configEditorFontFamily = NormalizeConfigEditorFontFamily(ceff, configEditorFontFamily);
            if (settings.TryGetProperty("confirmBeforeDeleteMod", out var cbddm)) confirmBeforeDeleteMod = cbddm.GetBoolean();
            if (settings.TryGetProperty("confirmBeforeRemoveOldModOnUpdate", out var cbroou)) confirmBeforeRemoveOldModOnUpdate = cbroou.GetBoolean();
            if (settings.TryGetProperty("updateModsInAllPresets", out var umiap)) updateModsInAllPresets = umiap.GetBoolean();
            if (settings.TryGetProperty("language", out var lang)) applicationLanguage = lang.GetString() ?? applicationLanguage;
            if (settings.TryGetProperty("uiTheme", out var ut)) {
                uiTheme = NormalizeUiTheme(ut.GetString() ?? uiTheme);
                ApplyWindowChromeFromTheme(uiTheme);
            }
            if (settings.TryGetProperty("archiveKeyName", out var akn)) archiveKeyName = akn.GetString() ?? archiveKeyName;
            if (settings.TryGetProperty("importModPlacement", out var imp))
                importModPlacement = ModManager.NormalizeImportModPlacement(imp.GetString());
            if (settings.TryGetProperty("sevenZipPath", out var szp)) sevenZipPath = szp.GetString() ?? sevenZipPath;
            if (settings.TryGetProperty("rarExtractorPath", out var rep)) rarExtractorPath = rep.GetString() ?? rarExtractorPath;
            if (settings.TryGetProperty("keybinds", out var kb) && kb.ValueKind == JsonValueKind.Object)
                keybindsJson = kb.GetRawText();
            
            LogActivity($"[SETTINGS] Manager settings saved by user. GamePath: {gamePath}, Language: {applicationLanguage}");
            SyncAppPaths();
            _modManager.InvalidateModsListCache();
            SaveSettings();
            EnsureAllPrefsIniWritable();

            if (previousVirtualMode != virtualModMode)
            {
                ApplyVirtualModModeTransition(previousVirtualMode, virtualModMode);
                if (previousVirtualMode == virtualModMode)
                    SaveSettings();
            }

            if (foldersUsable)
                SendStatusMessage("success", "Settings saved successfully.", "manager_settings_saved");
            SendDataToWeb();
        } catch (Exception ex) {
            LogError($"Save Manager Settings Failed: {ex.Message}");
            SendStatusMessage("error", "Failed to save settings.", "save_settings_failed");
        }
    }

    private void ApplyVirtualModModeTransition(bool previous, bool current)
    {
        if (previous == current) return;

        if (IsGameRunning())
        {
            virtualModMode = previous;
            SyncAppPaths();
            SendStatusMessage(
                "warning",
                "Close Fallout 76 before switching Virtual Mod Mode.",
                "virtual_mod_mode_game_running");
            LogActivity("[SETTINGS] VirtualModMode switch blocked: game is running.");
            return;
        }

        try
        {
            int cleaned = _modManager.CleanupManagedArtifacts();
            LogActivity($"[SETTINGS] VirtualModMode transition cleanup processed {cleaned} entries.");

            if (current)
            {
                int hydrated = _modManager.EnsureManagedStagingHydrated();
                LogActivity($"[SETTINGS] VirtualModMode enabled. Staging hydration copied {hydrated} files.");
                int moved = _modManager.MoveLiveModsIntoStaging();
                LogActivity($"[SETTINGS] VirtualModMode enabled. Moved {moved} live file(s) into staging.");
                _modManager.ClearLiveLoadState();
                LogActivity("[SETTINGS] VirtualModMode enabled. Cleared live archive list and plugins.txt.");
            }
            else
            {
                int moved = _modManager.MoveStagedModsToLive();
                LogActivity($"[SETTINGS] VirtualModMode disabled. Moved {moved} staged file(s) back to live.");
                _modManager.RedeployDirect();
                LogActivity("[SETTINGS] VirtualModMode disabled. Direct-mode redeploy completed.");
            }
        }
        catch (Exception ex)
        {
            LogError($"[SETTINGS] VirtualModMode transition failed: {ex.Message}");
            SendStatusMessage("error", "Failed to switch Virtual Mod Mode.", "virtual_mod_mode_switch_failed");
        }
    }

    private void HandleSavePipboyColors(int r, int g, int b)
    {
        if (_platformManager.IsXbox()) {
            xboxPipboyRed = r; xboxPipboyGreen = g; xboxPipboyBlue = b;
        } else {
            steamPipboyRed = r; steamPipboyGreen = g; steamPipboyBlue = b;
        }
        SaveSettings();

        float fR = r / 255.0f;
        float fG = g / 255.0f;
        float fB = b / 255.0f;
        string sR = fR.ToString("0.000", CultureInfo.InvariantCulture);
        string sG = fG.ToString("0.000", CultureInfo.InvariantCulture);
        string sB = fB.ToString("0.000", CultureInfo.InvariantCulture);

        _configManager.UpdateBothInis("Pipboy", "fPipboyEffectColorR", sR);
        _configManager.UpdateBothInis("Pipboy", "fPipboyEffectColorG", sG);
        _configManager.UpdateBothInis("Pipboy", "fPipboyEffectColorB", sB);

        SendStatusMessage("success", "Interface colors updated.", "interface_colors_updated");
        SendDataToWeb();
    }

    private void HandleGetInterfaceColors()
    {
        try
        {
            string customPath = Path.Combine(documentsPath, $"{AppPaths.IniPrefix}Custom.ini");
            string prefsPath = Path.Combine(documentsPath, $"{AppPaths.IniPrefix}Prefs.ini");
            string iniPath = File.Exists(customPath) ? customPath : prefsPath;

            var result = new Dictionary<string, object>();
            result["type"] = "INTERFACE_COLORS";

            string pbR = _configManager.ReadIniValue(iniPath, "Pipboy", "fPipboyEffectColorR");
            string pbG = _configManager.ReadIniValue(iniPath, "Pipboy", "fPipboyEffectColorG");
            string pbB = _configManager.ReadIniValue(iniPath, "Pipboy", "fPipboyEffectColorB");
            bool pbExists = pbR != null && pbG != null && pbB != null;
            result["pipboy"] = new {
                r = pbExists ? (int)Math.Round(float.Parse(pbR, CultureInfo.InvariantCulture) * 255) : 26,
                g = pbExists ? (int)Math.Round(float.Parse(pbG, CultureInfo.InvariantCulture) * 255) : 255,
                b = pbExists ? (int)Math.Round(float.Parse(pbB, CultureInfo.InvariantCulture) * 255) : 128,
                exists = pbExists
            };

            string qbR = _configManager.ReadIniValue(iniPath, "Pipboy", "fQuickBoyEffectColorR");
            string qbG = _configManager.ReadIniValue(iniPath, "Pipboy", "fQuickBoyEffectColorG");
            string qbB = _configManager.ReadIniValue(iniPath, "Pipboy", "fQuickBoyEffectColorB");
            bool qbExists = qbR != null && qbG != null && qbB != null;
            result["quickboy"] = new {
                r = qbExists ? (int)Math.Round(float.Parse(qbR, CultureInfo.InvariantCulture) * 255) : -1,
                g = qbExists ? (int)Math.Round(float.Parse(qbG, CultureInfo.InvariantCulture) * 255) : -1,
                b = qbExists ? (int)Math.Round(float.Parse(qbB, CultureInfo.InvariantCulture) * 255) : -1,
                exists = qbExists
            };

            string paR = _configManager.ReadIniValue(iniPath, "Pipboy", "fPAEffectColorR");
            string paG = _configManager.ReadIniValue(iniPath, "Pipboy", "fPAEffectColorG");
            string paB = _configManager.ReadIniValue(iniPath, "Pipboy", "fPAEffectColorB");
            bool paExists = paR != null && paG != null && paB != null;
            result["pa"] = new {
                r = paExists ? (int)Math.Round(float.Parse(paR, CultureInfo.InvariantCulture) * 255) : -1,
                g = paExists ? (int)Math.Round(float.Parse(paG, CultureInfo.InvariantCulture) * 255) : -1,
                b = paExists ? (int)Math.Round(float.Parse(paB, CultureInfo.InvariantCulture) * 255) : -1,
                exists = paExists
            };

            string json = JsonSerializer.Serialize(result, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            SendMessageToWeb(json);
            LogActivity("[INI-READ] Interface colors read from INI.");
        }
        catch (Exception ex)
        {
            LogError($"HandleGetInterfaceColors Error: {ex.Message}");
        }
    }

    private void HandleSaveInterfaceColors(string target, int r, int g, int b)
    {
        if (_platformManager.IsXbox())
        {
            switch (target)
            {
                case "pipboy": xboxPipboyRed = r; xboxPipboyGreen = g; xboxPipboyBlue = b; break;
                case "quickboy": xboxQuickboyRed = r; xboxQuickboyGreen = g; xboxQuickboyBlue = b; break;
                case "pa": xboxPaRed = r; xboxPaGreen = g; xboxPaBlue = b; break;
            }
        }
        else
        {
            switch (target)
            {
                case "pipboy": steamPipboyRed = r; steamPipboyGreen = g; steamPipboyBlue = b; break;
                case "quickboy": steamQuickboyRed = r; steamQuickboyGreen = g; steamQuickboyBlue = b; break;
                case "pa": steamPaRed = r; steamPaGreen = g; steamPaBlue = b; break;
            }
        }
        SaveSettings();

        float fR = r / 255.0f;
        float fG = g / 255.0f;
        float fB = b / 255.0f;
        string sR = fR.ToString("0.000", CultureInfo.InvariantCulture);
        string sG = fG.ToString("0.000", CultureInfo.InvariantCulture);
        string sB = fB.ToString("0.000", CultureInfo.InvariantCulture);

        switch (target)
        {
            case "pipboy":
                    _configManager.UpdateBothInis("Pipboy", "fPipboyEffectColorR", sR);
                    _configManager.UpdateBothInis("Pipboy", "fPipboyEffectColorG", sG);
                    _configManager.UpdateBothInis("Pipboy", "fPipboyEffectColorB", sB);
                break;
            case "quickboy":
                    _configManager.UpdateBothInis("Pipboy", "fQuickBoyEffectColorR", sR);
                    _configManager.UpdateBothInis("Pipboy", "fQuickBoyEffectColorG", sG);
                    _configManager.UpdateBothInis("Pipboy", "fQuickBoyEffectColorB", sB);
                break;
            case "pa":
                    _configManager.UpdateBothInis("Pipboy", "fPAEffectColorR", sR);
                    _configManager.UpdateBothInis("Pipboy", "fPAEffectColorG", sG);
                    _configManager.UpdateBothInis("Pipboy", "fPAEffectColorB", sB);
                break;
        }

        string label = target == "pipboy" ? "Pip-Boy" : target == "quickboy" ? "Quick-Boy" : "Power Armor";
        SendStatusMessage("success", $"{label} colors updated.", "interface_colors_updated");
        SendDataToWeb();
    }

    private void HandleSaveInterfaceColorsBatch(JsonElement colorsArray)
    {
        int count = 0;
        foreach (var item in colorsArray.EnumerateArray())
        {
            try
            {
                string target = item.GetProperty("target").GetString() ?? "";
                int r = item.GetProperty("r").GetInt32();
                int g = item.GetProperty("g").GetInt32();
                int b = item.GetProperty("b").GetInt32();

                if (_platformManager.IsXbox())
                {
                    switch (target)
                    {
                        case "pipboy": xboxPipboyRed = r; xboxPipboyGreen = g; xboxPipboyBlue = b; break;
                        case "quickboy": xboxQuickboyRed = r; xboxQuickboyGreen = g; xboxQuickboyBlue = b; break;
                        case "pa": xboxPaRed = r; xboxPaGreen = g; xboxPaBlue = b; break;
                    }
                }
                else
                {
                    switch (target)
                    {
                        case "pipboy": steamPipboyRed = r; steamPipboyGreen = g; steamPipboyBlue = b; break;
                        case "quickboy": steamQuickboyRed = r; steamQuickboyGreen = g; steamQuickboyBlue = b; break;
                        case "pa": steamPaRed = r; steamPaGreen = g; steamPaBlue = b; break;
                    }
                }

                float fR = r / 255.0f;
                float fG = g / 255.0f;
                float fB = b / 255.0f;
                string sR = fR.ToString("0.000", CultureInfo.InvariantCulture);
                string sG = fG.ToString("0.000", CultureInfo.InvariantCulture);
                string sB = fB.ToString("0.000", CultureInfo.InvariantCulture);

                switch (target)
                {
                    case "pipboy":
                            _configManager.UpdateBothInis("Pipboy", "fPipboyEffectColorR", sR);
                            _configManager.UpdateBothInis("Pipboy", "fPipboyEffectColorG", sG);
                            _configManager.UpdateBothInis("Pipboy", "fPipboyEffectColorB", sB);
                        break;
                    case "quickboy":
                            _configManager.UpdateBothInis("Pipboy", "fQuickBoyEffectColorR", sR);
                            _configManager.UpdateBothInis("Pipboy", "fQuickBoyEffectColorG", sG);
                            _configManager.UpdateBothInis("Pipboy", "fQuickBoyEffectColorB", sB);
                        break;
                    case "pa":
                            _configManager.UpdateBothInis("Pipboy", "fPAEffectColorR", sR);
                            _configManager.UpdateBothInis("Pipboy", "fPAEffectColorG", sG);
                            _configManager.UpdateBothInis("Pipboy", "fPAEffectColorB", sB);
                        break;
                }
                count++;
            }
            catch (Exception ex)
            {
                LogError($"Batch Color Save Error for item: {ex.Message}");
            }
        }

        SaveSettings();
        if (count > 1) {
            SendStatusMessage("success", "All interface colors synced and updated.", "interface_colors_synced");
        } else {
            SendStatusMessage("success", "Interface colors updated.", "interface_colors_updated");
        }
        SendDataToWeb();
    }

    private string ResolveFolderPathForTarget(string target)
    {
        bool ptsActive = ActivePresetSlotIsPts;
        return target switch
        {
            "game" => (ptsActive ? GetSteamBranchFolders(pts: false).Game : gamePath) ?? "",
            "ptsGame" => GetSteamBranchFolders(pts: true).Game,
            "docs" => documentsPath ?? "",
            "localAppData" => localAppDataPath ?? "",
            "strings" => (ptsActive ? GetSteamBranchFolders(pts: false).Strings : stringsPath) ?? "",
            "ptsStrings" => GetSteamBranchFolders(pts: true).Strings,
            _ => gamePath ?? ""
        };
    }

    private void AddNewBundleToActiveProfileAndPreset(List<string> generatedFiles)
    {
        if (generatedFiles == null || generatedFiles.Count == 0) return;
        var keys = new List<string>();
        foreach (var raw in generatedFiles)
        {
            string fileName = Path.GetFileName((raw ?? "").Replace("\\", "/"));
            if (string.IsNullOrWhiteSpace(fileName)) continue;
            string listKey = $"Bundles/{fileName}";
            if (!keys.Contains(listKey, StringComparer.OrdinalIgnoreCase))
                keys.Add(listKey);
        }
        if (keys.Count == 0) return;

        if (activeProfile != "Default Profile")
        {
            var p = profiles.FirstOrDefault(x => x.Name == activeProfile);
            if (p != null)
            {
                p.ProfileMods ??= new List<string>();
                bool changed = false;
                foreach (var key in keys)
                {
                    if (ProfileAllowsMod(new HashSet<string>(p.ProfileMods, StringComparer.OrdinalIgnoreCase), key))
                        continue;
                    p.ProfileMods.Add(key);
                    changed = true;
                }
                if (changed) SaveProfiles();
            }
        }

        AddImportedKeysToActivePreset(keys, markEnabled: false);
    }

    private void HandleAddMod() { 
        this.Invoke(() => { 
            var result = _modManager.ImportMod();
            if (result != null && result.Count > 0 && activeProfile != "Default Profile")
            {
                var p = profiles.FirstOrDefault(x => x.Name == activeProfile);
                if (p != null) {
                    foreach(var f in result) {
                        string key = f.Replace("\\", "/");
                        if (!p.ProfileMods.Contains(key, StringComparer.OrdinalIgnoreCase)) 
                            p.ProfileMods.Add(key);
                    }
                    SaveProfiles();
                }
            }
            if (result != null && result.Count > 0)
            {
                AddImportedKeysToActivePreset(result);
                PlaceImportedModsWithSetting(result);
            }
        }); 
        RefreshConflictCount(false, sendDataUpdate: false); 
        SendDataToWeb(); 
    }
    private void SendImportProgressBanner(ModManager.ImportProgress progress)
    {
        if (_collectionImportInProgress)
            return;

        string text = progress.Percent >= 100
            ? $"Import complete. {progress.Percent}% ({progress.Completed}/{progress.Total})"
            : $"Importing mods... {progress.Percent}% ({progress.Completed}/{progress.Total})";

        SendMessageToWeb(JsonSerializer.Serialize(new {
            type = "STATUS",
            status = new {
                type = "success",
                text = text,
                isProgress = true,
                progressId = "mod-import",
                done = progress.Percent >= 100,
                percent = progress.Percent,
                completed = progress.Completed,
                total = progress.Total
            }
        }));
    }

    private void HandleListModContents(string modName)
    {
        Task.Run(() =>
        {
            string error;
            List<(string Path, uint UnpackedSize)> entries;
            try
            {
                entries = _modManager.ListModContents(modName, out error);
            }
            catch (Exception ex)
            {
                entries = new();
                error = ex.Message;
                LogError($"[ADDFILES] Listing contents of '{modName}' failed: {ex.Message}");
            }

            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "MOD_CONTENTS",
                name = modName,
                error,
                entries = entries.Select(e => new { path = e.Path, unpackedSize = e.UnpackedSize })
            }));
        });
    }

    private void HandleAddFilesToModPicker(string modName, string mode)
    {
        var picked = new List<string>();
        if (string.Equals(mode, "folder", StringComparison.OrdinalIgnoreCase))
        {
            using var fbd = new FolderBrowserDialog { Description = "Select a folder with the files to add (keep the Data folder structure, e.g. meshes\\...)" };
            if (fbd.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(fbd.SelectedPath)) return;
            picked.Add(fbd.SelectedPath);
        }
        else
        {
            using var ofd = new OpenFileDialog
            {
                Multiselect = true,
                Filter = "Mod archives (*.zip;*.7z;*.rar;*.ba2)|*.zip;*.7z;*.rar;*.ba2"
            };
            if (ofd.ShowDialog() != DialogResult.OK) return;
            picked.AddRange(ofd.FileNames);
        }
        HandleAddFilesToMod(modName, picked);
    }

    private void HandleAddFilesToMod(string modName, List<string> files)
    {
        var normalizedFiles = NormalizeImportPaths(files);
        if (normalizedFiles.Count == 0) return;

        lock (_importDropLock)
        {
            if (_isImportRunning)
            {
                SendStatusMessage("warning", "An import is already running. Try again when it finishes.");
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "MOD_FILES_ADDED",
                    ok = false,
                    name = modName,
                    newName = modName,
                    error = "An import is already running.",
                    count = 0
                }));
                return;
            }
            _isImportRunning = true;
        }

        LogActivity($"[ADDFILES] Adding {normalizedFiles.Count} item(s) to '{modName}'.");
        SendMessageToWeb(JsonSerializer.Serialize(new { type = "MOD_FILES_ADDING", name = modName }));

        Task.Run(() =>
        {
            ModManager.AddFilesResult result;
            try
            {
                result = _modManager.AddFilesToMod(modName, normalizedFiles, progress => SendImportProgressBanner(progress));
            }
            catch (Exception ex)
            {
                result = new ModManager.AddFilesResult { Ok = false, Error = ex.Message, OldKey = modName, NewKey = modName };
            }

            this.Invoke(() =>
            {
                List<string> nextQueuedBatch = new();
                try
                {
                    if (result.Ok &&
                        !string.IsNullOrWhiteSpace(result.OldKey) &&
                        !string.Equals(result.OldKey, result.NewKey, StringComparison.OrdinalIgnoreCase))
                    {
                        ReplaceModKeyEverywhere(result.OldKey, result.NewKey);
                        if (string.Equals(_modFileDropTarget, modName, StringComparison.OrdinalIgnoreCase))
                            _modFileDropTarget = result.NewKey;
                    }

                    RefreshConflictCount(false, sendDataUpdate: false);
                    SendDataToWeb();
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "MOD_FILES_ADDED",
                        ok = result.Ok,
                        name = modName,
                        newName = result.Ok ? result.NewKey : modName,
                        error = result.Error,
                        count = result.FileCount
                    }));
                }
                finally
                {
                    lock (_importDropLock)
                    {
                        _isImportRunning = false;
                        if (_queuedImportFiles.Count > 0)
                        {
                            nextQueuedBatch = NormalizeImportPaths(_queuedImportFiles);
                            _queuedImportFiles.Clear();
                        }
                    }
                }

                if (nextQueuedBatch.Count > 0)
                    HandleAddModFiles(nextQueuedBatch);
            });
        });
    }

    private void HandleAddModFiles(List<string> files) {
        var normalizedFiles = NormalizeImportPaths(files);
        if (normalizedFiles.Count == 0) return;

        lock (_importDropLock)
        {
            if (_isImportRunning)
            {
                foreach (var file in normalizedFiles)
                {
                    if (!_queuedImportFiles.Contains(file, StringComparer.OrdinalIgnoreCase))
                    {
                        _queuedImportFiles.Add(file);
                    }
                }
                LogActivity($"[IMPORT] Queued {normalizedFiles.Count} item(s) while import is active.");
                return;
            }
        }

        normalizedFiles = ImportDroppedModPresets(normalizedFiles);
        if (normalizedFiles.Count == 0) return;

        lock (_importDropLock)
        {
            _isImportRunning = true;
        }

        LogActivity($"[IMPORT] Handling import request for {normalizedFiles.Count} items.");

        PendingNexusImport? pendingNexus = ConsumePendingNexusImport(normalizedFiles);
        if (pendingNexus != null && !string.IsNullOrWhiteSpace(pendingNexus.ReplaceOriginalName))
        {
            pendingNexus.PreserveDisabled = _modManager.IsModCurrentlyDisabled(pendingNexus.ReplaceOriginalName);
        }

        Task.Run(() => {
            var result = _modManager.ImportFiles(normalizedFiles, progress => SendImportProgressBanner(progress));

            this.Invoke(() => {
                List<string> nextQueuedBatch = new();
                try
                {
                    int addedToProfile = 0;

                    if (result != null && result.Count > 0)
                    {
                        if (pendingNexus != null)
                        {
                            try
                            {
                                _modManager.ApplyNexusLinkageToImportedKeys(
                                    result,
                                    pendingNexus.ModId,
                                    pendingNexus.FileId,
                                    pendingNexus.FileVersion,
                                    pendingNexus.FileUploaded,
                                    pendingNexus.ModName,
                                    pendingNexus.Author,
                                    pendingNexus.Details,
                                    pendingNexus.Category);

                                if (!string.IsNullOrWhiteSpace(pendingNexus.ReplaceOriginalName))
                                {
                                    if (confirmBeforeRemoveOldModOnUpdate && !_bulkUpdateSuppressReplaceConfirm)
                                    {
                                        PromptModUpdateReplace(pendingNexus.ReplaceOriginalName, result, pendingNexus.PreserveDisabled);
                                    }
                                    else
                                    {
                                        CompleteModUpdateReplace(
                                            pendingNexus.ReplaceOriginalName,
                                            result,
                                            pendingNexus.IsBulkUpdate,
                                            pendingNexus.PreserveDisabled);
                                    }
                                }
                                else
                                {
                                    if (!_bulkUpdateInProgress)
                                        _modUpdateCache.Clear();
                                }
                            }
                            catch (Exception ex)
                            {
                                LogError($"[NEXUS] Failed to apply linkage after import: {ex.Message}");
                            }
                        }

                        if (activeProfile != "Default Profile")
                        {
                            var p = profiles.FirstOrDefault(x => x.Name == activeProfile);
                            if (p != null) {
                                foreach(var f in result) {
                                    string key = f.Replace("\\", "/");
                                    if (!p.ProfileMods.Contains(key, StringComparer.OrdinalIgnoreCase)) {
                                        p.ProfileMods.Add(key);
                                        addedToProfile++;
                                    }
                                }
                                SaveProfiles();
                                LogActivity($"[IMPORT] Added {addedToProfile} new mods to profile '{activeProfile}'.");
                            }
                        }

                        bool isUpdateReplace = !string.IsNullOrWhiteSpace(pendingNexus?.ReplaceOriginalName);
                        if (!isUpdateReplace)
                        {
                            AddImportedKeysToActivePreset(result);
                            PlaceImportedModsWithSetting(result);
                        }

                        string profileContext = activeProfile == "Default Profile" ? "" : $" and added {addedToProfile} to '{activeProfile}'";
                        LogActivity($"[IMPORT] Completed import of {result.Count} mod files to {AppPaths.DataPath}{profileContext}.");
                    }
                    else
                    {
                         if (!_modManager.LastImportReportedIssue)
                         {
                             if (normalizedFiles.Count == 1) {
                                 SendStatusMessage("warning", "Import finished but no valid mod files (BA2/ESP/ESM) were found.", "import_no_valid_files");
                             } else {
                                 SendStatusMessage("info", "Import finished. No new mod files were added.", "import_no_new_files");
                             }
                         }
                         if (pendingNexus?.IsBulkUpdate == true && _bulkUpdateInProgress)
                             AdvanceBulkUpdateQueue(false);
                    }

                    RefreshConflictCount(false, sendDataUpdate: false);
                    SendDataToWeb();

                    if (pendingNexus != null && result != null && result.Count > 0)
                    {
                        SendMessageToWeb(JsonSerializer.Serialize(new { type = "REQUEST_MOD_UPDATE_CHECK" }));
                    }
                }
                finally
                {
                    lock (_importDropLock)
                    {
                        _isImportRunning = false;
                        if (_queuedImportFiles.Count > 0)
                        {
                            nextQueuedBatch = NormalizeImportPaths(_queuedImportFiles);
                            _queuedImportFiles.Clear();
                        }
                    }
                }

                if (nextQueuedBatch.Count > 0)
                {
                    LogActivity($"[IMPORT] Processing queued follow-up batch ({nextQueuedBatch.Count} items).");
                    HandleAddModFiles(nextQueuedBatch);
                }
            });
        });
    }
    private void HandleDeleteAllMods()
    {
        Task.Run(() =>
        {
            try
            {
                SyncAppPaths();
                var allMods = _modManager.GetModsList();

                if (activeProfile != "Default Profile")
                {
                    var p = profiles.FirstOrDefault(x => x.Name == activeProfile);
                    if (p == null)
                    {
                        this.Invoke(() => SendStatusMessage("info", "No mods to delete.", "delete_all_mods_none"));
                        return;
                    }

                    p.ProfileMods ??= new List<string>();
                    p.EnabledMods ??= new List<string>();
                    var allowed = new HashSet<string>(p.ProfileMods, StringComparer.OrdinalIgnoreCase);

                    var profileMods = allMods
                        .Where(m => !string.IsNullOrWhiteSpace(m.originalName) &&
                                    !IsCoreIniHealthKey(m.originalName) &&
                                    ProfileAllowsMod(allowed, m.originalName))
                        .ToList();

                    if (profileMods.Count == 0 && p.ProfileMods.Count == 0)
                    {
                        this.Invoke(() => SendStatusMessage("info", "No mods to delete.", "delete_all_mods_none"));
                        return;
                    }

                    LogActivity($"[RCV-DELETE-ALL] Removing {profileMods.Count} mods from profile '{activeProfile}' (preserving files for other profiles).");

                    foreach (var m in profileMods)
                    {
                        if (string.Equals(m.status, "enabled", StringComparison.OrdinalIgnoreCase))
                        {
                            _modManager.ToggleModEnabled(m.originalName, false, out _);
                        }
                    }

                    int removedCount = profileMods.Count > 0 ? profileMods.Count : p.ProfileMods.Count;
                    p.ProfileMods.Clear();
                    p.EnabledMods.Clear();
                    SaveProfiles();

                    this.Invoke(() =>
                    {
                        RefreshConflictCount();
                        SendDataToWeb();
                        SendStatusMessage(
                            "success",
                            $"Removed {removedCount} mod{(removedCount == 1 ? "" : "s")} from profile.",
                            "removed_all_mods_from_profile",
                            new object[] { removedCount });
                    });
                    return;
                }

                EnsureModPresetsInitialized();
                var presets = LoadModPresetsDictionary();
                string activePresetName = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;
                presets.TryGetValue(activePresetName, out var activePresetState);

                var otherPresetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in presets)
                {
                    if (string.Equals(kvp.Key, activePresetName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (kvp.Value?.Mods == null) continue;
                    foreach (var m in kvp.Value.Mods)
                    {
                        string k = NormalizePresetModKey(m);
                        if (!string.IsNullOrWhiteSpace(k)) otherPresetKeys.Add(k);
                    }
                }

                var activePresetKeys = new HashSet<string>(
                    (activePresetState?.Mods ?? new List<string>())
                        .Select(NormalizePresetModKey)
                        .Where(k => !string.IsNullOrWhiteSpace(k)),
                    StringComparer.OrdinalIgnoreCase);

                var targetMods = allMods
                    .Where(m => !string.IsNullOrWhiteSpace(m.originalName) && !IsCoreIniHealthKey(m.originalName))
                    .Where(m => activePresetKeys.Count == 0 || activePresetKeys.Contains(NormalizePresetModKey(m.originalName)))
                    .GroupBy(m => m.originalName, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToList();

                if (targetMods.Count == 0)
                {
                    this.Invoke(() => SendStatusMessage("info", "No mods to delete.", "delete_all_mods_none"));
                    return;
                }

                LogActivity($"[RCV-DELETE-ALL] Processing {targetMods.Count} mods in preset '{activePresetName}' (preserving mods shared with other presets).");

                int deletedCount = 0;
                int removedFromPresetCount = 0;
                bool profilesDirty = false;
                bool presetsDirty = false;

                foreach (var m in targetMods)
                {
                    string name = m.originalName;
                    string key = NormalizePresetModKey(name);

                    if (activePresetState != null && !string.IsNullOrWhiteSpace(key))
                    {
                        activePresetState.Mods ??= new List<string>();
                        activePresetState.Enabled ??= new List<string>();
                        int bm = activePresetState.Mods.Count;
                        int be = activePresetState.Enabled.Count;
                        activePresetState.Mods.RemoveAll(x => string.Equals(NormalizePresetModKey(x), key, StringComparison.OrdinalIgnoreCase));
                        activePresetState.Enabled.RemoveAll(x => string.Equals(NormalizePresetModKey(x), key, StringComparison.OrdinalIgnoreCase));
                        if (activePresetState.Mods.Count != bm || activePresetState.Enabled.Count != be)
                            presetsDirty = true;
                    }

                    if (!string.IsNullOrWhiteSpace(key) && otherPresetKeys.Contains(key))
                    {
                        if (string.Equals(m.status, "enabled", StringComparison.OrdinalIgnoreCase))
                        {
                            _modManager.ToggleModEnabled(name, false, out _);
                            SyncProfileModsAfterToggle(name, false);
                        }
                        removedFromPresetCount++;
                    }
                    else
                    {
                        foreach (var p in profiles)
                        {
                            if (p == null) continue;
                            p.ProfileMods ??= new List<string>();
                            p.EnabledMods ??= new List<string>();
                            int beforeProfile = p.ProfileMods.Count;
                            int beforeEnabled = p.EnabledMods.Count;
                            p.ProfileMods.RemoveAll(x =>
                                ProfileAllowsMod(new HashSet<string> { x }, name) ||
                                string.Equals(NormalizeProfileModPath(x), NormalizeProfileModPath(name), StringComparison.OrdinalIgnoreCase));
                            p.EnabledMods.RemoveAll(x =>
                                ProfileAllowsMod(new HashSet<string> { x }, name) ||
                                string.Equals(NormalizeProfileModPath(x), NormalizeProfileModPath(name), StringComparison.OrdinalIgnoreCase));
                            if (p.ProfileMods.Count != beforeProfile || p.EnabledMods.Count != beforeEnabled)
                                profilesDirty = true;
                        }
                        _modManager.DeleteMod(name);
                        deletedCount++;
                    }
                }

                if (presetsDirty) PersistModPresets(presets);
                if (profilesDirty) SaveProfiles();

                this.Invoke(() =>
                {
                    RefreshConflictCount();
                    SendDataToWeb();
                    if (deletedCount == 0 && removedFromPresetCount > 0)
                    {
                        SendStatusMessage(
                            "success",
                            $"Removed {removedFromPresetCount} mod{(removedFromPresetCount == 1 ? "" : "s")} from preset '{activePresetName}'.",
                            "removed_all_mods_from_preset",
                            new object[] { removedFromPresetCount, activePresetName });
                    }
                    else
                    {
                        SendStatusMessage(
                            "success",
                            $"Deleted {deletedCount} mod{(deletedCount == 1 ? "" : "s")}.",
                            "delete_all_mods_success",
                            new object[] { deletedCount });
                    }
                });
            }
            catch (Exception ex)
            {
                LogError($"[DELETE_ALL_FAIL] {ex.Message}");
                this.Invoke(() => SendStatusMessage(
                    "error",
                    $"Delete all mods failed: {ex.Message}",
                    "delete_all_mods_failed",
                    new object[] { ex.Message }));
            }
        });
    }

    private void HandleDeleteMod(string name) { 
        try {
            if (activeProfile != "Default Profile")
            {
                var p = profiles.FirstOrDefault(x => x.Name == activeProfile);
                if (p != null)
                {
                    p.ProfileMods ??= new List<string>();
                    p.EnabledMods ??= new List<string>();

                    var modItem = _modManager.GetModsList().FirstOrDefault(m =>
                        !string.IsNullOrWhiteSpace(m.originalName) &&
                        (string.Equals(NormalizeProfileModPath(m.originalName), NormalizeProfileModPath(name), StringComparison.OrdinalIgnoreCase) ||
                         ProfileAllowsMod(new HashSet<string> { name }, m.originalName)));

                    if (modItem != null && string.Equals(modItem.status, "enabled", StringComparison.OrdinalIgnoreCase))
                    {
                        _modManager.ToggleModEnabled(modItem.originalName, false, out _);
                    }

                    p.ProfileMods.RemoveAll(x =>
                        ProfileAllowsMod(new HashSet<string> { x }, name) ||
                        string.Equals(NormalizeProfileModPath(x), NormalizeProfileModPath(name), StringComparison.OrdinalIgnoreCase));
                    p.EnabledMods.RemoveAll(x =>
                        ProfileAllowsMod(new HashSet<string> { x }, name) ||
                        string.Equals(NormalizeProfileModPath(x), NormalizeProfileModPath(name), StringComparison.OrdinalIgnoreCase));
                    SaveProfiles();

                    LogActivity($"[HANDLER] Removed '{name}' from profile '{activeProfile}' (file preserved for other profiles).");
                    SendStatusMessage("success", $"Removed '{name}' from profile.", "removed_mod_from_profile", new object[] { name });
                    SendDataToWeb();
                    RefreshConflictCount(false, sendDataUpdate: true);
                }
                return;
            }

            if (TryRemoveModFromActivePresetIfShared(name, out string sharedPresetName))
            {
                LogActivity($"[HANDLER] Removed '{name}' from preset '{sharedPresetName}' (file preserved for other presets).");
                SendStatusMessage("success", $"Removed '{name}' from preset '{sharedPresetName}'.", "removed_mod_from_preset", new object[] { name, sharedPresetName });
                SendDataToWeb();
                RefreshConflictCount(false, sendDataUpdate: true);
                return;
            }

            // Add to Mod List keeps IsBundle + Bundles/ file. Trash on Mods should
            // return it to Creations. Move to Mods clears IsBundle, so that path
            // still permanently deletes.
            if (TryReturnCreationToBa2Studio(name))
            {
                SendDataToWeb();
                RefreshConflictCount(false, sendDataUpdate: true);
                return;
            }

            RemoveModFromActivePresetLists(name);

            bool profilesDirty = false;
            foreach (var p in profiles)
            {
                if (p == null) continue;
                p.ProfileMods ??= new List<string>();
                p.EnabledMods ??= new List<string>();
                int beforeProfile = p.ProfileMods.Count;
                int beforeEnabled = p.EnabledMods.Count;
                p.ProfileMods.RemoveAll(x =>
                    ProfileAllowsMod(new HashSet<string> { x }, name) ||
                    string.Equals(NormalizeProfileModPath(x), NormalizeProfileModPath(name), StringComparison.OrdinalIgnoreCase));
                p.EnabledMods.RemoveAll(x =>
                    ProfileAllowsMod(new HashSet<string> { x }, name) ||
                    string.Equals(NormalizeProfileModPath(x), NormalizeProfileModPath(name), StringComparison.OrdinalIgnoreCase));
                if (p.ProfileMods.Count != beforeProfile || p.EnabledMods.Count != beforeEnabled)
                    profilesDirty = true;
            }
            if (profilesDirty) SaveProfiles();

            LogActivity($"[HANDLER] Calling _modManager.DeleteMod('{name}')");
            _modManager.DeleteMod(name); 
            LogActivity($"[HANDLER] DeleteMod returned.");
            SendDataToWeb();
            RefreshConflictCount(false, sendDataUpdate: true);
        } catch (Exception ex) {
            LogError($"[DELETE_FAIL] {ex}");
            SendStatusMessage("error", $"Delete failed: {ex.Message}", "delete_mod_failed", new object[] { ex.Message });
        }
    }

    private bool TryRemoveModFromActivePresetIfShared(string name, out string activePresetName)
    {
        activePresetName = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;
        string currentPreset = activePresetName;
        try
        {
            EnsureModPresetsInitialized();
            var presets = LoadModPresetsDictionary();
            string key = NormalizePresetModKey(name);
            if (string.IsNullOrWhiteSpace(key)) return false;

            bool inOtherPreset = presets.Any(kvp =>
                !string.Equals(kvp.Key, currentPreset, StringComparison.OrdinalIgnoreCase) &&
                kvp.Value?.Mods != null &&
                kvp.Value.Mods.Any(m => string.Equals(NormalizePresetModKey(m), key, StringComparison.OrdinalIgnoreCase)));

            if (!inOtherPreset) return false;

            var modItem = _modManager.GetModsList().FirstOrDefault(m =>
                !string.IsNullOrWhiteSpace(m.originalName) &&
                (string.Equals(NormalizePresetModKey(m.originalName), key, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(NormalizeProfileModPath(m.originalName), NormalizeProfileModPath(name), StringComparison.OrdinalIgnoreCase)));

            if (modItem != null && string.Equals(modItem.status, "enabled", StringComparison.OrdinalIgnoreCase))
            {
                _modManager.ToggleModEnabled(modItem.originalName, false, out _);
                SyncProfileModsAfterToggle(modItem.originalName, false);
            }

            if (presets.TryGetValue(activePresetName, out var activePresetState) && activePresetState != null)
            {
                activePresetState.Mods ??= new List<string>();
                activePresetState.Enabled ??= new List<string>();
                activePresetState.Mods.RemoveAll(m =>
                    string.Equals(NormalizePresetModKey(m), key, StringComparison.OrdinalIgnoreCase));
                activePresetState.Enabled.RemoveAll(m =>
                    string.Equals(NormalizePresetModKey(m), key, StringComparison.OrdinalIgnoreCase));
                PersistModPresets(presets);
            }

            return true;
        }
        catch (Exception ex)
        {
            LogError($"[PRESETS] Shared-preset check failed for '{name}': {ex.Message}");
            return false;
        }
    }

    private void RemoveModFromActivePresetLists(string name)
    {
        try
        {
            EnsureModPresetsInitialized();
            var presets = LoadModPresetsDictionary();
            string activePresetName = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;
            string key = NormalizePresetModKey(name);
            if (string.IsNullOrWhiteSpace(key)) return;

            if (presets.TryGetValue(activePresetName, out var activePresetState) && activePresetState != null)
            {
                activePresetState.Mods ??= new List<string>();
                activePresetState.Enabled ??= new List<string>();
                int bm = activePresetState.Mods.Count;
                int be = activePresetState.Enabled.Count;
                activePresetState.Mods.RemoveAll(m =>
                    string.Equals(NormalizePresetModKey(m), key, StringComparison.OrdinalIgnoreCase));
                activePresetState.Enabled.RemoveAll(m =>
                    string.Equals(NormalizePresetModKey(m), key, StringComparison.OrdinalIgnoreCase));
                if (activePresetState.Mods.Count != bm || activePresetState.Enabled.Count != be)
                    PersistModPresets(presets);
            }
        }
        catch (Exception ex)
        {
            LogError($"[PRESETS] Failed to remove '{name}' from active preset: {ex.Message}");
        }
    }

    /// <summary>
    /// If this Mods-tab delete target is still a BA2 Studio creation, disable it,
    /// clear staged Data copies, and leave the Bundles archive for Creations.
    /// </summary>
    private bool TryReturnCreationToBa2Studio(string name)
    {
        string norm = (name ?? "").Replace("\\", "/").Trim();
        if (string.IsNullOrWhiteSpace(norm)) return false;

        var meta = _modManager.GetMetadataForMod(norm);
        bool isCreation = (meta?.IsBundle == true) ||
                          norm.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase);
        if (!isCreation) return false;

        string display = !string.IsNullOrWhiteSpace(meta?.Name)
            ? meta!.Name.Trim()
            : Path.GetFileNameWithoutExtension(norm);

        if (!_modManager.ToggleModEnabled(norm, false, out string? toggleError))
        {
            if (!string.IsNullOrWhiteSpace(toggleError))
                throw new InvalidOperationException(toggleError);
            throw new InvalidOperationException("Could not disable the creation.");
        }

        SyncProfileModsAfterToggle(norm, false);
        RemoveCreationFromPresetEnabledLists(norm);
        _modManager.RemoveStagedCreationDeployCopies(norm);

        LogActivity($"[HANDLER] Returned creation to BA2 Studio: '{norm}'");
        SendStatusMessage("success",
            $"{display} is back in BA2 Studio (Storage Only).",
            "creation_returned_to_ba2_studio",
            new object[] { display });
        return true;
    }

    private void RemoveCreationFromPresetEnabledLists(string name)
    {
        try
        {
            EnsureModPresetsInitialized();
            var presets = LoadModPresetsDictionary();
            string key = NormalizePresetModKey(name);
            if (string.IsNullOrWhiteSpace(key)) return;

            bool changed = false;
            foreach (var preset in presets.Values)
            {
                if (preset == null) continue;
                preset.Enabled ??= new List<string>();
                int before = preset.Enabled.Count;
                preset.Enabled.RemoveAll(m =>
                    string.Equals(NormalizePresetModKey(m), key, StringComparison.OrdinalIgnoreCase));
                if (preset.Enabled.Count != before)
                    changed = true;
            }

            if (changed)
                PersistModPresets(presets);
        }
        catch (Exception ex)
        {
            LogError($"[PRESETS] Failed to clear creation from Enabled lists: {ex.Message}");
        }
    }
    private void HandleUpdateModOrder(JsonElement order) {
        var newOrder = order.EnumerateArray().Select(s => s.GetString() ?? "").ToList();
        _modManager.UpdateModOrder(newOrder);
        RecordActivePresetLoadOrder(newOrder);
        SendDataToWeb();
    }

    private void RecordActivePresetLoadOrder(IEnumerable<string> orderedNames)
    {
        try
        {
            EnsureModPresetsInitialized();
            var presets = LoadModPresetsDictionary();
            string activeName = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;
            if (!presets.TryGetValue(activeName, out var preset) || preset == null)
                return;

            var members = (preset.Mods ?? new List<string>())
                .Select(NormalizePresetModKey)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var memberSet = new HashSet<string>(members, StringComparer.OrdinalIgnoreCase);

            var nextOrder = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in orderedNames ?? Array.Empty<string>())
            {
                string key = NormalizePresetModKey(raw);
                if (string.IsNullOrWhiteSpace(key)) continue;
                if (memberSet.Count > 0 && !memberSet.Contains(key)) continue;
                if (seen.Add(key)) nextOrder.Add(key);
            }

            foreach (string existingKey in (preset.LoadOrder ?? new List<string>()).Concat(members))
            {
                string key = NormalizePresetModKey(existingKey);
                if (string.IsNullOrWhiteSpace(key)) continue;
                if (memberSet.Count > 0 && !memberSet.Contains(key)) continue;
                if (seen.Add(key)) nextOrder.Add(key);
            }

            preset.LoadOrder = nextOrder;
            PersistModPresets(presets);
        }
        catch (Exception ex)
        {
            LogError($"[PRESETS] Failed to record active preset load order: {ex.Message}");
        }
    }
    private void HandleToggleMod(string name, bool enabled) {
        try {
            if (_modManager.ToggleModEnabled(name, enabled, out string? toggleError))
            {
                SyncProfileModsAfterToggle(name, enabled);
                LogActivity($"[MODS] Toggled mod '{name}' to {(enabled ? "enabled" : "disabled")}.");
            }
            else if (!string.IsNullOrEmpty(toggleError) &&
                     toggleError.Contains("not found on this platform", StringComparison.OrdinalIgnoreCase))
            {
                SendStatusMessage("warning",
                    "This mod's file isn't on the current platform yet — transfer or re-import it first.",
                    "mod_file_missing_platform");
            }
            else if (!string.IsNullOrEmpty(toggleError))
            {
                SendStatusMessage("error",
                    $"Failed to toggle mod: {toggleError}. Is the game running?",
                    "toggle_mod_failed",
                    new object[] { toggleError ?? "" });
            }
            SendDataToWeb();
        } catch (Exception ex) {
            LogError($"Toggle mod error: {ex.Message}");
        }
    }

    private void HandleBulkToggleMods(bool enabled, JsonElement namesElem)
    {
        try
        {
            int ok = 0;
            foreach (var el in namesElem.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.String) continue;
                string name = el.GetString() ?? "";
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (_modManager.ToggleModEnabled(name, enabled, out string? toggleError))
                {
                    SyncProfileModsAfterToggle(name, enabled);
                    ok++;
                }
                else if (!string.IsNullOrEmpty(toggleError) &&
                         toggleError.Contains("not found on this platform", StringComparison.OrdinalIgnoreCase))
                {
                    SendStatusMessage("warning",
                        "This mod's file isn't on the current platform yet — transfer or re-import it first.",
                        "mod_file_missing_platform");
                }
            }
            if (ok > 0)
                LogActivity($"[MODS] Bulk toggled {ok} mod(s) to {(enabled ? "enabled" : "disabled")}.");
            SendDataToWeb();
        }
        catch (Exception ex)
        {
            LogError($"Bulk toggle mods error: {ex.Message}");
        }
    }

    private void HandleUpdateModGroups(JsonElement groups) => HandleUpdateModPresets(groups);

    private void HandleUpdateModPresets(JsonElement presetsElem)
    {
        try
        {
            var existingPresets = LoadModPresetsDictionary();
            var dict = new Dictionary<string, ModPresetState>(StringComparer.OrdinalIgnoreCase);
            if (presetsElem.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in presetsElem.EnumerateObject())
                {
                    var parsed = ParsePresetElement(prop.Value);
                    bool hasLoadOrderProp = prop.Value.ValueKind == JsonValueKind.Object &&
                        (prop.Value.TryGetProperty("loadOrder", out _) || prop.Value.TryGetProperty("LoadOrder", out _));
                    if (!hasLoadOrderProp && existingPresets.TryGetValue(prop.Name, out var prevPreset) && prevPreset != null)
                        parsed.LoadOrder = new List<string>(prevPreset.LoadOrder ?? new List<string>());
                    dict[prop.Name] = parsed;
                }
            }
            if (dict.Count == 0)
            {
                dict[DefaultModPresetName] = new ModPresetState();
            }
            if (!dict.ContainsKey(DefaultModPresetName))
            {
                var existing = LoadModPresetsDictionary();
                dict[DefaultModPresetName] = existing.TryGetValue(DefaultModPresetName, out var prev)
                    ? prev
                    : new ModPresetState();
            }
            if (string.IsNullOrWhiteSpace(activeModPreset) || !dict.ContainsKey(activeModPreset))
                activeModPreset = dict.ContainsKey(DefaultModPresetName)
                    ? DefaultModPresetName
                    : dict.Keys.First();
            PersistModPresets(dict);
            LogActivity("[PRESETS] Mod presets updated.");
            SendDataToWeb(deferHeavyWork: true);
        }
        catch (Exception ex)
        {
            LogError($"[PRESETS] Update failed: {ex.Message}");
        }
    }

    private void HandleSetActiveModPreset(string name)
    {
        var presets = LoadModPresetsDictionary();
        EnsureModPresetsInitialized();
        presets = LoadModPresetsDictionary();
        if (string.IsNullOrWhiteSpace(name) || !presets.ContainsKey(name))
        {
            LogError($"[PRESETS] Unknown preset '{name}'.");
            return;
        }
        activeModPreset = name;
        SaveSettings();
        SendDataToWeb(deferHeavyWork: true);
    }

    private readonly object _presetApplyLock = new();
    private long _presetApplySeq = 0;

    private void HandleApplyModPreset(string name, JsonElement? presetsElem = null)
    {
        try
        {
            var existingBefore = LoadModPresetsDictionary();
            string leavingName = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;

            if (presetsElem.HasValue && presetsElem.Value.ValueKind == JsonValueKind.Object)
            {
                var updated = new Dictionary<string, ModPresetState>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in presetsElem.Value.EnumerateObject())
                {
                    var parsed = ParsePresetElement(prop.Value);
                    bool hasLoadOrderProp = prop.Value.ValueKind == JsonValueKind.Object &&
                        (prop.Value.TryGetProperty("loadOrder", out _) || prop.Value.TryGetProperty("LoadOrder", out _));
                    if (!hasLoadOrderProp && existingBefore.TryGetValue(prop.Name, out var prevPreset) && prevPreset != null)
                        parsed.LoadOrder = new List<string>(prevPreset.LoadOrder ?? new List<string>());
                    updated[prop.Name] = parsed;
                }
                if (updated.Count > 0)
                {
                    if (!updated.ContainsKey(DefaultModPresetName))
                    {
                        updated[DefaultModPresetName] = existingBefore.TryGetValue(DefaultModPresetName, out var prev)
                            ? prev
                            : new ModPresetState();
                    }
                    if (!string.Equals(leavingName, name, StringComparison.OrdinalIgnoreCase) &&
                        updated.TryGetValue(leavingName, out var leavingPreset) &&
                        leavingPreset != null &&
                        leavingPreset.Mods.Count > 0 &&
                        leavingPreset.LoadOrder.Count == 0)
                    {
                        leavingPreset.LoadOrder = CapturePresetLoadOrderFromCurrentMods(leavingPreset);
                    }
                    PersistModPresets(updated);
                }
            }

            EnsureModPresetsInitialized();
            var presets = LoadModPresetsDictionary();
            if (string.IsNullOrWhiteSpace(name) || !presets.TryGetValue(name, out var preset))
            {
                LogError($"[PRESETS] Cannot apply unknown preset '{name}'.");
                return;
            }

            if (!string.Equals(leavingName, name, StringComparison.OrdinalIgnoreCase) &&
                presets.TryGetValue(leavingName, out var leavingState) &&
                leavingState != null &&
                leavingState.Mods.Count > 0 &&
                leavingState.LoadOrder.Count == 0)
            {
                leavingState.LoadOrder = CapturePresetLoadOrderFromCurrentMods(leavingState);
                PersistModPresets(presets);
            }

            activeModPreset = name;
            SaveSettings();

            long seq = Interlocked.Increment(ref _presetApplySeq);
            var presetSnapshot = new ModPresetState
            {
                Mods = new List<string>(preset.Mods ?? new List<string>()),
                Enabled = new List<string>(preset.Enabled ?? new List<string>()),
                LoadOrder = new List<string>(preset.LoadOrder ?? new List<string>()),
                ReceiveUpdates = preset.ReceiveUpdates
            };
            string targetName = name;

            Task.Run(() =>
            {
                try
                {
                    lock (_presetApplyLock)
                    {
                        if (Volatile.Read(ref _presetApplySeq) != seq)
                            return;

                        ApplyPresetEnabledSet(presetSnapshot);
                        if (presetSnapshot.LoadOrder.Count > 0)
                            _modManager.ApplyPresetLoadOrder(presetSnapshot.LoadOrder, syncIni: true);
                        else
                            _modManager.SyncArchiveListToCustomIni();
                        ReconcileActiveProfileEnabledMods();
                    }

                    if (Volatile.Read(ref _presetApplySeq) != seq)
                        return;

                    RunOnUiThreadSafe(() =>
                    {
                        if (Volatile.Read(ref _presetApplySeq) != seq)
                            return;

                        var enabledCount = presetSnapshot.Enabled.Count;
                        LogActivity($"[PRESETS] Applied preset '{targetName}' ({enabledCount} enabled snapshot, {presetSnapshot.LoadOrder.Count} load-order entries).");
                        SendStatusMessage("success", $"Applied preset {targetName}.", "applied_mod_preset", new object[] { targetName });
                        SendDataToWeb();
                        RefreshConflictCount();
                    });
                }
                catch (Exception ex)
                {
                    LogError($"[PRESETS] Apply failed: {ex.Message}");
                    RunOnUiThreadSafe(() =>
                        SendStatusMessage("error", "Failed to apply preset.", "preset_apply_failed"));
                }
            });
        }
        catch (Exception ex)
        {
            LogError($"[PRESETS] Apply failed: {ex.Message}");
            SendStatusMessage("error", "Failed to apply preset.", "preset_apply_failed");
        }
    }

    private List<string> CapturePresetLoadOrderFromCurrentMods(ModPresetState preset)
    {
        var members = (preset.Mods ?? new List<string>())
            .Select(NormalizePresetModKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (members.Count == 0) return new List<string>();

        var memberSet = new HashSet<string>(members, StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var m in _modManager.GetModsList())
        {
            string key = NormalizePresetModKey(m.originalName);
            if (string.IsNullOrWhiteSpace(key) || !memberSet.Contains(key)) continue;
            if (seen.Add(key)) ordered.Add(key);
        }

        foreach (string raw in (preset.LoadOrder ?? new List<string>()).Concat(members))
        {
            string key = NormalizePresetModKey(raw);
            if (string.IsNullOrWhiteSpace(key) || !memberSet.Contains(key)) continue;
            if (seen.Add(key)) ordered.Add(key);
        }

        return ordered;
    }

    private void CaptureActivePresetStateSnapshot(Dictionary<string, ModPresetState> presets)
    {
        string leavingName = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;
        if (!presets.TryGetValue(leavingName, out var leaving) || leaving == null || leaving.Mods.Count == 0)
            return;

        var members = leaving.Mods
            .Select(NormalizePresetModKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var memberSet = new HashSet<string>(members, StringComparer.OrdinalIgnoreCase);

        var enabled = new List<string>();
        var enabledSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>();
        var orderedSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var m in _modManager.GetModsList())
        {
            string key = NormalizePresetModKey(m.originalName);
            if (string.IsNullOrWhiteSpace(key) || !memberSet.Contains(key)) continue;
            if (orderedSeen.Add(key)) ordered.Add(key);
            if (string.Equals(m.status, "enabled", StringComparison.OrdinalIgnoreCase) && enabledSeen.Add(key))
                enabled.Add(key);
        }

        foreach (string raw in (leaving.LoadOrder ?? new List<string>()).Concat(members))
        {
            string key = NormalizePresetModKey(raw);
            if (string.IsNullOrWhiteSpace(key) || !memberSet.Contains(key)) continue;
            if (orderedSeen.Add(key)) ordered.Add(key);
        }

        leaving.Mods = members;
        leaving.Enabled = enabled;
        leaving.LoadOrder = ordered;
    }

    private static ModPresetState NormalizeImportedPresetState(ModPresetState raw)
    {
        var mods = (raw.Mods ?? new List<string>())
            .Select(NormalizePresetModKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var memberSet = new HashSet<string>(mods, StringComparer.OrdinalIgnoreCase);

        var enabled = (raw.Enabled ?? new List<string>())
            .Select(NormalizePresetModKey)
            .Where(s => !string.IsNullOrWhiteSpace(s) && (memberSet.Count == 0 || memberSet.Contains(s)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var loadOrder = new List<string>();
        var loSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in (raw.LoadOrder ?? new List<string>()).Select(NormalizePresetModKey))
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            if (memberSet.Count > 0 && !memberSet.Contains(key)) continue;
            if (loSeen.Add(key)) loadOrder.Add(key);
        }
        if (loadOrder.Count > 0)
        {
            foreach (string m in mods)
            {
                if (loSeen.Add(m)) loadOrder.Add(m);
            }
        }

        return new ModPresetState
        {
            Mods = mods,
            Enabled = enabled,
            LoadOrder = loadOrder,
            ReceiveUpdates = raw.ReceiveUpdates
        };
    }

    private List<string> BuildPresetLoadOrderForExport(ModPresetState preset)
    {
        var members = (preset.Mods ?? new List<string>())
            .Select(NormalizePresetModKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (members.Count == 0) return new List<string>();

        var memberSet = new HashSet<string>(members, StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string raw in preset.LoadOrder ?? new List<string>())
        {
            string key = NormalizePresetModKey(raw);
            if (string.IsNullOrWhiteSpace(key) || !memberSet.Contains(key)) continue;
            if (seen.Add(key)) result.Add(key);
        }

        foreach (var m in _modManager.GetModsList())
        {
            string key = NormalizePresetModKey(m.originalName);
            if (string.IsNullOrWhiteSpace(key) || !memberSet.Contains(key)) continue;
            if (seen.Add(key)) result.Add(key);
        }

        foreach (string m in members)
        {
            if (seen.Add(m)) result.Add(m);
        }

        return result;
    }

    private void ApplyPresetEnabledSet(ModPresetState preset)
    {
        var members = (preset.Mods ?? new List<string>())
            .Select(NormalizePresetModKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wantEnabled = (preset.Enabled ?? new List<string>())
            .Select(NormalizePresetModKey)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var ops = new List<(string FileName, bool Enabled)>();
        foreach (var m in _modManager.GetModsList())
        {
            string original = m.originalName;
            if (string.IsNullOrWhiteSpace(original)) continue;
            if (IsStringModFileName(Path.GetFileName(original.Replace('\\', '/')))) continue;
            if (IsConfigListKey(NormalizePresetModKey(original))) continue;
            string key = NormalizePresetModKey(original);
            bool currentlyEnabled = string.Equals(m.status, "enabled", StringComparison.OrdinalIgnoreCase);
            bool shouldEnable = members.Count > 0 && members.Contains(key) && wantEnabled.Contains(key);
            if (currentlyEnabled == shouldEnable) continue;
            if (!shouldEnable && IsUnlistedGameRootInjector(key, members)) continue;
            ops.Add((original, shouldEnable));
        }

        if (ops.Count > 0)
        {
            _modManager.ToggleModsBatch(ops, (fileName, shouldEnable, err) =>
            {
                LogActivity($"[PRESETS] Toggle '{fileName}' → {shouldEnable} failed: {err}");
            });
        }
    }

    private void HandleExportModPreset(string name)
    {
        try
        {
            EnsureModPresetsInitialized();
            var presets = LoadModPresetsDictionary();
            if (string.IsNullOrWhiteSpace(name) || !presets.TryGetValue(name, out var preset))
            {
                SendStatusMessage("error", "Preset not found.", "preset_not_found");
                return;
            }

            using var sfd = new SaveFileDialog
            {
                Title = "Export Mod Preset Pack",
                Filter = "F76 Manager Preset Pack (*.f76presetpack)|*.f76presetpack|Preset metadata only (*.f76preset)|*.f76preset",
                FileName = SanitizeFileName(name) + ".f76presetpack",
                AddExtension = true,
                DefaultExt = "f76presetpack"
            };
            if (sfd.ShowDialog(this) != DialogResult.OK) return;

            string ext = Path.GetExtension(sfd.FileName);
            bool metadataOnly = ext.Equals(".f76preset", StringComparison.OrdinalIgnoreCase)
                                || ext.Equals(".json", StringComparison.OrdinalIgnoreCase);

            var exportLoadOrder = BuildPresetLoadOrderForExport(preset);

            if (metadataOnly)
            {
                var payload = new
                {
                    format = "f76preset",
                    version = 2,
                    name,
                    mods = preset.Mods,
                    enabled = preset.Enabled,
                    loadOrder = exportLoadOrder,
                    receiveUpdates = preset.ReceiveUpdates
                };
                File.WriteAllText(sfd.FileName, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
                LogActivity($"[PRESETS] Exported metadata-only '{name}' to {sfd.FileName}");
                SendStatusMessage("success", "Preset exported.", "preset_exported");
                return;
            }

            SyncAppPaths();
            var modKeys = preset.Mods ?? new List<string>();
            var fileEntries = _modManager.CollectModsBackupEntriesForListKeys(modKeys, preset.Enabled);
            var metaSubset = _modManager.GetMetadataSubsetForListKeys(modKeys);

            string outPath = sfd.FileName;
            if (!outPath.EndsWith(".f76presetpack", StringComparison.OrdinalIgnoreCase))
                outPath += ".f76presetpack";

            if (File.Exists(outPath)) File.Delete(outPath);

            using (var archive = ZipFile.Open(outPath, ZipArchiveMode.Create))
            {
                var presetPayload = new
                {
                    format = "f76presetpack",
                    version = 3,
                    name,
                    mods = preset.Mods,
                    enabled = preset.Enabled,
                    loadOrder = exportLoadOrder,
                    receiveUpdates = preset.ReceiveUpdates
                };
                var presetEntry = archive.CreateEntry("preset.json", CompressionLevel.Optimal);
                using (var writer = new StreamWriter(presetEntry.Open()))
                    writer.Write(JsonSerializer.Serialize(presetPayload, new JsonSerializerOptions { WriteIndented = true }));

                var metaEntry = archive.CreateEntry("Settings/mods.json", CompressionLevel.Optimal);
                using (var writer = new StreamWriter(metaEntry.Open()))
                    writer.Write(JsonSerializer.Serialize(metaSubset, new JsonSerializerOptions { WriteIndented = true }));

                var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int filesAdded = 0;
                foreach (var (sourcePath, entryName) in fileEntries)
                {
                    if (!added.Add(entryName)) continue;
                    try
                    {
                        archive.CreateEntryFromFile(sourcePath, entryName, CompressionLevel.Optimal);
                        filesAdded++;
                    }
                    catch (Exception fileEx)
                    {
                        LogError($"[PRESETS] Skipped pack file '{sourcePath}': {fileEx.Message}");
                    }
                }

                foreach (var dir in metaSubset.Values.SelectMany(m => m.Directories ?? new List<string>()))
                {
                    string rel = (dir ?? "").Replace('\\', '/').Trim('/');
                    if (rel.Length == 0) continue;
                    string dirEntry = $"Data/{rel}/";
                    if (added.Add(dirEntry)) archive.CreateEntry(dirEntry);
                }

                LogActivity($"[PRESETS] Exported pack '{name}' ({filesAdded} file(s), {metaSubset.Count} meta) to {outPath}");
            }

            SendStatusMessage(
                "success",
                "Preset pack exported (mods + Nexus metadata).",
                "preset_pack_exported");
        }
        catch (Exception ex)
        {
            LogError($"[PRESETS] Export failed: {ex.Message}");
            SendStatusMessage("error", "Preset export failed.", "preset_export_failed");
        }
    }

    private void HandleImportModPreset()
    {
        try
        {
            using var ofd = new OpenFileDialog
            {
                Title = "Import Mod Preset",
                Filter = "F76 Manager Preset (*.f76presetpack;*.f76preset;*.json;*.zip)|*.f76presetpack;*.f76preset;*.json;*.zip|All files (*.*)|*.*",
                Multiselect = false
            };
            if (ofd.ShowDialog(this) != DialogResult.OK) return;

            ImportModPresetFile(ofd.FileName);
        }
        catch (Exception ex)
        {
            LogError($"[PRESETS] Import failed: {ex.Message}");
            SendStatusMessage("error", "Preset import failed.", "preset_import_failed");
        }
    }

    private static bool IsModPresetFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        string ext = Path.GetExtension(path);
        if (ext.Equals(".f76presetpack", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".f76preset", StringComparison.OrdinalIgnoreCase))
            return true;

        // Renamed packs (e.g. .zip / .ba2 masquerading) that contain preset.json
        if (LooksLikeZipFile(path) && ZipContainsPresetPackManifest(path))
            return true;

        return false;
    }

    private static bool ZipContainsPresetPackManifest(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.GetEntry("preset.json")
                ?? archive.Entries.FirstOrDefault(e =>
                    string.Equals(e.FullName.Replace('\\', '/'), "preset.json", StringComparison.OrdinalIgnoreCase));
            if (entry == null) return false;

            using var reader = new StreamReader(entry.Open());
            string json = reader.ReadToEnd();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("format", out var format)) return false;
            string? fmt = format.GetString();
            return string.Equals(fmt, "f76presetpack", StringComparison.OrdinalIgnoreCase)
                || string.Equals(fmt, "f76preset", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void ImportModPresetFile(string path)
    {
        try
        {
            string ext = Path.GetExtension(path);
            if (ext.Equals(".f76presetpack", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)
                || LooksLikeZipFile(path))
            {
                ImportModPresetPack(path);
                return;
            }

            ImportModPresetMetadataOnly(path);
        }
        catch (Exception ex)
        {
            LogError($"[PRESETS] Import failed for '{path}': {ex.Message}");
            SendStatusMessage("error", "Preset import failed.", "preset_import_failed");
        }
    }

    /// <summary>
    /// Imports any preset files in the list and returns the remaining paths for the mod importer.
    /// </summary>
    private List<string> ImportDroppedModPresets(List<string> files)
    {
        var presetFiles = files.Where(f => IsModPresetFile(f) && File.Exists(f)).ToList();
        if (presetFiles.Count == 0) return files;

        foreach (var path in presetFiles)
        {
            LogActivity($"[PRESETS] Importing dropped preset file: {path}");
            ImportModPresetFile(path);
        }

        var presetSet = new HashSet<string>(presetFiles, StringComparer.OrdinalIgnoreCase);
        return files.Where(f => !presetSet.Contains(f)).ToList();
    }

    private static bool LooksLikeZipFile(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            if (fs.Length < 4) return false;
            int b0 = fs.ReadByte(), b1 = fs.ReadByte();
            return b0 == 0x50 && b1 == 0x4B;
        }
        catch { return false; }
    }

    private void ImportModPresetMetadataOnly(string filePath)
    {
        string json = File.ReadAllText(filePath);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string name = root.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrWhiteSpace(name)) name = "Imported Preset";

        var state = ParsePresetElement(root);
        if (state.Mods.Count == 0 && root.TryGetProperty("mods", out var modsArr))
            state = ParsePresetElement(JsonDocument.Parse($"{{\"mods\":{modsArr.GetRawText()},\"enabled\":{(root.TryGetProperty("enabled", out var en) ? en.GetRawText() : "[]")}}}").RootElement);
        state = NormalizeImportedPresetState(state);

        EnsureModPresetsInitialized();
        var presets = LoadModPresetsDictionary();
        CaptureActivePresetStateSnapshot(presets);

        string finalName = name;
        int suffix = 2;
        while (presets.ContainsKey(finalName))
        {
            finalName = $"{name} ({suffix})";
            suffix++;
        }
        presets[finalName] = state;
        activeModPreset = finalName;
        PersistModPresets(presets);

        lock (_presetApplyLock)
        {
            Interlocked.Increment(ref _presetApplySeq);
            ApplyPresetEnabledSet(state);
            if (state.LoadOrder.Count > 0)
                _modManager.ApplyPresetLoadOrder(state.LoadOrder, syncIni: true);
            else
                _modManager.SyncArchiveListToCustomIni();
            ReconcileActiveProfileEnabledMods();
        }
        _modManager.InvalidateModsListCache();

        var installed = new HashSet<string>(
            _modManager.GetModsList().Select(m => (string)((dynamic)m).originalName),
            StringComparer.OrdinalIgnoreCase);
        int missing = state.Mods.Count(m => !installed.Contains(m) && !installed.Contains("Disabled/" + m)
            && !(m.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase) && installed.Contains(m.Substring("Disabled/".Length))));

        LogActivity($"[PRESETS] Imported metadata '{finalName}' ({state.Mods.Count} mods, {state.LoadOrder.Count} load-order entries, {missing} not installed).");
        if (missing > 0)
            SendStatusMessage("warning", $"{missing} mods in the preset are not installed.", "preset_import_missing", new object[] { missing });
        else
            SendStatusMessage("success", "Preset imported.", "preset_imported");
        SendDataToWeb();
        RefreshConflictCount();
    }

    private void ImportModPresetPack(string zipPath)
    {
        SyncAppPaths();
        string extractRoot = Path.Combine(Path.GetTempPath(), "F76ManagerPresetPack_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(extractRoot);
        try
        {
            ZipFile.ExtractToDirectory(zipPath, extractRoot, overwriteFiles: true);

            string presetJsonPath = Path.Combine(extractRoot, "preset.json");
            if (!File.Exists(presetJsonPath))
            {
                SendStatusMessage("error", "Preset pack is missing preset.json.", "preset_pack_invalid");
                return;
            }

            string presetJson = File.ReadAllText(presetJsonPath);
            using var doc = JsonDocument.Parse(presetJson);
            var root = doc.RootElement;
            string name = root.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "Imported Preset";
            if (string.IsNullOrWhiteSpace(name)) name = "Imported Preset";
            var state = ParsePresetElement(root);
            if (state.Mods.Count == 0 && root.TryGetProperty("mods", out var modsArr))
                state = ParsePresetElement(JsonDocument.Parse($"{{\"mods\":{modsArr.GetRawText()},\"enabled\":{(root.TryGetProperty("enabled", out var en) ? en.GetRawText() : "[]")}}}").RootElement);

            Dictionary<string, ModManager.ModMetadata>? incomingMetadata = null;
            string settingsMeta = Path.Combine(extractRoot, "Settings", "mods.json");
            if (File.Exists(settingsMeta))
            {
                try
                {
                    var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    incomingMetadata = JsonSerializer.Deserialize<Dictionary<string, ModManager.ModMetadata>>(
                        File.ReadAllText(settingsMeta), options);
                }
                catch (Exception metaEx)
                {
                    LogError($"[PRESETS] Failed to read pack metadata: {metaEx.Message}");
                }
            }

            if (state.LoadOrder.Count == 0 && incomingMetadata != null && incomingMetadata.Count > 0)
            {
                state.LoadOrder = ModManager.DeriveLoadOrderFromMetadata(incomingMetadata, state.Mods);
            }
            state = NormalizeImportedPresetState(state);

            EnsureModPresetsInitialized();
            var presets = LoadModPresetsDictionary();
            CaptureActivePresetStateSnapshot(presets);

            var wantEnabledSet = new HashSet<string>(
                state.Enabled.Select(NormalizePresetModKey).Where(s => !string.IsNullOrWhiteSpace(s)),
                StringComparer.OrdinalIgnoreCase);

            string configBackupRoot = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "Backups", "PresetImports", DateTime.Now.ToString("yyyyMMdd-HHmmss"));

            string dataSrc = Path.Combine(extractRoot, "Data");
            string disabledSrc = Path.Combine(extractRoot, "Disabled Mods");
            string dataDest = virtualModMode ? AppPaths.ManagedStagingDataPath : AppPaths.DataPath;

            if (Directory.Exists(dataSrc))
            {
                CopyPresetPackModFiles(
                    dataSrc,
                    dataDest,
                    Path.Combine(configBackupRoot, "Data"),
                    oppositeDestDir: AppPaths.DisabledModsPath,
                    oppositeSrcDir: disabledSrc,
                    preferThisSide: relKey => wantEnabledSet.Contains(relKey) || wantEnabledSet.Contains(Path.GetFileName(relKey)));
            }

            string stringsSrc = Path.Combine(extractRoot, "Data", "Strings");
            if (Directory.Exists(stringsSrc))
            {
                string stringsDest = virtualModMode ? AppPaths.ManagedStagingStringsPath : AppPaths.StringsPath;
                CopyPresetPackStringsFiles(stringsSrc, stringsDest);
            }

            string bundlesSrc = Path.Combine(extractRoot, "Bundles");
            if (Directory.Exists(bundlesSrc))
                CopyDirectoryContentsRecursive(bundlesSrc, AppPaths.BundlesPath);

            if (Directory.Exists(disabledSrc))
            {
                CopyPresetPackModFiles(
                    disabledSrc,
                    AppPaths.DisabledModsPath,
                    Path.Combine(configBackupRoot, "Disabled Mods"),
                    oppositeDestDir: dataDest,
                    oppositeSrcDir: dataSrc,
                    preferThisSide: relKey => !wantEnabledSet.Contains(relKey) && !wantEnabledSet.Contains(Path.GetFileName(relKey)));
            }

            string gameInstallSrc = Path.Combine(extractRoot, "GameInstall");
            if (Directory.Exists(gameInstallSrc))
            {
                // Game-folder files land in Disabled Mods; applying the preset enables the ones it wants.
                foreach (string file in Directory.GetFiles(gameInstallSrc, "*", SearchOption.TopDirectoryOnly))
                {
                    string dest = ModManager.GetDisabledGameRootFilePath(Path.GetFileName(file));
                    string? destParent = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(destParent)) Directory.CreateDirectory(destParent);
                    File.Copy(file, dest, true);
                }
            }

            if (incomingMetadata != null && incomingMetadata.Count > 0)
            {
                try
                {
                    var packFiles = GetPresetPackModFiles(extractRoot);
                    var present = new Dictionary<string, ModManager.ModMetadata>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kvp in incomingMetadata)
                    {
                        if (kvp.Value == null) continue;
                        var shipped = GetShippedPresetPackFiles(kvp.Key, kvp.Value, packFiles);
                        if (shipped.Count == 0) continue;
                        kvp.Value.Files = shipped;
                        present[kvp.Key] = kvp.Value;
                    }
                    if (present.Count < incomingMetadata.Count)
                        LogActivity($"[PRESETS] Skipped metadata for {incomingMetadata.Count - present.Count} mod(s) whose files are not in the pack.");
                    _modManager.MergeMetadataSubset(present, preferIncoming: true);
                }
                catch (Exception metaEx)
                {
                    LogError($"[PRESETS] Failed to merge pack metadata: {metaEx.Message}");
                }
            }

            _modManager.InvalidateModsListCache();

            string finalName = name;
            int suffix = 2;
            while (presets.ContainsKey(finalName))
            {
                finalName = $"{name} ({suffix})";
                suffix++;
            }
            presets[finalName] = state;
            activeModPreset = finalName;
            PersistModPresets(presets);

            lock (_presetApplyLock)
            {
                Interlocked.Increment(ref _presetApplySeq);
                ApplyPresetEnabledSet(state);
                if (state.LoadOrder.Count > 0)
                    _modManager.ApplyPresetLoadOrder(state.LoadOrder, syncIni: true);
                else
                    _modManager.SyncArchiveListToCustomIni();
                ReconcileActiveProfileEnabledMods();
            }
            _modManager.InvalidateModsListCache();

            var installed = new HashSet<string>(
                _modManager.GetModsList().Select(m => (string)((dynamic)m).originalName),
                StringComparer.OrdinalIgnoreCase);
            bool IsInstalled(string key) =>
                installed.Contains(key) || installed.Contains("Disabled/" + key) ||
                (key.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase) && installed.Contains(key.Substring("Disabled/".Length)));
            var installedMembers = state.Mods.Where(IsInstalled).ToList();
            int missing = state.Mods.Count - installedMembers.Count;

            int addedToProfile = AddModKeysToActiveProfile(installedMembers);
            SaveSettings();

            LogActivity($"[PRESETS] Imported pack '{finalName}' ({state.Mods.Count} mods in preset, {state.LoadOrder.Count} load-order entries, {missing} not included in the pack, {addedToProfile} added to profile '{activeProfile}').");
            if (missing > 0)
                SendStatusMessage("warning", $"{missing} mods in the preset are not installed.", "preset_import_missing", new object[] { missing });
            else
                SendStatusMessage(
                    "success",
                    "Preset pack imported (mods + Nexus metadata).",
                    "preset_pack_imported");
            SendDataToWeb();
            RefreshConflictCount();
        }
        finally
        {
            try { if (Directory.Exists(extractRoot)) Directory.Delete(extractRoot, true); } catch { }
        }
    }

    private void CopyPresetPackModFiles(
        string sourceDir,
        string destDir,
        string backupDir,
        string? oppositeDestDir = null,
        string? oppositeSrcDir = null,
        Func<string, bool>? preferThisSide = null)
    {
        if (!Directory.Exists(sourceDir)) return;
        Directory.CreateDirectory(destDir);

        foreach (string dir in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destDir, Path.GetRelativePath(sourceDir, dir)));

        foreach (string file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, file);
            string relKey = rel.Replace('\\', '/');
            if (_modManager.IsVanillaModFile(relKey))
            {
                LogActivity($"[PRESETS] Skipped vanilla game file in pack: {relKey}");
                continue;
            }

            if (!string.IsNullOrWhiteSpace(oppositeSrcDir) &&
                preferThisSide != null &&
                File.Exists(Path.Combine(oppositeSrcDir, rel)) &&
                !preferThisSide(relKey))
            {
                continue;
            }

            string destFile = Path.Combine(destDir, rel);
            string? destParent = Path.GetDirectoryName(destFile);
            if (!string.IsNullOrEmpty(destParent)) Directory.CreateDirectory(destParent);

            if (File.Exists(destFile) && ConfigFileMerger.IsLooseConfigExtension(Path.GetExtension(file)))
            {
                if (FilesHaveSameContent(file, destFile)) continue;

                string backupFile = Path.Combine(backupDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(backupFile)!);
                File.Copy(destFile, backupFile, true);
                LogActivity($"[PRESETS] Replaced config {relKey} with the pack's copy (backup: {backupFile}).");
            }

            File.Copy(file, destFile, true);

            // Prevent active+disabled duplicates (disabled mod bleeding) by removing any opposite-side copy.
            if (!string.IsNullOrWhiteSpace(oppositeDestDir) &&
                !relKey.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase) &&
                !relKey.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase))
            {
                string oppositeFile = Path.Combine(oppositeDestDir, rel);
                if (File.Exists(oppositeFile))
                {
                    try
                    {
                        File.Delete(oppositeFile);
                        LogActivity($"[PRESETS] Removed duplicate opposite-side file during import: {relKey}");
                    }
                    catch (Exception delEx)
                    {
                        LogError($"[PRESETS] Could not remove duplicate file '{oppositeFile}': {delEx.Message}");
                    }
                }
            }
        }
    }

    private void CopyPresetPackStringsFiles(string sourceDir, string destDir)
    {
        if (!Directory.Exists(sourceDir)) return;
        Directory.CreateDirectory(destDir);

        foreach (string file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, file);
            string destFile = Path.Combine(destDir, rel);
            string? destParent = Path.GetDirectoryName(destFile);
            if (!string.IsNullOrEmpty(destParent) && !Directory.Exists(destParent))
                Directory.CreateDirectory(destParent);

            File.Copy(file, destFile, true);

            string opposite = destFile.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                ? destFile[..^".disabled".Length]
                : destFile + ".disabled";
            if (File.Exists(opposite))
            {
                try { File.Delete(opposite); } catch { }
            }
        }
    }

    private static bool FilesHaveSameContent(string a, string b)
    {
        try
        {
            if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
            return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }
        catch { return false; }
    }

    /// <summary>Data-relative paths of every mod file shipped in an extracted pack, keyed case-insensitively.</summary>
    private static Dictionary<string, string> GetPresetPackModFiles(string extractRoot)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string sub in new[] { "Data", "Disabled Mods", "Bundles", "GameInstall" })
        {
            string root = Path.Combine(extractRoot, sub);
            if (!Directory.Exists(root)) continue;
            string prefix = sub is "Bundles" or "GameInstall" ? sub + "/" : "";
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string rel = prefix + Path.GetRelativePath(root, file).Replace('\\', '/');
                result.TryAdd(rel, rel);
            }
        }
        return result;
    }

    /// <summary>
    /// The entry's files that the pack actually contains, as their real pack paths. Entries whose files
    /// were not shipped must not be imported, or they would claim same-named files the receiver already owns.
    /// </summary>
    private static List<string> GetShippedPresetPackFiles(
        string key, ModManager.ModMetadata meta, Dictionary<string, string> packFiles)
    {
        var shipped = new List<string>();
        var files = meta.Files is { Count: > 0 } ? meta.Files : new List<string> { key };
        foreach (var raw in files)
        {
            string rel = (raw ?? "").Replace('\\', '/').Trim();
            if (rel.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)) rel = rel.Substring("Disabled/".Length);
            if (rel.Length == 0) continue;
            if (rel.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase))
            {
                string fn = Path.GetFileName(rel);
                if (packFiles.ContainsKey("GameInstall/" + fn) ||
                    packFiles.ContainsKey("GameRoot/" + fn) ||
                    (ModManager.IsGameRootInjectorName(fn) && packFiles.ContainsKey(fn)))
                    shipped.Add(rel);
                continue;
            }
            if (packFiles.TryGetValue(rel, out var actual)
                || (!rel.Contains('/') && packFiles.TryGetValue("Strings/" + rel, out actual)))
                shipped.Add(actual);
        }
        return shipped.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private int AddModKeysToActiveProfile(IEnumerable<string> keys)
    {
        if (activeProfile == "Default Profile") return 0;
        var p = profiles.FirstOrDefault(x => x.Name == activeProfile);
        if (p == null) return 0;

        var allowed = new HashSet<string>(p.ProfileMods, StringComparer.OrdinalIgnoreCase);
        int added = 0;
        foreach (var raw in keys)
        {
            string key = (raw ?? "").Replace("\\", "/");
            if (string.IsNullOrWhiteSpace(key) || ProfileAllowsMod(allowed, key)) continue;
            p.ProfileMods.Add(key);
            allowed.Add(key);
            added++;
        }
        if (added > 0) SaveProfiles();
        return added;
    }

    private static void CopyDirectoryContentsRecursive(string sourceDir, string destDir)
    {
        if (!Directory.Exists(sourceDir)) return;
        if (!Directory.Exists(destDir)) Directory.CreateDirectory(destDir);

        foreach (string dir in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, dir);
            string target = Path.Combine(destDir, rel);
            if (!Directory.Exists(target)) Directory.CreateDirectory(target);
        }

        foreach (string file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, file);
            string destFile = Path.Combine(destDir, rel);
            string? destParent = Path.GetDirectoryName(destFile);
            if (!string.IsNullOrEmpty(destParent) && !Directory.Exists(destParent))
                Directory.CreateDirectory(destParent);
            File.Copy(file, destFile, true);
        }
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "preset" : name.Trim();
    }

    private void HandleOpenModFolder(string modName)
    {
        try
        {
            SyncAppPaths();
            string norm = (modName ?? "").Replace('\\', '/').Trim();
            string? targetPath = null;

            if (norm.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
            {
                var paths = _modManager.GetBundleFilePaths(norm);
                if (paths.Count > 0) targetPath = paths[0];
            }

            if (string.IsNullOrEmpty(targetPath))
            {
                var meta = _modManager.LoadMetadataPublic();
                string key = norm;
                if (!meta.ContainsKey(key))
                {
                    string stripped = key.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase)
                        ? key.Substring("Disabled/".Length)
                        : key;
                    if (meta.ContainsKey(stripped)) key = stripped;
                    else if (meta.ContainsKey("Disabled/" + stripped)) key = "Disabled/" + stripped;
                    else if (meta.ContainsKey("Bundles/" + stripped)) key = "Bundles/" + stripped;
                }

                var candidates = new List<string>();
                if (meta.TryGetValue(key, out var entry) && entry?.Files != null)
                    candidates.AddRange(entry.Files);
                candidates.Add(norm);

                foreach (string c in candidates)
                {
                    if (string.IsNullOrWhiteSpace(c)) continue;
                    string cn = c.Replace('\\', '/').Trim();
                    if (cn.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
                    {
                        var bp = _modManager.GetBundleFilePaths(cn);
                        if (bp.Count > 0) { targetPath = bp[0]; break; }
                    }
                    string full = _modManager.ResolveListKeyToFullPath(cn);
                    if (!string.IsNullOrWhiteSpace(full) && (File.Exists(full) || Directory.Exists(full)))
                    {
                        targetPath = full;
                        break;
                    }
                    try
                    {
                        string resolved = _modManager.ResolveArchiveOnDisk(cn);
                        if (!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved))
                        {
                            targetPath = resolved;
                            break;
                        }
                    }
                    catch { }
                }
            }

            if (string.IsNullOrWhiteSpace(targetPath) || (!File.Exists(targetPath) && !Directory.Exists(targetPath)))
            {
                SendStatusMessage("error", $"Mod file not found: {modName}");
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = Directory.Exists(targetPath) ? $"\"{targetPath}\"" : $"/select,\"{targetPath}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            LogError($"[MODS] Could not open mod folder: {ex.Message}");
            SendStatusMessage("error", $"Could not open folder: {ex.Message}");
        }
    }

    private void HandleOpenBundleFolder(string bundleName)
    {
        try
        {
            SyncAppPaths();
            var paths = _modManager.GetBundleFilePaths(bundleName);
            if (paths.Count == 0)
            {
                SendStatusMessage("error", $"Bundle file not found: {bundleName}", "bundle_file_not_found", new object[] { bundleName });
                return;
            }
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{paths[0]}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            LogError($"[BUNDLE] Could not open bundle folder: {ex.Message}");
            SendStatusMessage("error", $"Could not open bundle folder: {ex.Message}", "bundle_open_folder_failed", new object[] { ex.Message });
        }
    }

    private void HandleShareBundle(string bundleName)
    {
        this.Invoke(() =>
        {
            List<string> paths;
            try
            {
                SyncAppPaths();
                paths = _modManager.GetBundleFilePaths(bundleName);
            }
            catch (Exception ex)
            {
                LogError($"[BUNDLE] Share resolve failed: {ex.Message}");
                SendStatusMessage("error", $"Could not share bundle: {ex.Message}", "bundle_share_failed", new object[] { ex.Message });
                return;
            }
            if (paths.Count == 0)
            {
                SendStatusMessage("error", $"Bundle file not found: {bundleName}", "bundle_file_not_found", new object[] { bundleName });
                return;
            }

            string baseName = Path.GetFileNameWithoutExtension(paths[0]);
            using var sfd = new SaveFileDialog
            {
                Title = "Share Bundle",
                Filter = "Zip archive (*.zip)|*.zip",
                FileName = SanitizeFileName(baseName) + ".zip",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                AddExtension = true,
                DefaultExt = "zip"
            };
            if (sfd.ShowDialog(this) != DialogResult.OK) return;
            string outPath = sfd.FileName;

            SendStatusMessage("info", $"Packaging {baseName}...", "bundle_share_started", new object[] { baseName });
            Task.Run(() =>
            {
                try
                {
                    if (File.Exists(outPath)) File.Delete(outPath);
                    using (var archive = ZipFile.Open(outPath, ZipArchiveMode.Create))
                    {
                        foreach (var path in paths)
                            archive.CreateEntryFromFile(path, Path.GetFileName(path), CompressionLevel.Optimal);
                    }
                    LogActivity($"[BUNDLE] Shared '{bundleName}' ({paths.Count} file(s)) to {outPath}");
                    this.Invoke(() =>
                    {
                        SendStatusMessage("success", $"Saved {Path.GetFileName(outPath)}.", "bundle_share_success", new object[] { Path.GetFileName(outPath) });
                        try
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = "explorer.exe",
                                Arguments = $"/select,\"{outPath}\"",
                                UseShellExecute = true
                            });
                        }
                        catch (Exception ex) { LogError($"[BUNDLE] Could not reveal shared zip: {ex.Message}"); }
                    });
                }
                catch (Exception ex)
                {
                    LogError($"[BUNDLE] Share failed: {ex.Message}");
                    this.Invoke(() => SendStatusMessage("error", $"Could not share bundle: {ex.Message}", "bundle_share_failed", new object[] { ex.Message }));
                }
            });
        });
    }

    private void HandlePromoteBundleToMod(string bundleName)
    {
        try
        {
            if (_modManager.PromoteBundleToMod(bundleName, out string error, out string newModKey))
            {
                if (!string.IsNullOrWhiteSpace(newModKey))
                    SyncProfileAfterBundlePromote(bundleName, newModKey);

                RefreshConflictCount();
                string displayName = Path.GetFileName(newModKey);
                SendStatusMessage(
                    "success",
                    $"Moved {displayName} to Mods.",
                    "bundle_moved_to_mods",
                    new object[] { displayName });
                SendDataToWeb();
            }
            else
            {
                SendStatusMessage(
                    "error",
                    string.IsNullOrWhiteSpace(error) ? "Failed to move bundle to Mods." : error,
                    "bundle_move_to_mods_failed",
                    new object[] { error ?? "" });
            }
        }
        catch (Exception ex)
        {
            LogError($"Promote Bundle Error: {ex.Message}");
            SendStatusMessage("error", "Failed to move bundle to Mods.", "bundle_move_to_mods_failed");
        }
    }

    private void HandleMoveModToBundles(string modName)
    {
        try
        {
            if (_modManager.MoveModToBundles(modName, out string error, out string newBundleKey, out var movedKeys, out string errorKey, out var errorArgs))
            {
                SyncProfileAfterModMovedToBundles(movedKeys, newBundleKey);
                RefreshConflictCount();
                string movedList = string.Join(", ", movedKeys.Select(k => Path.GetFileName(k)));
                SendStatusMessage(
                    "success",
                    $"Moved {movedList} to Bundles.",
                    "mod_moved_to_bundles",
                    new object[] { movedList });
                SendDataToWeb();
            }
            else
            {
                if (!string.IsNullOrEmpty(errorKey))
                    SendStatusMessage("error", error, errorKey, errorArgs);
                else
                    SendStatusMessage(
                        "error",
                        string.IsNullOrWhiteSpace(error) ? "Failed to move mod to Bundles." : error,
                        "mod_move_to_bundles_failed",
                        new object[] { error ?? "" });
            }
        }
        catch (Exception ex)
        {
            LogError($"Move Mod To Bundles Error: {ex.Message}");
            SendStatusMessage("error", "Failed to move mod to Bundles.", "mod_move_to_bundles_failed", new object[] { ex.Message });
        }
    }

    private void SyncProfileAfterModMovedToBundles(List<string> oldKeys, string newBundleKey)
    {
        var oldCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string oldKey in oldKeys)
        {
            string fileName = Path.GetFileName((oldKey ?? "").Replace('\\', '/'));
            oldCandidates.Add(NormalizeProfileModPath(oldKey ?? ""));
            oldCandidates.Add(NormalizeProfileModPath(fileName));
            oldCandidates.Add(NormalizeProfileModPath($"Disabled/{fileName}"));
        }
        string newNorm = NormalizeProfileModPath(newBundleKey);

        foreach (var profile in profiles)
        {
            int firstIndex = profile.ProfileMods.FindIndex(entry =>
                oldCandidates.Contains(NormalizeProfileModPath(entry)));
            if (firstIndex >= 0)
            {
                profile.ProfileMods[firstIndex] = newNorm;
                for (int i = profile.ProfileMods.Count - 1; i > firstIndex; i--)
                {
                    if (oldCandidates.Contains(NormalizeProfileModPath(profile.ProfileMods[i])))
                        profile.ProfileMods.RemoveAt(i);
                }
            }

            bool wasEnabled = profile.EnabledMods.Any(entry =>
                oldCandidates.Contains(NormalizeProfileModPath(entry)));
            profile.EnabledMods.RemoveAll(entry =>
                oldCandidates.Contains(NormalizeProfileModPath(entry)));
            if (wasEnabled &&
                !profile.EnabledMods.Any(entry =>
                    string.Equals(NormalizeProfileModPath(entry), newNorm, StringComparison.OrdinalIgnoreCase)))
            {
                profile.EnabledMods.Add(newNorm);
            }
        }

        SaveProfiles();
    }

    private void HandleBundlePickReplacement(string archive, string entryPath)
    {
        this.Invoke(() =>
        {
            string entryFileName = Path.GetFileName(entryPath.Replace('/', '\\'));
            string ext = Path.GetExtension(entryFileName);
            using var ofd = new OpenFileDialog
            {
                Title = $"Replace {entryFileName}",
                Filter = string.IsNullOrEmpty(ext)
                    ? "All files (*.*)|*.*"
                    : $"{ext.TrimStart('.').ToUpperInvariant()} file (*{ext})|*{ext}",
                Multiselect = false,
                CheckFileExists = true
            };
            string startDir = GetBundleExtractStartDir();
            if (!string.IsNullOrWhiteSpace(startDir) && Directory.Exists(startDir))
                ofd.InitialDirectory = startDir;
            if (ofd.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(ofd.FileName))
                return;

            string source = ofd.FileName;
            if (!string.IsNullOrEmpty(ext) &&
                !string.Equals(Path.GetExtension(source), ext, StringComparison.OrdinalIgnoreCase))
            {
                SendStatusMessage(
                    "error",
                    $"The replacement must be a {ext} file.",
                    "bundle_replace_ext_mismatch",
                    new object[] { ext });
                return;
            }

            _lastBundleExtractDir = Path.GetDirectoryName(source);
            LogActivity($"[BUNDLE] Replacement picked for '{entryPath}' in '{archive}': {source}");
            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "BUNDLE_REPLACEMENT_SELECTED",
                archive,
                path = entryPath,
                source,
                size = TryGetFileSize(source)
            }));
        });
    }

    private void SyncProfileAfterBundlePromote(string oldBundleKey, string newModKey)
    {
        string fileName = Path.GetFileName((oldBundleKey ?? "").Replace('\\', '/'));
        var oldCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            NormalizeProfileModPath(oldBundleKey ?? ""),
            NormalizeProfileModPath($"Bundles/{fileName}"),
            NormalizeProfileModPath($"Disabled/{fileName}"),
            NormalizeProfileModPath(fileName)
        };
        string newNorm = NormalizeProfileModPath(newModKey);

        foreach (var profile in profiles)
        {
            for (int i = 0; i < profile.ProfileMods.Count; i++)
            {
                if (oldCandidates.Contains(NormalizeProfileModPath(profile.ProfileMods[i])))
                    profile.ProfileMods[i] = newNorm;
            }

            bool wasEnabled = profile.EnabledMods.Any(entry =>
                oldCandidates.Contains(NormalizeProfileModPath(entry)));
            profile.EnabledMods.RemoveAll(entry =>
                oldCandidates.Contains(NormalizeProfileModPath(entry)));

            if (wasEnabled &&
                !profile.EnabledMods.Any(entry =>
                    string.Equals(NormalizeProfileModPath(entry), newNorm, StringComparison.OrdinalIgnoreCase)))
            {
                profile.EnabledMods.Add(newNorm);
            }
        }

        SaveProfiles();
    }

    private void HandleUpdateModMetadata(string originalName, JsonElement metadata) {
        try {
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var meta = JsonSerializer.Deserialize<F76ManagerApp.Managers.ModManager.ModMetadata>(metadata.GetRawText(), options);
            if (meta != null) {
                // Partial updates (e.g. Add to List) omit loadOrder. Deserialization fills 0,
                // which would pin the mod to the top and skip New Mod List Position.
                if (!JsonElementHasPropertyIgnoreCase(metadata, "loadOrder"))
                    meta.LoadOrder = ModManager.UnassignedLoadOrder;

                bool hasNexusLinkPayload = rootTryGetNexusLink(
                    metadata,
                    out var parsedModId,
                    out var parsedFileId,
                    out var parsedVersion,
                    out var parsedUploaded,
                    out var parsedUrl,
                    out var clearNexusLink,
                    out var nexusRemove);
                if (hasNexusLinkPayload)
                {
                    _modManager.UpdateNexusLinkage(
                        originalName,
                        parsedModId,
                        parsedFileId,
                        parsedVersion,
                        parsedUploaded,
                        parsedUrl,
                        clearNexusLink,
                        nexusRemove);
                    if (clearNexusLink || (nexusRemove?.Any ?? false))
                    {
                        _modUpdateCache.Remove(originalName);
                    }
                }

                if (metadata.TryGetProperty("isEnabled", out _))
                {
                    bool addedToList = meta.IsEnabled && !_modManager.IsCreationInList(originalName);
                    _modManager.UpdateModMetadata(originalName, meta);
                    var bundleKeys = _modManager.GetBundlePresetKeys(originalName);
                    if (meta.IsEnabled && bundleKeys.Count > 0)
                    {
                        AddImportedKeysToActivePreset(bundleKeys, markEnabled: true);
                        PlaceImportedModsWithSetting(bundleKeys, addedToList);
                    }
                    // Creations only live in the shared Bundles folder until deploy copies
                    // them into the current platform Data and writes the archive list.
                    // RedeployDirect no-ops in Virtual Mod Mode (applied at manager launch).
                    if (bundleKeys.Count > 0)
                    {
                        try { _modManager.RedeployDirect(); }
                        catch (Exception redeployEx)
                        {
                            LogError($"[DEPLOY] Bundle toggle redeploy failed: {redeployEx.Message}");
                        }
                    }
                    string friendlyStatus = meta.IsEnabled ? "Enabled" : "Disabled";
                    SendStatusMessage("success", $"{originalName} updated to {friendlyStatus}.", "mod_updated_status", new object[] { originalName, friendlyStatus });
                }
                else if (hasNexusLinkPayload)
                {
                    SendStatusMessage("success", "Nexus link saved for mod.", "mod_nexus_link_saved");
                }
                else
                {
                    _modManager.UpdateModMetadata(originalName, meta);
                }
                
                RefreshConflictCount();
            }
            SendDataToWeb();
        } catch (Exception ex) {
            LogError($"Update Metadata Error: {ex.Message}");
            SendStatusMessage("error", "Failed to update mod metadata.", "update_metadata_failed");
        }
    }

    private static bool JsonElementHasPropertyIgnoreCase(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || string.IsNullOrEmpty(name))
            return false;
        foreach (var prop in element.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool rootTryGetNexusLink(
        JsonElement metadata,
        out long? modId,
        out long? fileId,
        out string? version,
        out long? uploaded,
        out string? url,
        out bool clearRequested,
        out ModManager.NexusRemoveFlags? removeFlags)
    {
        modId = null;
        fileId = null;
        version = null;
        uploaded = null;
        url = null;
        clearRequested = false;
        removeFlags = null;

        if (metadata.TryGetProperty("nexusModId", out var mid) && mid.ValueKind == JsonValueKind.Number)
            modId = mid.GetInt64();
        if (metadata.TryGetProperty("nexusFileId", out var fid) && fid.ValueKind == JsonValueKind.Number)
            fileId = fid.GetInt64();
        if (metadata.TryGetProperty("nexusFileVersion", out var ver) && ver.ValueKind == JsonValueKind.String)
            version = ver.GetString();
        if (metadata.TryGetProperty("nexusFileUploaded", out var up) && up.ValueKind == JsonValueKind.Number)
            uploaded = up.GetInt64();
        if (metadata.TryGetProperty("nexusUrl", out var u) && u.ValueKind == JsonValueKind.String)
            url = u.GetString();
        if (metadata.TryGetProperty("clearNexusLink", out var clr) &&
            (clr.ValueKind == JsonValueKind.True || clr.ValueKind == JsonValueKind.False))
            clearRequested = clr.GetBoolean();

        if (metadata.TryGetProperty("nexusRemove", out var rem) && rem.ValueKind == JsonValueKind.Object)
        {
            removeFlags = new ModManager.NexusRemoveFlags();
            if (rem.TryGetProperty("url", out var rUrl) && rUrl.ValueKind == JsonValueKind.True)
                removeFlags.Url = true;
            if (rem.TryGetProperty("modId", out var rMod) && rMod.ValueKind == JsonValueKind.True)
                removeFlags.ModId = true;
            if (rem.TryGetProperty("fileId", out var rFile) && rFile.ValueKind == JsonValueKind.True)
                removeFlags.FileId = true;
            if (rem.TryGetProperty("version", out var rVer) && rVer.ValueKind == JsonValueKind.True)
                removeFlags.Version = true;
            if (rem.TryGetProperty("uploaded", out var rUp) && rUp.ValueKind == JsonValueKind.True)
                removeFlags.Uploaded = true;
            if (!removeFlags.Any) removeFlags = null;
        }

        bool hasRemove = removeFlags?.Any ?? false;
        return clearRequested || hasRemove || modId.HasValue || fileId.HasValue ||
               !string.IsNullOrWhiteSpace(version) || !string.IsNullOrWhiteSpace(url);
    }

    private void HandleCheckModUpdates(JsonElement root)
    {
        bool forced = root.TryGetProperty("force", out var forceProp) && forceProp.ValueKind == JsonValueKind.True;

        if (_nexusManager == null || !nexusLoggedIn)
        {
            SendMessageToWeb(JsonSerializer.Serialize(new { type = "MOD_UPDATES_RESULT", updates = Array.Empty<object>(), error = "nexus_not_connected", forced }));
            return;
        }

        string? singleName = null;
        if (TryGetString(root, "originalName", out var oneName)) singleName = oneName;

        bool fullCheck = string.IsNullOrEmpty(singleName);
        if (fullCheck && Interlocked.CompareExchange(ref _fullModUpdateCheckRunning, 1, 0) != 0)
        {
            if (forced)
                SendMessageToWeb(JsonSerializer.Serialize(new { type = "MOD_UPDATES_RESULT", updates = Array.Empty<object>(), busy = true, forced }));
            return;
        }

        Task.Run(async () =>
        {
            var updates = new List<object>();
            int checkedCount = 0;
            var mods = SafeGetRealMods();

            foreach (dynamic mod in mods)
            {
                try
                {
                    string originalName = mod.originalName;
                    if (!string.IsNullOrEmpty(singleName) &&
                        !string.Equals(singleName, originalName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    long? nexusModId = mod.nexusModId;
                    if (!nexusModId.HasValue || nexusModId.Value <= 0) continue;

                    long? installedFileId = mod.nexusFileId;
                    string installedVersion = mod.nexusFileVersion ?? mod.version ?? "";
                    long? installedUploaded = mod.nexusFileUploaded;

                    var check = await _nexusManager.CheckModUpdateAsync(
                        originalName,
                        nexusModId.Value,
                        installedFileId,
                        installedVersion,
                        installedUploaded,
                        bypassCache: forced);

                    if (!string.IsNullOrEmpty(check.Error)) continue;
                    checkedCount++;

                    _modUpdateCache[originalName] = new CachedModUpdate
                    {
                        HasUpdate = check.HasUpdate,
                        IsUnverifiedLink = check.IsUnverifiedLink,
                        LatestFileId = check.LatestFileId,
                        LatestVersion = check.LatestVersion ?? "",
                        LatestFileName = check.LatestFileName ?? "",
                        LatestUploaded = check.LatestUploaded
                    };

                    updates.Add(new
                    {
                        originalName,
                        hasUpdate = check.HasUpdate,
                        isUnverifiedLink = check.IsUnverifiedLink,
                        nexusModId = nexusModId.Value,
                        latestFileId = check.LatestFileId,
                        latestVersion = check.LatestVersion,
                        latestFileName = check.LatestFileName,
                        latestUploaded = check.LatestUploaded
                    });
                }
                catch (Exception ex)
                {
                    LogError($"[NEXUS] Update check failed: {ex.Message}");
                }
            }

            this.Invoke(() =>
            {
                SendMessageToWeb(JsonSerializer.Serialize(new { type = "MOD_UPDATES_RESULT", updates, forced, checkedCount }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
            });
        }).ContinueWith(_ =>
        {
            if (fullCheck) Interlocked.Exchange(ref _fullModUpdateCheckRunning, 0);
        });
    }

    private void HandleCreateProfile(string name, string mode = "clone") 
    {
        if (string.IsNullOrEmpty(name)) return;
        if (profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) {
            SendStatusMessage("error", "Profile with this name already exists.", "profile_exists");
            return;
        }

        var currentP = profiles.FirstOrDefault(p => p.Name == activeProfile);
        if (currentP != null) {
            var captured = CaptureCurrentState(activeProfile);
            currentP.Settings = captured.Settings;
            currentP.EnabledMods = captured.EnabledMods;
        }

        Profile newProfile;
        
        if (mode == "empty") {
            newProfile = new Profile { Name = name };
            newProfile.Settings = SafeGetRealSettings();
            newProfile.EnabledMods = new List<string>();
            newProfile.ProfileMods = new List<string>();
        } else {
            newProfile = CaptureCurrentState(name);
        }

        profiles.Add(newProfile);
        
        activeProfile = name;
        
        ApplyProfileState(newProfile);
        
        SaveProfiles();
        SaveSettings();
        SendStatusMessage("success", $"Profile '{name}' created ({mode}).", "profile_created", new object[] { name, mode });
        SendDataToWeb();
    }

    private void HandleDeleteProfile(string name) 
    {
        var p = profiles.FirstOrDefault(p => p.Name == name);
        if (p == null) return;
        
        if (name == "Default Profile") {
            SendStatusMessage("error", "Cannot delete Default Profile.", "delete_default_profile_error");
            return;
        }

        profiles.Remove(p);
        
        if (activeProfile == name) {
            activeProfile = "Default Profile";
            var def = profiles.FirstOrDefault(p => p.Name == "Default Profile");
            if (def != null) ApplyProfileState(def);
        }

        SaveProfiles();
        SaveSettings();
        SendStatusMessage("success", "Profile deleted.", "profile_deleted");
        SendDataToWeb();
    }

    private void HandleSwitchProfile(string name) 
    {
        var target = profiles.FirstOrDefault(p => p.Name == name);
        if (target == null) return;

        var currentP = profiles.FirstOrDefault(p => p.Name == activeProfile);
        if (currentP != null) {
            var captured = CaptureCurrentState(activeProfile);
            currentP.Settings = captured.Settings;
            currentP.EnabledMods = captured.EnabledMods;
        }

        ApplyProfileState(target);
        activeProfile = name;

        SaveProfiles();
        SaveSettings();
        SendStatusMessage("success", $"Switched to {name}.", "profile_switched", new object[] { name });
        SendDataToWeb();
    }

    private void HandleOpenInBrowser(string url)
    {
        LogActivity($"[RCV-OPEN] Request to open URL in browser: {url}");
        try {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        } catch (Exception ex) {
            LogError($"[RCV-OPEN] Failed to open URL: {url}. Error: {ex.Message}");
        }
    }

    private void HandleBundleBrowseFolder(string? mergeInto = null)
    {
        this.Invoke(() =>
        {
            using var fbd = new FolderBrowserDialog
            {
                Description = string.IsNullOrWhiteSpace(mergeInto)
                    ? "Select folder to add to bundle workspace"
                    : "Select folder to merge into the open archive"
            };
            if (fbd.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(fbd.SelectedPath))
                return;

            if (!string.IsNullOrWhiteSpace(mergeInto))
            {
                HandleBundleOverlayFromFolders(mergeInto, new List<string> { fbd.SelectedPath }, "");
                return;
            }

            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "FOLDER_SELECTED",
                path = fbd.SelectedPath
            }));
        });
    }

    private void HandleBundlePickOverlay(string archive, string targetDir, string mode)
    {
        this.Invoke(() =>
        {
            var files = new List<(string Path, string Source)>();
            string targetPrefix = Managers.BundleManager.NormalizeOverlayArchivePath(targetDir);

            if (string.Equals(mode, "folder", StringComparison.OrdinalIgnoreCase))
            {
                using var fbd = new FolderBrowserDialog { Description = "Select folder to add into the archive tree" };
                string startDir = GetBundleExtractStartDir();
                if (!string.IsNullOrWhiteSpace(startDir) && Directory.Exists(startDir))
                    fbd.InitialDirectory = startDir;
                if (fbd.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(fbd.SelectedPath))
                    return;

                _lastBundleExtractDir = fbd.SelectedPath;
                CollectOverlayFilesFromFolder(fbd.SelectedPath, targetPrefix, useDataMapping: false, files);
            }
            else
            {
                using var ofd = new OpenFileDialog
                {
                    Title = "Select files to add into the archive tree",
                    Filter = "All files (*.*)|*.*",
                    Multiselect = true,
                    CheckFileExists = true
                };
                string startDir = GetBundleExtractStartDir();
                if (!string.IsNullOrWhiteSpace(startDir) && Directory.Exists(startDir))
                    ofd.InitialDirectory = startDir;
                if (ofd.ShowDialog() != DialogResult.OK || ofd.FileNames.Length == 0)
                    return;

                _lastBundleExtractDir = Path.GetDirectoryName(ofd.FileNames[0]);
                foreach (string source in ofd.FileNames)
                {
                    if (!TryBuildOverlayEntry(Path.GetFileName(source), source, targetPrefix, out var entry))
                        continue;
                    files.Add(entry);
                }
            }

            SendBundleOverlayFiles(archive, files);
        });
    }

    private void HandleBundleOverlayFromFolders(string archive, List<string> folders, string targetDir)
    {
        this.Invoke(() =>
        {
            var files = new List<(string Path, string Source)>();
            string targetPrefix = Managers.BundleManager.NormalizeOverlayArchivePath(targetDir);
            bool useDataMapping = string.IsNullOrWhiteSpace(targetPrefix);

            foreach (string folder in folders)
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                {
                    LogActivity($"[BUNDLE] Overlay folder not found: {folder}");
                    continue;
                }
                CollectOverlayFilesFromFolder(folder, targetPrefix, useDataMapping, files);
            }

            SendBundleOverlayFiles(archive, files);
        });
    }

    private static void CollectOverlayFilesFromFolder(
        string folder,
        string targetPrefix,
        bool useDataMapping,
        List<(string Path, string Source)> files)
    {
        string normalizedSource = Path.GetFullPath(folder);
        var allFiles = Directory.GetFiles(normalizedSource, "*.*", SearchOption.AllDirectories);
        var mapper = useDataMapping
            ? Managers.BundleManager.CreateFolderDataMapper(normalizedSource, allFiles.Select(f => Path.GetRelativePath(normalizedSource, f)))
            : null;
        foreach (var file in allFiles)
        {
            string relPath = Path.GetRelativePath(normalizedSource, file);
            string? mapped = mapper != null ? mapper(relPath) : relPath;
            if (mapped == null) continue;
            if (!TryBuildOverlayEntry(mapped, file, targetPrefix, out var entry))
                continue;
            files.Add(entry);
        }
    }

    private static readonly HashSet<string> BundleOverlayJunkNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "thumbs.db", "desktop.ini", ".ds_store", "moduleconfig.xml",
        "readme.txt", "readme.md", "license.txt", "license.md", "changelog.txt", "changelog.md"
    };

    private static bool TryBuildOverlayEntry(string relativePath, string source, string targetPrefix, out (string Path, string Source) entry)
    {
        entry = default;
        string rel = Managers.BundleManager.NormalizeOverlayArchivePath(relativePath);
        if (string.IsNullOrWhiteSpace(rel) || string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            return false;

        string fileName = Path.GetFileName(rel);
        string ext = Path.GetExtension(fileName);
        if (ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".ba2", StringComparison.OrdinalIgnoreCase) ||
            BundleOverlayJunkNames.Contains(fileName))
            return false;

        var parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(p => p.Equals("fomod", StringComparison.OrdinalIgnoreCase)))
            return false;

        string archivePath = string.IsNullOrEmpty(targetPrefix) ? rel : $"{targetPrefix.TrimEnd('/')}/{rel}";
        archivePath = Managers.BundleManager.NormalizeOverlayArchivePath(archivePath);
        if (string.IsNullOrWhiteSpace(archivePath)) return false;

        entry = (archivePath, source);
        return true;
    }

    private void SendBundleOverlayFiles(string archive, List<(string Path, string Source)> files)
    {
        if (files.Count == 0)
        {
            SendStatusMessage("warning", "No files found to add into the archive.", "bundle_overlay_empty");
            return;
        }

        var unique = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, source) in files)
            unique[path] = source;

        LogActivity($"[BUNDLE] Overlay {unique.Count} file(s) into '{archive}'.");
        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "BUNDLE_OVERLAY_FILES",
            archive,
            files = unique.Select(kv => new { path = kv.Key, source = kv.Value, size = TryGetFileSize(kv.Value) })
        }));
    }

    private static long TryGetFileSize(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return 0; }
    }

    private string ResolveBundleBa2Path(string ba2Path) => _modManager.ResolveArchiveOnDisk(ba2Path);

    private string? _lastBundleExtractDir;

    private string GetBundleExtractStartDir()
    {
        if (!string.IsNullOrEmpty(_lastBundleExtractDir) && Directory.Exists(_lastBundleExtractDir))
            return _lastBundleExtractDir;
        return Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
    }

    private static void RevealInExplorer(string path, bool selectFile)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = selectFile ? $"/select,\"{path}\"" : $"\"{path}\"",
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void HandleBundleExtractSingle(string archive, string entryPath)
    {
        this.Invoke(() =>
        {
            string fileName = Path.GetFileName(entryPath.Replace('/', '\\'));
            if (string.IsNullOrWhiteSpace(fileName))
                return;
            string ext = Path.GetExtension(fileName);

            using var sfd = new SaveFileDialog
            {
                Title = "Save extracted file",
                FileName = fileName,
                InitialDirectory = GetBundleExtractStartDir(),
                Filter = string.IsNullOrEmpty(ext)
                    ? "All files (*.*)|*.*"
                    : $"{ext.TrimStart('.').ToUpperInvariant()} file (*{ext})|*{ext}|All files (*.*)|*.*",
                OverwritePrompt = true,
                AddExtension = true
            };
            if (sfd.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(sfd.FileName))
                return;

            string outFile = sfd.FileName;
            _lastBundleExtractDir = Path.GetDirectoryName(outFile);

            string archivePath;
            try
            {
                SyncAppPaths();
                archivePath = ResolveBundleBa2Path(archive);
            }
            catch (Exception ex)
            {
                LogError($"[BUNDLE] Extract resolve failed: {ex.Message}");
                SendStatusMessage("error", $"Extract failed: {ex.Message}", "bundle_extract_failed", new object[] { ex.Message });
                return;
            }

            LogActivity($"[BUNDLE] Extract entry '{entryPath}' from '{archivePath}' -> '{outFile}'");
            Task.Run(() =>
            {
                try
                {
                    BA2Utility.ExtractEntry(archivePath, entryPath, outFile, LogActivity);
                    this.Invoke(() =>
                    {
                        SendStatusMessage(
                            "success",
                            $"Saved {fileName} to {outFile}",
                            "bundle_extract_saved_to",
                            new object[] { fileName, outFile });
                        RevealInExplorer(outFile, selectFile: true);
                    });
                }
                catch (Exception ex)
                {
                    LogError($"[BUNDLE] Extract failed: {ex.Message}");
                    this.Invoke(() => SendStatusMessage(
                        "error",
                        $"Extract failed: {ex.Message}",
                        "bundle_extract_failed",
                        new object[] { ex.Message }));
                }
            });
        });
    }

    /// <summary>Longest shared "dir/" prefix of the entry paths, or null when they share no folder.</summary>
    private static string? GetCommonEntryFolder(IEnumerable<string> entryPaths)
    {
        string[]? common = null;
        int commonLen = 0;
        foreach (string entry in entryPaths)
        {
            string[] dirs = entry.Replace('\\', '/').TrimStart('/').Split('/');
            int dirCount = dirs.Length - 1;
            if (common == null)
            {
                common = dirs;
                commonLen = dirCount;
                continue;
            }
            int i = 0;
            while (i < commonLen && i < dirCount && string.Equals(common[i], dirs[i], StringComparison.OrdinalIgnoreCase))
                i++;
            commonLen = i;
            if (commonLen == 0) break;
        }
        return common == null || commonLen == 0
            ? null
            : string.Join("/", common, 0, commonLen) + "/";
    }

    private void HandleBundleExtract(string archive, List<string> paths)
    {
        this.Invoke(() =>
        {
            using var fbd = new FolderBrowserDialog
            {
                Description = "Select destination folder for extracted files",
                UseDescriptionForTitle = true,
                InitialDirectory = GetBundleExtractStartDir()
            };
            if (fbd.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(fbd.SelectedPath))
                return;

            string destDir = fbd.SelectedPath;
            _lastBundleExtractDir = destDir;
            string archivePath;
            try
            {
                SyncAppPaths();
                archivePath = ResolveBundleBa2Path(archive);
            }
            catch (Exception ex)
            {
                LogError($"[BUNDLE] Extract resolve failed: {ex.Message}");
                SendStatusMessage("error", $"Extract failed: {ex.Message}", "bundle_extract_failed", new object[] { ex.Message });
                return;
            }

            HashSet<string>? includePaths = null;
            if (paths.Count > 0)
            {
                includePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in paths)
                {
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    includePaths.Add(path.Replace('\\', '/').ToLowerInvariant());
                }
                if (includePaths.Count == 0)
                    includePaths = null;
            }

            string archiveName = Path.GetFileName(archivePath);
            int pathCount = includePaths?.Count ?? 0;
            SendStatusMessage(
                "info",
                pathCount > 0
                    ? $"Extracting {pathCount} file(s) from {archiveName}..."
                    : $"Extracting {archiveName}...",
                "bundle_extract_started",
                pathCount > 0 ? new object[] { archiveName, pathCount } : new object[] { archiveName });
            LogActivity($"[BUNDLE] Extract '{archivePath}' -> '{destDir}' ({(includePaths == null ? "all" : includePaths.Count.ToString())} path(s))");

            Task.Run(() =>
            {
                try
                {
                    string? stripPrefix = includePaths != null ? GetCommonEntryFolder(includePaths) : null;
                    BA2Utility.Extract(archivePath, destDir, LogActivity, includePaths, stripPrefix);
                    string? singleOut = pathCount == 1
                        ? Path.Combine(destDir, Path.GetFileName(includePaths!.First().Replace('/', '\\')))
                        : null;
                    this.Invoke(() =>
                    {
                        SendStatusMessage(
                            "success",
                            $"Extracted {archiveName} to {destDir}",
                            "bundle_extract_success_to",
                            new object[] { archiveName, destDir });
                        if (singleOut != null && File.Exists(singleOut))
                            RevealInExplorer(singleOut, selectFile: true);
                        else
                            RevealInExplorer(destDir, selectFile: false);
                    });
                    LogActivity($"[BUNDLE] Extract complete: {archivePath} -> {destDir}");
                }
                catch (Exception ex)
                {
                    LogError($"[BUNDLE] Extract failed: {ex.Message}");
                    this.Invoke(() => SendStatusMessage(
                        "error",
                        $"Extract failed: {ex.Message}",
                        "bundle_extract_failed",
                        new object[] { ex.Message }));
                }
            });
        });
    }

    private void HandleBundleIsolateSelection(
        string archive,
        List<string> paths,
        List<F76ManagerApp.Managers.Ba2Replacement> replacements)
    {
        Task.Run(() =>
        {
            try
            {
                SyncAppPaths();
                string archivePath = ResolveBundleBa2Path(archive);

                var includePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in paths ?? new List<string>())
                {
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    includePaths.Add(path.Replace('\\', '/').ToLowerInvariant());
                }
                if (includePaths.Count == 0)
                    throw new InvalidOperationException("No files selected.");

                string isolateRoot = AppPaths.BundleIsolatePath;
                Directory.CreateDirectory(isolateRoot);

                string stem = Path.GetFileNameWithoutExtension(archivePath);
                if (string.IsNullOrWhiteSpace(stem)) stem = "Selection";
                foreach (char c in Path.GetInvalidFileNameChars())
                    stem = stem.Replace(c, '_');

                int selectionCount = includePaths.Count;
                string baseName = $"{stem} ({selectionCount} file{(selectionCount == 1 ? "" : "s")})";
                string destDir = MakeUniqueIsolateDir(isolateRoot, baseName);
                Directory.CreateDirectory(destDir);

                LogActivity($"[BUNDLE] Isolate '{archivePath}' -> '{destDir}' ({selectionCount} path(s))");
                BA2Utility.Extract(archivePath, destDir, LogActivity, includePaths, stripPrefix: null);

                string destRoot = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                foreach (var replacement in replacements ?? new List<F76ManagerApp.Managers.Ba2Replacement>())
                {
                    if (replacement == null || string.IsNullOrWhiteSpace(replacement.Path) || string.IsNullOrWhiteSpace(replacement.Source))
                        continue;
                    if (!File.Exists(replacement.Source))
                    {
                        LogActivity($"[BUNDLE] Isolate replacement source missing: {replacement.Source}");
                        continue;
                    }

                    string relPath = replacement.Path.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                    string destPath = Path.GetFullPath(Path.Combine(destDir, relPath));
                    if (!destPath.StartsWith(destRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        LogActivity($"[BUNDLE] Rejected isolate replacement outside folder: {replacement.Path}");
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                    File.Copy(replacement.Source, destPath, overwrite: true);
                    LogActivity($"[BUNDLE] Isolate replaced {replacement.Path}");
                }

                int fileCount = Directory.Exists(destDir)
                    ? Directory.GetFiles(destDir, "*.*", SearchOption.AllDirectories).Length
                    : selectionCount;

                this.Invoke(() =>
                {
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "BUNDLE_ISOLATED",
                        archive,
                        path = destDir,
                        count = fileCount
                    }));
                });
                LogActivity($"[BUNDLE] Isolate complete: {archivePath} -> {destDir} ({fileCount} file(s))");
            }
            catch (Exception ex)
            {
                LogError($"[BUNDLE] Isolate failed: {ex.Message}");
                this.Invoke(() => SendStatusMessage(
                    "error",
                    $"Could not add files to the bundle: {ex.Message}",
                    "bundle_isolate_failed",
                    new object[] { ex.Message }));
            }
        });
    }

    private void HandleBundleStageLoose(string looseKey)
    {
        Task.Run(() =>
        {
            try
            {
                SyncAppPaths();
                var items = _modManager.CollectLoosePackFilesForBundle(looseKey, out string displayName, out var archives, out string error);
                if (items == null) throw new InvalidOperationException(error);

                string destDir = "";
                int copied = 0;
                if (items.Count > 0)
                {
                    string isolateRoot = AppPaths.BundleIsolatePath;
                    Directory.CreateDirectory(isolateRoot);
                    string baseName = string.IsNullOrWhiteSpace(displayName) ? "Loose" : displayName;
                    foreach (char c in Path.GetInvalidFileNameChars())
                        baseName = baseName.Replace(c, '_');
                    destDir = MakeUniqueIsolateDir(isolateRoot, baseName);
                    string destRoot = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        + Path.DirectorySeparatorChar;

                    foreach (var (abs, rel) in items)
                    {
                        string destPath = Path.GetFullPath(Path.Combine(destDir, rel.Replace('/', Path.DirectorySeparatorChar)));
                        if (!destPath.StartsWith(destRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            LogActivity($"[BUNDLE] Rejected loose file outside workspace folder: {rel}");
                            continue;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                        File.Copy(abs, destPath, overwrite: true);
                        copied++;
                    }
                    if (copied == 0)
                    {
                        try { Directory.Delete(destDir, recursive: true); } catch { }
                        destDir = "";
                    }
                }
                if (copied == 0 && archives.Count == 0)
                    throw new InvalidOperationException("No files could be copied from the loose pack.");

                LogActivity($"[BUNDLE] Staged loose pack '{looseKey}' -> folder '{destDir}' ({copied} file(s)), {archives.Count} BA2(s)");
                this.Invoke(() => SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "BUNDLE_LOOSE_STAGED",
                    key = looseKey,
                    path = destDir,
                    count = copied,
                    archives
                })));
            }
            catch (Exception ex)
            {
                LogError($"[BUNDLE] Stage loose pack failed for {looseKey}: {ex.Message}");
                this.Invoke(() => SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "BUNDLE_LOOSE_STAGE_FAILED",
                    key = looseKey,
                    error = ex.Message
                })));
            }
        });
    }

    private static string MakeUniqueIsolateDir(string root, string baseName)
    {
        string dest = Path.Combine(root, baseName);
        if (!Directory.Exists(dest)) return dest;
        for (int i = 2; i < 10000; i++)
        {
            dest = Path.Combine(root, $"{baseName} ({i})");
            if (!Directory.Exists(dest)) return dest;
        }
        return Path.Combine(root, $"{baseName} ({Guid.NewGuid():N})");
    }

    private void HandleBundleDiscardIsolated(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;

            string full = Path.GetFullPath(path);
            string root = Path.GetFullPath(AppPaths.BundleIsolatePath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                LogError($"[BUNDLE] Refused to discard folder outside Bundle Workspace: {path}");
                return;
            }

            Directory.Delete(full, recursive: true);
            LogActivity($"[BUNDLE] Discarded isolated folder: {full}");
        }
        catch (Exception ex)
        {
            LogError($"[BUNDLE] Discard isolated failed: {ex.Message}");
        }
    }

    private static readonly HashSet<string> PreviewTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".xml", ".ini", ".json", ".lst", ".csv", ".cfg", ".psc",
        ".html", ".htm", ".css", ".lua", ".yaml", ".yml"
    };

    private static readonly HashSet<string> PreviewBinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ba2", ".wav", ".xwm", ".fuz", ".mp3", ".ogg", ".flac", ".swf", ".gfx", ".hkx", ".pex", ".dll", ".exe",
        ".tri", ".lip", ".dds", ".png", ".jpg", ".jpeg"
    };

    private const int PreviewTextByteLimit = 256 * 1024;
    private const int PreviewTextSniffBytes = 8 * 1024;
    private const long PreviewTextSniffMaxBytes = 1024 * 1024;

    [ThreadStatic] private static Action<string>? _previewPostTarget;

    private void HandleBundlePreviewFile(string source, string mode, string entryPath, int requestId, Action<string>? post = null, bool wantModel = false)
    {
        Task.Run(() =>
        {
            _previewPostTarget = post;
            try
            {
                bool folder = string.Equals(mode, "folder", StringComparison.OrdinalIgnoreCase);
                string ext = Path.GetExtension(entryPath ?? "");
                byte[] bytes;
                if (folder)
                {
                    string folderPath = source ?? "";
                    string relative = entryPath ?? "";
                    string full = ResolvePreviewFolderFile(folderPath, relative);
                    long before = PreviewFileStamp(full);
                    bytes = ReadPreviewFolderFile(folderPath, relative);
                    long after = PreviewFileStamp(full);
                    // A write that lands during the read must not stick as the cached preview.
                    ArmPreviewFolderWatch(full, folderPath, relative, before == after ? after : 0);
                }
                else
                {
                    bytes = ext.Equals(".dds", StringComparison.OrdinalIgnoreCase)
                        ? BA2Utility.ReadTexturePreviewBytes(ResolveBundleBa2Path(source), entryPath, DdsPreview.MaxEdge, LogActivity)
                        : BA2Utility.ReadEntryBytes(ResolveBundleBa2Path(source), entryPath, LogActivity);
                }
                SendBundleFilePreview(requestId, source, entryPath, bytes, wantModel);
            }
            catch (BA2Utility.PreviewFileTooLargeException ex)
            {
                SendBundleFilePreviewNone(requestId, source, entryPath, ex.Size, null);
            }
            catch (Exception ex)
            {
                LogError($"[BUNDLE] Preview failed: {ex.Message}");
                SendBundleFilePreviewNone(requestId, source, entryPath, 0, ex.Message);
            }
            finally
            {
                _previewPostTarget = null;
            }
        });
    }

    private static string ResolvePreviewFolderFile(string folder, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            throw new DirectoryNotFoundException($"Folder not found: {folder}");

        string root = Path.GetFullPath(folder);
        string relative = (relativePath ?? "").Replace('/', Path.DirectorySeparatorChar);
        string full = Path.GetFullPath(Path.Combine(root, relative));
        string rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Preview path is outside the selected folder.");
        if (!File.Exists(full))
            throw new FileNotFoundException("File not found.", relativePath);
        return full;
    }

    private static byte[] ReadPreviewFolderFile(string folder, string relativePath)
    {
        string full = ResolvePreviewFolderFile(folder, relativePath);
        long length = new FileInfo(full).Length;
        if (length > BA2Utility.MaxPreviewBytes)
            throw new BA2Utility.PreviewFileTooLargeException(length);
        return File.ReadAllBytes(full);
    }

    private void SendBundleFilePreview(int requestId, string source, string entryPath, byte[] bytes, bool wantModel = false)
    {
        string ext = Path.GetExtension(entryPath ?? "");
        long size = bytes?.LongLength ?? 0;
        bytes ??= Array.Empty<byte>();

        if (ext.Equals(".dds", StringComparison.OrdinalIgnoreCase))
        {
            DdsPreview.Result preview = DdsPreview.ToPng(bytes);
            if (preview.Ok && preview.Png != null)
            {
                SendBundleFilePreviewMessage(requestId, source, entryPath, "image", size, preview.Format, preview.Width, preview.Height, preview.Mips,
                    dataUrl: "data:image/png;base64," + Convert.ToBase64String(preview.Png));
                return;
            }
            SendBundleFilePreviewNone(requestId, source, entryPath, size, "unsupported", preview.Format, preview.Width, preview.Height, preview.Mips);
            return;
        }

        if (ext.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            string mime = ext.Equals(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
            SendBundleFilePreviewMessage(requestId, source, entryPath, "image", size, null, 0, 0, 0,
                dataUrl: $"data:{mime};base64," + Convert.ToBase64String(bytes));
            return;
        }

        if (AudioPreview.IsAudioExtension(ext))
        {
            AudioPreview.Result audio = AudioPreview.Build(ext, bytes);
            if (audio.Ok && audio.Bytes != null)
            {
                string audioUrl = _audioPreviewCache.Store(audio.Bytes, audio.Mime);
                SendBundleFilePreviewMessage(requestId, source, entryPath, "audio", size, null, 0, 0, 0,
                    audioUrl: audioUrl, mime: audio.Mime, audio: new
                    {
                        codec = audio.Codec,
                        sampleRate = audio.SampleRate,
                        channels = audio.Channels,
                        duration = audio.DurationSec,
                        lipBytes = audio.LipBytes,
                        silent = audio.Silent
                    });
                return;
            }
            string errorCode = audio.Error != null && audio.Error.StartsWith("audio_codec_unsupported", StringComparison.Ordinal)
                ? "audio_codec_unsupported"
                : "audio_decode_failed";
            LogActivity($"[BUNDLE] Audio preview failed for {entryPath}: {audio.Error}");
            SendHexPreview(requestId, source, entryPath, bytes, size, errorCode);
            return;
        }

        if (ext.Equals(".bgsm", StringComparison.OrdinalIgnoreCase) || ext.Equals(".bgem", StringComparison.OrdinalIgnoreCase))
        {
            SendMaterialPreview(requestId, source, entryPath, bytes, size);
            return;
        }

        if (ext.Equals(".nif", StringComparison.OrdinalIgnoreCase))
        {
            NifMeshReader.Result mesh = NifMeshReader.Read(bytes, source, LogActivity);
            if (mesh.Ok)
            {
                SendMeshPreview(requestId, source, entryPath, size, mesh);
                return;
            }
            SendHexPreview(requestId, source, entryPath, bytes, size, mesh.TooLarge ? "mesh_too_large" : null);
            return;
        }

        if (ext.Equals(".swf", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".gfx", StringComparison.OrdinalIgnoreCase))
        {
            SwfPreview.Result swf = SwfPreview.Read(bytes, LogActivity);
            if (swf.Ok)
            {
                SendSwfPreview(requestId, source, entryPath, size, swf);
                return;
            }
            SendHexPreview(requestId, source, entryPath, bytes, size, string.IsNullOrEmpty(swf.Error) ? "swf_parse" : swf.Error);
            return;
        }

        if (ext.Equals(".hkx", StringComparison.OrdinalIgnoreCase))
        {
            HkxAnimationReader.Result anim = HkxAnimationReader.Read(bytes, entryPath, source, LogActivity, withMatrices: wantModel);
            if (anim.Ok)
            {
                SendHkxMeshPreview(requestId, source, entryPath, size, anim, wantModel);
                return;
            }
            if (anim.Error == HkxAnimationReader.Failure.BehaviorGraph)
            {
                SendBundleFilePreviewNone(requestId, source, entryPath, size, "hkx_behavior");
                return;
            }
            if (anim.Error == HkxAnimationReader.Failure.CharacterSetup)
            {
                SendBundleFilePreviewNone(requestId, source, entryPath, size, "hkx_character");
                return;
            }
            if (anim.Error == HkxAnimationReader.Failure.ProjectData)
            {
                SendBundleFilePreviewNone(requestId, source, entryPath, size, "hkx_project");
                return;
            }
            if (anim.Error == HkxAnimationReader.Failure.NotClip
                || anim.Error == HkxAnimationReader.Failure.NoClip)
            {
                SendBundleFilePreviewNone(requestId, source, entryPath, size, "hkx_not_clip");
                return;
            }
            if (anim.Error == HkxAnimationReader.Failure.NoSkeleton)
            {
                string meta = anim.Duration > 0
                    ? $"{anim.Duration:0.##}s · {anim.TrackCount} tracks"
                    : $"{anim.TrackCount} tracks";
                SendBundleFilePreviewNone(requestId, source, entryPath, size, "hkx_no_skeleton", format: meta);
                return;
            }
            if (anim.Error == HkxAnimationReader.Failure.UnsupportedVersion)
            {
                SendHexPreview(requestId, source, entryPath, bytes, size, "hkx_unsupported");
                return;
            }
            SendHexPreview(requestId, source, entryPath, bytes, size, null);
            return;
        }

        bool namedText = PreviewTextExtensions.Contains(ext);
        bool sniffedText = !namedText
            && !PreviewBinaryExtensions.Contains(ext)
            && size <= PreviewTextSniffMaxBytes
            && LooksLikePreviewText(bytes);
        if (namedText || sniffedText)
        {
            string text = DecodePreviewText(bytes, out bool truncated);
            SendBundleFilePreviewMessage(requestId, source, entryPath, "text", size, null, 0, 0, 0, text: text, truncated: truncated);
            return;
        }

        SendHexPreview(requestId, source, entryPath, bytes, size, null);
    }

    private void SendHexPreview(int requestId, string source, string entryPath, byte[] bytes, long size, string error)
    {
        int count = (int)Math.Min(bytes.LongLength, 4096);
        string hex = count == 0 ? "" : Convert.ToBase64String(bytes, 0, count);
        SendBundleFilePreviewMessage(requestId, source, entryPath, "hex", size, null, 0, 0, 0, hex: hex, error: error);
    }

    private void SendSwfPreview(int requestId, string source, string entryPath, long size, SwfPreview.Result swf)
    {
        var images = new List<object>();
        foreach (SwfPreview.ImageInfo img in swf.Images)
        {
            images.Add(new
            {
                id = img.Id,
                name = img.Name,
                width = img.Width,
                height = img.Height,
                format = img.Format,
                dataUrl = img.DataUrl
            });
        }

        var scripts = new List<object>();
        foreach (SwfPreview.ScriptInfo script in swf.Scripts)
        {
            scripts.Add(new
            {
                name = script.Name,
                text = script.Text
            });
        }

        SendBundleFilePreviewMessage(requestId, source, entryPath, "swf", size, null, swf.StageWidth, swf.StageHeight, 0,
            swf: new
            {
                version = swf.Version,
                frameCount = swf.FrameCount,
                fps = swf.Fps,
                stageWidth = swf.StageWidth,
                stageHeight = swf.StageHeight,
                stageDataUrl = swf.StageDataUrl,
                stageFrames = swf.StageFrames ?? new List<string>(),
                images,
                scripts,
                texts = swf.Texts,
                symbols = swf.Symbols,
                truncated = swf.Truncated
            });
    }

    private void SendMaterialPreview(int requestId, string source, string entryPath, byte[] bytes, long size)
    {
        if (!MaterialPreview.TryParse(bytes, out MaterialPreview.Info info))
        {
            SendHexPreview(requestId, source, entryPath, bytes, size, null);
            return;
        }

        var textures = new List<object>();
        foreach (MaterialPreview.TextureSlot slot in info.Textures)
        {
            string dataUrl = null;
            int width = 0, height = 0;
            string format = null;
            string archive = null;
            bool found = GameTextureIndex.TryResolve(slot.Path, source, out GameTextureIndex.TextureSource resolved);
            if (found)
            {
                archive = resolved.DisplayName;
                try
                {
                    byte[] tex = GameTextureIndex.ReadBytes(resolved, 256, LogActivity);
                    DdsPreview.Result preview = DdsPreview.ToPng(tex, 256);
                    if (preview.Ok && preview.Png != null)
                    {
                        dataUrl = "data:image/png;base64," + Convert.ToBase64String(preview.Png);
                        width = preview.Width;
                        height = preview.Height;
                        format = preview.Format;
                    }
                }
                catch (Exception ex)
                {
                    LogActivity($"[BUNDLE] Material texture preview failed for {slot.Path}: {ex.Message}");
                }
            }
            textures.Add(new
            {
                role = slot.Role,
                path = slot.Path,
                found,
                dataUrl,
                width,
                height,
                format,
                archive
            });
        }

        SendBundleFilePreviewMessage(requestId, source, entryPath, "material", size, null, 0, 0, 0, material: new
        {
            version = info.Version,
            signature = info.Signature,
            template = info.Template,
            textures
        });
    }

    private void SendMeshPreview(int requestId, string source, string entryPath, long size, NifMeshReader.Result mesh)
    {
        var shapes = new List<object>();
        foreach (NifMeshReader.Shape shape in mesh.Shapes)
        {
            shapes.Add(new
            {
                name = shape.Name,
                material = shape.Material,
                positions = ToBase64(shape.Positions),
                normals = shape.Normals == null ? null : ToBase64(shape.Normals),
                uvs = shape.Uvs == null ? null : ToBase64(shape.Uvs),
                indices = ToBase64(shape.Indices),
                texture = shape.Texture,
                textureStatus = shape.TextureStatus,
                texturePath = shape.TexturePath,
                textureFormat = shape.TextureFormat
            });
        }

        var textures = new List<string>();
        foreach (byte[] png in mesh.TexturePngs)
            textures.Add("data:image/png;base64," + Convert.ToBase64String(png));

        var bonePositions = new float[mesh.Bones.Count * 3];
        var boneParents = new int[mesh.Bones.Count];
        var boneNames = new List<string>(mesh.Bones.Count);
        for (int i = 0; i < mesh.Bones.Count; i++)
        {
            bonePositions[i * 3] = mesh.Bones[i].X;
            bonePositions[i * 3 + 1] = mesh.Bones[i].Y;
            bonePositions[i * 3 + 2] = mesh.Bones[i].Z;
            boneParents[i] = mesh.Bones[i].Parent;
            boneNames.Add(mesh.Bones[i].Name ?? "");
        }

        SendBundleFilePreviewMessage(requestId, source, entryPath, "mesh", size, null, 0, 0, 0, mesh: new
        {
            shapes,
            textures,
            bones = mesh.Bones.Count == 0 ? null : new
            {
                positions = ToBase64(bonePositions),
                parents = ToBase64(boneParents),
                names = boneNames
            },
            bounds = new
            {
                min = new[] { mesh.MinX, mesh.MinY, mesh.MinZ },
                max = new[] { mesh.MaxX, mesh.MaxY, mesh.MaxZ }
            },
            vertexCount = mesh.VertexCount,
            triangleCount = mesh.TriangleCount,
            skipped = mesh.Skipped
        });
    }

    private void SendHkxMeshPreview(int requestId, string source, string entryPath, long size, HkxAnimationReader.Result anim, bool wantModel = false)
    {
        var bonePositions = new float[anim.Bones.Count * 3];
        var boneParents = new int[anim.Bones.Count];
        var boneNames = new List<string>(anim.Bones.Count);
        for (int i = 0; i < anim.Bones.Count; i++)
        {
            bonePositions[i * 3] = anim.Bones[i].X;
            bonePositions[i * 3 + 1] = anim.Bones[i].Y;
            bonePositions[i * 3 + 2] = anim.Bones[i].Z;
            boneParents[i] = anim.Bones[i].Parent;
            boneNames.Add(anim.Bones[i].Name ?? "");
        }

        var shapes = new List<object>();
        var textures = new List<string>();
        string modelPath = "";
        string modelStatus = "";
        float minX = anim.MinX, minY = anim.MinY, minZ = anim.MinZ;
        float maxX = anim.MaxX, maxY = anim.MaxY, maxZ = anim.MaxZ;
        int vertexCount = 0, triangleCount = 0, skipped = 0;

        if (wantModel)
        {
            string resolveContext = source;
            try
            {
                if (!string.IsNullOrWhiteSpace(source) &&
                    string.Equals(Path.GetExtension(source), ".ba2", StringComparison.OrdinalIgnoreCase))
                    resolveContext = ResolveBundleBa2Path(source);
            }
            catch { /* keep source */ }

            HkxAnimationReader.ActorModel model = HkxAnimationReader.LoadActorModel(entryPath, resolveContext, anim, LogActivity);
            modelStatus = model.Status ?? "not_found";
            modelPath = model.Path ?? "";
            if (model.Status == "ok")
            {
                foreach (NifMeshReader.Shape shape in model.Shapes)
                    shapes.Add(PackPreviewShape(shape));
                foreach (byte[] png in model.TexturePngs)
                    textures.Add("data:image/png;base64," + Convert.ToBase64String(png));
                if (model.Bounds != null)
                {
                    minX = model.Bounds[0]; minY = model.Bounds[1]; minZ = model.Bounds[2];
                    maxX = model.Bounds[3]; maxY = model.Bounds[4]; maxZ = model.Bounds[5];
                }
                vertexCount = model.VertexCount;
                triangleCount = model.TriangleCount;
                skipped = model.Skipped;
            }
        }

        string matricesB64 = wantModel && anim.WorldMatrices != null ? ToBase64(anim.WorldMatrices) : null;
        string inverseBindB64 = wantModel && anim.InverseBind != null ? ToBase64(anim.InverseBind) : null;

        SendBundleFilePreviewMessage(requestId, source, entryPath, "mesh", size, null, 0, 0, 0, mesh: new
        {
            shapes,
            textures,
            bones = new
            {
                positions = ToBase64(bonePositions),
                parents = ToBase64(boneParents),
                names = boneNames
            },
            bounds = new
            {
                min = new[] { minX, minY, minZ },
                max = new[] { maxX, maxY, maxZ }
            },
            vertexCount,
            triangleCount,
            skipped,
            modelPath = string.IsNullOrEmpty(modelPath) ? null : modelPath,
            modelStatus = string.IsNullOrEmpty(modelStatus) ? null : modelStatus,
            animation = new
            {
                duration = anim.Duration,
                frameCount = anim.FrameCount,
                trimmed = anim.Trimmed,
                positions = ToBase64(anim.WorldPositions ?? Array.Empty<float>()),
                matrices = matricesB64,
                inverseBind = inverseBindB64
            }
        });
    }

    private static string ToBase64(float[] values)
    {
        if (values == null || values.Length == 0) return "";
        var bytes = new byte[values.Length * sizeof(float)];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Convert.ToBase64String(bytes);
    }

    private static string ToBase64(uint[] values)
    {
        if (values == null || values.Length == 0) return "";
        var bytes = new byte[values.Length * sizeof(uint)];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Convert.ToBase64String(bytes);
    }

    private static string ToBase64(int[] values)
    {
        if (values == null || values.Length == 0) return "";
        var bytes = new byte[values.Length * sizeof(int)];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Convert.ToBase64String(bytes);
    }

    private static string ToBase64(ushort[] values)
    {
        if (values == null || values.Length == 0) return "";
        var bytes = new byte[values.Length * sizeof(ushort)];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Convert.ToBase64String(bytes);
    }

    private static bool LooksLikePreviewText(byte[] bytes)
    {
        int count = Math.Min(bytes.Length, PreviewTextSniffBytes);
        for (int i = 0; i < count; i++)
        {
            if (bytes[i] == 0) return false;
        }
        return true;
    }

    private static string DecodePreviewText(byte[] data, out bool truncated)
    {
        truncated = data.Length > PreviewTextByteLimit;
        int count = truncated ? PreviewTextByteLimit : data.Length;
        int offset = 0;
        Encoding encoding = Encoding.UTF8;

        if (count >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            offset = 3;
        else if (count >= 2 && data[0] == 0xFF && data[1] == 0xFE)
        {
            encoding = Encoding.Unicode;
            offset = 2;
        }
        else if (count >= 2 && data[0] == 0xFE && data[1] == 0xFF)
        {
            encoding = Encoding.BigEndianUnicode;
            offset = 2;
        }

        if (truncated && encoding.Equals(Encoding.UTF8))
        {
            while (count > offset && (data[count - 1] & 0xC0) == 0x80) count--;
            if (count > offset && (data[count - 1] & 0x80) != 0) count--;
        }

        if (count < offset) count = offset;
        return encoding.GetString(data, offset, count - offset);
    }

    private void SendBundleFilePreviewNone(int requestId, string source, string? entryPath, long size, string? error,
        string? format = null, int width = 0, int height = 0, int mips = 0)
    {
        SendBundleFilePreviewMessage(requestId, source, entryPath, "none", size, format, width, height, mips, error: error);
    }

    private void SendBundleFilePreviewMessage(int requestId, string source, string? entryPath, string kind, long size,
        string? format, int width, int height, int mips, string? dataUrl = null, string? text = null, bool truncated = false,
        string? error = null, string? hex = null, object material = null, object mesh = null,
        string? audioUrl = null, string? mime = null, object audio = null, object swf = null)
    {
        var post = _previewPostTarget ?? SendMessageToWeb;
        post(JsonSerializer.Serialize(new
        {
            type = "BUNDLE_FILE_PREVIEW",
            requestId,
            source,
            path = entryPath,
            kind,
            dataUrl,
            text,
            truncated,
            width,
            height,
            format,
            mips,
            size,
            error,
            hex,
            material,
            mesh,
            audioUrl,
            mime,
            audio,
            swf
        }));
    }

    private void HandleBundleDroppedFiles(IReadOnlyList<object>? additionalObjects, List<(string Kind, string Ref)>? sources = null)
    {
        var files = new List<string>();
        var folders = new List<string>();
        var looseFiles = new List<string>();
        var rejected = new List<string>();

        if (additionalObjects != null)
        {
            foreach (var obj in additionalObjects)
            {
                if (obj is not CoreWebView2File droppedFile) continue;
                string? path = droppedFile.Path;
                if (string.IsNullOrWhiteSpace(path)) continue;

                if (Directory.Exists(path))
                {
                    folders.Add(path);
                    LogActivity($"[BUNDLE] Dropped folder staged: {path}");
                }
                else if (File.Exists(path) &&
                         string.Equals(Path.GetExtension(path), ".ba2", StringComparison.OrdinalIgnoreCase))
                {
                    files.Add(path);
                    LogActivity($"[BUNDLE] Dropped BA2 staged: {path}");
                }
                else if (File.Exists(path))
                {
                    looseFiles.Add(path);
                    LogActivity($"[BUNDLE] Dropped loose file for replace match: {path}");
                }
                else
                {
                    rejected.Add(path);
                    LogActivity($"[BUNDLE] Dropped item rejected (missing path): {path}");
                }
            }
        }

        if (files.Count == 0 && folders.Count == 0 && looseFiles.Count == 0)
        {
            LogActivity("[BUNDLE] Drop contained no usable .ba2 files, folders, or loose files.");
            SendStatusMessage("error", "Only .ba2 files, folders, or matching loose files can be dropped into the workspace.");
            return;
        }

        if (looseFiles.Count == 0)
        {
            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "BUNDLE_FILES_DROPPED",
                files,
                folders,
                rejected,
                replacements = Array.Empty<object>(),
                unmatched = Array.Empty<string>()
            }));
            return;
        }

        var sourceList = sources ?? new List<(string Kind, string Ref)>();
        Task.Run(() =>
        {
            try
            {
                var (replacements, unmatched) = MatchDroppedLooseFiles(looseFiles, sourceList);
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "BUNDLE_FILES_DROPPED",
                    files,
                    folders,
                    rejected,
                    replacements,
                    unmatched
                }));
            }
            catch (Exception ex)
            {
                LogError($"[BUNDLE] Drop replace matching failed: {ex.Message}");
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "BUNDLE_FILES_DROPPED",
                    files,
                    folders,
                    rejected,
                    replacements = Array.Empty<object>(),
                    unmatched = looseFiles.Select(Path.GetFileName).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                }));
            }
        });
    }

    private sealed class DropReplaceCandidate
    {
        public string Kind { get; set; } = "";
        public string ArchiveOrFolder { get; set; } = "";
        public string Path { get; set; } = "";
        public string? DataPath { get; set; }
        public string[] Segments { get; set; } = Array.Empty<string>();
    }

    private (List<object> Replacements, List<string> Unmatched) MatchDroppedLooseFiles(
        List<string> looseFiles,
        List<(string Kind, string Ref)> sources)
    {
        var index = new Dictionary<string, List<DropReplaceCandidate>>(StringComparer.OrdinalIgnoreCase);

        void AddCandidate(string fileName, DropReplaceCandidate candidate)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return;
            if (!index.TryGetValue(fileName, out var list))
            {
                list = new List<DropReplaceCandidate>();
                index[fileName] = list;
            }
            list.Add(candidate);
        }

        foreach (var (kind, srcRef) in sources)
        {
            if (string.IsNullOrWhiteSpace(srcRef)) continue;
            if (string.Equals(kind, "ba2", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    string resolved = ResolveBundleBa2Path(srcRef);
                    if (!File.Exists(resolved))
                    {
                        LogActivity($"[BUNDLE] Drop-replace skipped missing BA2 source: {srcRef}");
                        continue;
                    }
                    var result = BA2Utility.ListEntries(resolved, LogActivity);
                    foreach (var entry in result.Entries)
                    {
                        string norm = (entry.Path ?? "").Replace('\\', '/').TrimStart('/');
                        if (string.IsNullOrWhiteSpace(norm)) continue;
                        string name = Path.GetFileName(norm);
                        var segs = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
                        AddCandidate(name, new DropReplaceCandidate
                        {
                            Kind = "ba2",
                            ArchiveOrFolder = srcRef,
                            Path = norm.ToLowerInvariant(),
                            Segments = segs
                        });
                    }
                }
                catch (Exception ex)
                {
                    LogError($"[BUNDLE] Drop-replace BA2 index failed for {srcRef}: {ex.Message}");
                }
            }
            else if (string.Equals(kind, "folder", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    if (!Directory.Exists(srcRef))
                    {
                        LogActivity($"[BUNDLE] Drop-replace skipped missing folder source: {srcRef}");
                        continue;
                    }
                    string normalizedRoot = Path.GetFullPath(srcRef);
                    var diskFiles = Directory.GetFiles(normalizedRoot, "*.*", SearchOption.AllDirectories);
                    var mapper = Managers.BundleManager.CreateFolderDataMapper(
                        normalizedRoot,
                        diskFiles.Select(f => Path.GetRelativePath(normalizedRoot, f)));
                    foreach (var file in diskFiles)
                    {
                        if (file.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase)) continue;
                        string relPath = Path.GetRelativePath(normalizedRoot, file).Replace('\\', '/');
                        string? dataPath = mapper(relPath);
                        if (dataPath == null) continue;
                        string name = Path.GetFileName(relPath);
                        var segs = relPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                        AddCandidate(name, new DropReplaceCandidate
                        {
                            Kind = "folder",
                            ArchiveOrFolder = normalizedRoot,
                            Path = relPath.Replace('\\', '/').ToLowerInvariant(),
                            DataPath = dataPath.ToLowerInvariant(),
                            Segments = segs
                        });
                    }
                }
                catch (Exception ex)
                {
                    LogError($"[BUNDLE] Drop-replace folder index failed for {srcRef}: {ex.Message}");
                }
            }
        }

        static int TrailingSegmentScore(string[] dropSegs, string[] candidateSegs)
        {
            int score = 0;
            int di = dropSegs.Length - 1;
            int ci = candidateSegs.Length - 1;
            while (di >= 0 && ci >= 0)
            {
                if (!string.Equals(dropSegs[di], candidateSegs[ci], StringComparison.OrdinalIgnoreCase))
                    break;
                score++;
                di--;
                ci--;
            }
            return score;
        }

        var replacements = new List<object>();
        var unmatched = new List<string>();
        var unmatchedSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var loosePath in looseFiles)
        {
            string fileName = Path.GetFileName(loosePath);
            if (string.IsNullOrWhiteSpace(fileName)) continue;

            if (!index.TryGetValue(fileName, out var candidates) || candidates.Count == 0)
            {
                if (unmatchedSeen.Add(fileName)) unmatched.Add(fileName);
                continue;
            }

            string full = Path.GetFullPath(loosePath);
            var dropSegs = full.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);

            int bestScore = -1;
            var winners = new List<DropReplaceCandidate>();
            foreach (var cand in candidates)
            {
                int score = TrailingSegmentScore(dropSegs, cand.Segments);
                if (score > bestScore)
                {
                    bestScore = score;
                    winners.Clear();
                    winners.Add(cand);
                }
                else if (score == bestScore)
                {
                    winners.Add(cand);
                }
            }

            long size = 0;
            try { size = new FileInfo(loosePath).Length; } catch { }

            foreach (var win in winners)
            {
                if (string.Equals(win.Kind, "ba2", StringComparison.OrdinalIgnoreCase))
                {
                    replacements.Add(new
                    {
                        kind = "ba2",
                        archive = win.ArchiveOrFolder,
                        path = win.Path,
                        source = loosePath,
                        size
                    });
                    LogActivity($"[BUNDLE] Drop-replace matched BA2 {win.ArchiveOrFolder} :: {win.Path} <- {loosePath}");
                }
                else
                {
                    replacements.Add(new
                    {
                        kind = "folder",
                        folder = win.ArchiveOrFolder,
                        path = win.Path,
                        dataPath = win.DataPath,
                        source = loosePath,
                        size
                    });
                    LogActivity($"[BUNDLE] Drop-replace matched folder {win.ArchiveOrFolder} :: {win.Path} <- {loosePath}");
                }
            }
        }

        return (replacements, unmatched);
    }

    private void HandleBundleListBa2(string ba2Path)
    {
        Task.Run(() =>
        {
            try
            {
                string resolvedPath = ResolveBundleBa2Path(ba2Path);

                var result = BA2Utility.ListEntries(resolvedPath, LogActivity);
                var entries = result.Entries.Select(e => new { path = e.Path, unpackedSize = e.UnpackedSize }).ToList();
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "BA2_CONTENTS",
                    path = ba2Path,
                    resolvedPath,
                    archiveType = result.ArchiveType,
                    fileCount = entries.Count,
                    entries
                }));
            }
            catch (Exception ex)
            {
                LogError($"[BUNDLE] List BA2 failed: {ex.Message}");
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "BA2_CONTENTS",
                    path = ba2Path,
                    error = ex.Message,
                    entries = Array.Empty<object>()
                }));
            }
        });
    }

    private void HandleBundleListFolder(string folderPath)
    {
        Task.Run(() =>
        {
            try
            {
                if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                    throw new DirectoryNotFoundException($"Folder not found: {folderPath}");

                string normalizedRoot = Path.GetFullPath(folderPath);
                var entries = new List<object>();
                var files = Directory.GetFiles(normalizedRoot, "*.*", SearchOption.AllDirectories);
                var mapper = Managers.BundleManager.CreateFolderDataMapper(normalizedRoot, files.Select(f => Path.GetRelativePath(normalizedRoot, f)));
                foreach (var file in files)
                {
                    string relPath = Path.GetRelativePath(normalizedRoot, file).Replace('\\', '/');
                    string? dataPath = mapper(relPath);
                    if (dataPath == null) continue;
                    if (file.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase)) dataPath = null;
                    long size = 0;
                    try { size = new FileInfo(file).Length; } catch { }
                    entries.Add(new { path = relPath, dataPath = dataPath?.ToLowerInvariant(), unpackedSize = size });
                }

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "FOLDER_CONTENTS",
                    path = normalizedRoot,
                    fileCount = entries.Count,
                    entries
                }));
            }
            catch (Exception ex)
            {
                LogError($"[BUNDLE] List folder failed: {ex.Message}");
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "FOLDER_CONTENTS",
                    path = folderPath,
                    error = ex.Message,
                    entries = Array.Empty<object>()
                }));
            }
        });
    }

    private void HandleBundleListGameBa2s()
    {
        Task.Run(() =>
        {
            try
            {
                SyncAppPaths();
                string dataPath = AppPaths.DataPath;
                var files = new List<object>();
                if (!string.IsNullOrWhiteSpace(dataPath) && Directory.Exists(dataPath))
                {
                    var sorted = Directory.GetFiles(dataPath, "*.ba2", SearchOption.TopDirectoryOnly)
                        .Select(file =>
                        {
                            long size = 0;
                            try { size = new FileInfo(file).Length; } catch { }
                            return new { name = Path.GetFileName(file), path = file, size };
                        })
                        .OrderBy(f => f.name, StringComparer.OrdinalIgnoreCase);
                    foreach (var item in sorted)
                        files.Add(item);
                }

                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "GAME_BA2_LIST",
                    dataPath,
                    files
                }));
            }
            catch (Exception ex)
            {
                LogError($"[BUNDLE] List game BA2s failed: {ex.Message}");
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "GAME_BA2_LIST",
                    dataPath = AppPaths.DataPath,
                    files = Array.Empty<object>(),
                    error = ex.Message
                }));
            }
        });
    }

    private void HandleBrowseFolder(string target, string? requestedPath)
    {
        using var fbd = new FolderBrowserDialog();
        string candidate = !string.IsNullOrWhiteSpace(requestedPath) ? requestedPath.Trim() : ResolveFolderPathForTarget(target);
        if (!Directory.Exists(candidate))
        {
            candidate = ResolveFolderPathForTarget(target);
        }
        if (Directory.Exists(candidate))
        {
            fbd.SelectedPath = candidate;
        }

        if (fbd.ShowDialog() == DialogResult.OK) {
            string folder = fbd.SelectedPath;
            bool ptsField = target is "ptsGame" or "ptsStrings";
            bool gameField = target is "game" or "ptsGame";
            bool stringsField = target is "strings" or "ptsStrings";
            if ((gameField || stringsField) && ptsField != ActivePresetSlotIsPts) {
                SetInactiveSteamBranchFolders(ptsField, gameField ? folder : null, stringsField ? folder : null);
            }
            else if (gameField) {
                if (!ptsField || IsUsableSteamFolder(folder))
                    ApplyUserSelectedGamePath(
                        folder,
                        docsExplicitlyChanged: false,
                        localExplicitlyChanged: false,
                        stringsExplicitlyChanged: false);
            }
            else if (target == "docs") {
                documentsPath = folder;
                if (_platformManager.CurrentPlatform == GamePlatform.Steam) steamDocsPath = documentsPath;
                else xboxDocsPath = documentsPath;
            }
            else if (target == "localAppData") {
                localAppDataPath = folder;
                if (_platformManager.CurrentPlatform == GamePlatform.Steam) steamLocalPath = localAppDataPath;
                else xboxLocalPath = localAppDataPath;
            }
            else if (stringsField) {
                stringsPath = folder;
                if (_platformManager.CurrentPlatform == GamePlatform.Steam && _platformManager.IsPts) ptsStringsPath = stringsPath;
                else if (_platformManager.CurrentPlatform == GamePlatform.Steam) steamStringsPath = stringsPath;
                else xboxStringsPath = stringsPath;
            }

            SyncAppPaths();
            _modManager.InvalidateModsListCache();
            EnsureAllPrefsIniWritable();
            SaveSettings();
            SendDataToWeb();
        }
    }

    private void HandleImportUserTheme()
    {
        using var ofd = new OpenFileDialog
        {
            Filter = "F76 Theme Package (*.f76theme)|*.f76theme",
            Title = "Import theme package",
        };
        if (ofd.ShowDialog() != DialogResult.OK) return;

        if (!_themePackageLoader.TryInstallPackage(ofd.FileName, out var theme, out var err) || theme == null)
        {
            SendMessageToWeb(System.Text.Json.JsonSerializer.Serialize(new
            {
                type = "THEME_IMPORT_RESULT",
                ok = false,
                error = err ?? "Import failed.",
            }));
            LogError($"[THEMES] Import failed: {err}");
            return;
        }

        SendDataToWeb();
        SendMessageToWeb(System.Text.Json.JsonSerializer.Serialize(new
        {
            type = "THEME_IMPORT_RESULT",
            ok = true,
            themeId = theme.Id,
            displayName = theme.DisplayName,
        }));
        LogActivity($"[THEMES] Imported theme '{theme.DisplayName}' ({theme.Id})");
    }

    private void HandleSaveThemePackage(JsonElement root, CoreWebView2? replyTo = null)
    {
        try
        {
            string mode = "install";
            if (TryGetString(root, "mode", out var modeVal) && !string.IsNullOrWhiteSpace(modeVal))
                mode = modeVal.Trim().ToLowerInvariant();

            if (!root.TryGetProperty("manifest", out var manifestEl) || manifestEl.ValueKind != JsonValueKind.Object)
            {
                PostThemeSaveResult(false, mode, null, null, "Missing manifest.", replyTo);
                return;
            }

            if (!TryGetString(root, "logoDataUrl", out var logoDataUrl) || string.IsNullOrWhiteSpace(logoDataUrl))
            {
                PostThemeSaveResult(false, mode, null, null, "Missing logo.", replyTo);
                return;
            }

            if (!TryDecodeDataUrl(logoDataUrl, out var logoBytes, out var _) || logoBytes == null || logoBytes.Length == 0)
            {
                PostThemeSaveResult(false, mode, null, null, "Could not decode logo image.", replyTo);
                return;
            }

            if (logoBytes.Length > ThemePackageValidator.MaxLogoBytes)
            {
                PostThemeSaveResult(false, mode, null, null, "Logo too large.", replyTo);
                return;
            }

            if (!ThemePackageValidator.TryValidateLogoImage(logoBytes, out var ext, out var logoErr))
            {
                PostThemeSaveResult(false, mode, null, null, logoErr ?? "Invalid logo.", replyTo);
                return;
            }

            byte[]? bannerBytes = null;
            string bannerExt = "";
            if (TryGetString(root, "bannerDataUrl", out var bannerDataUrl) && !string.IsNullOrWhiteSpace(bannerDataUrl))
            {
                if (!TryDecodeDataUrl(bannerDataUrl, out bannerBytes, out var _) || bannerBytes == null || bannerBytes.Length == 0)
                {
                    PostThemeSaveResult(false, mode, null, null, "Could not decode banner image.", replyTo);
                    return;
                }

                if (bannerBytes.Length > ThemePackageValidator.MaxBannerBytes)
                {
                    PostThemeSaveResult(false, mode, null, null, "Banner too large.", replyTo);
                    return;
                }

                if (!ThemePackageValidator.TryValidateLogoImage(bannerBytes, out bannerExt, out var bannerErr))
                {
                    PostThemeSaveResult(false, mode, null, null, bannerErr ?? "Invalid banner.", replyTo);
                    return;
                }
            }

            string manifestJson = manifestEl.GetRawText();
            if (!ThemePackageValidator.TryValidateManifest(manifestJson, out var manifest, out var manErr) || manifest == null)
            {
                PostThemeSaveResult(false, mode, null, null, manErr ?? "Invalid manifest.", replyTo);
                return;
            }

            if (ThemeIds.IsBuiltIn(manifest.Id))
            {
                PostThemeSaveResult(false, mode, null, null,
                    $"Theme id '{manifest.Id}' is reserved for a built-in theme.", replyTo);
                return;
            }

            var packageManifest = new Dictionary<string, object>
            {
                ["formatVersion"] = ThemePackageValidator.FormatVersion,
                ["id"] = manifest.Id,
                ["displayName"] = manifest.DisplayName,
                ["tokens"] = manifest.Tokens.ToDictionary(kv => kv.Key, kv => kv.Value),
                ["logoLayout"] = manifest.LogoLayout,
                ["bannerLayout"] = manifest.BannerLayout,
            };
            string cleanManifestJson = JsonSerializer.Serialize(packageManifest, new JsonSerializerOptions
            {
                WriteIndented = true,
            });

            string fileName = $"{ThemePackageValidator.SanitizeExportFileName(manifest.DisplayName)}.f76theme";
            string? destPath = null;

            if (mode == "export")
            {
                using var sfd = new SaveFileDialog
                {
                    Filter = "F76 Theme Package (*.f76theme)|*.f76theme",
                    Title = "Export theme package",
                    FileName = fileName,
                };
                if (sfd.ShowDialog() != DialogResult.OK)
                    return;
                destPath = sfd.FileName;
                if (!destPath.EndsWith(".f76theme", StringComparison.OrdinalIgnoreCase))
                    destPath += ".f76theme";
            }
            else
            {
                Directory.CreateDirectory(AppPaths.ThemesFolder);
                destPath = Path.Combine(AppPaths.ThemesFolder, fileName);
            }

            WriteThemePackageZip(destPath!, cleanManifestJson, logoBytes, ext, bannerBytes, bannerExt);

            if (mode == "export")
            {
                PostThemeSaveResult(true, mode, manifest.Id, manifest.DisplayName, null, replyTo);
                LogActivity($"[THEMES] Exported theme '{manifest.DisplayName}' to {Path.GetFileName(destPath)}");
                return;
            }

            foreach (var existing in Directory.EnumerateFiles(AppPaths.ThemesFolder, "*.f76theme", SearchOption.TopDirectoryOnly))
            {
                if (string.Equals(existing, destPath, StringComparison.OrdinalIgnoreCase)) continue;
                if (ThemePackageReader.TryRead(existing, out var content, out _)
                    && content != null
                    && content.Id == manifest.Id)
                {
                    try { File.Delete(existing); } catch { }
                }
            }

            _themePackageLoader.ReloadWithResult();
            var installed = _themePackageLoader.GetTheme(manifest.Id);
            if (installed == null)
            {
                PostThemeSaveResult(false, mode, null, null, "Theme saved but failed to reload.", replyTo);
                return;
            }

            uiTheme = NormalizeUiTheme(installed.Id);
            ApplyWindowChromeFromTheme(uiTheme);
            SaveSettings();
            SendDataToWeb();
            LogActivity($"[THEMES] Saved theme '{installed.DisplayName}' ({installed.Id})");

            if (replyTo != null && _themeCreator != null && !_themeCreator.IsDisposed
                && ReferenceEquals(replyTo, _themeCreator.CoreWebView))
            {
                OnThemeCreatorInstallSuccess(installed.Id, installed.DisplayName, replyTo);
            }
            else
            {
                PostThemeSaveResult(true, mode, installed.Id, installed.DisplayName, null, replyTo);
            }
        }
        catch (Exception ex)
        {
            LogError($"[THEMES] Save failed: {ex.Message}");
            PostThemeSaveResult(false, "install", null, null, ex.Message, replyTo);
        }
    }

    private void PostThemeSaveResult(bool ok, string mode, string? themeId, string? displayName, string? error, CoreWebView2? replyTo = null)
    {
        var json = JsonSerializer.Serialize(new
        {
            type = "THEME_SAVE_RESULT",
            ok,
            mode,
            themeId,
            displayName,
            error,
        });
        if (replyTo != null)
        {
            try { replyTo.PostWebMessageAsJson(json); return; }
            catch { }
        }
        SendMessageToWeb(json);
    }

    private static bool TryDecodeDataUrl(string dataUrl, out byte[]? bytes, out string? mime)
    {
        bytes = null;
        mime = null;
        try
        {
            const string prefix = "data:";
            if (!dataUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return false;
            int comma = dataUrl.IndexOf(',');
            if (comma < 0) return false;
            string meta = dataUrl[prefix.Length..comma];
            string payload = dataUrl[(comma + 1)..];
            if (!meta.Contains("base64", StringComparison.OrdinalIgnoreCase))
                return false;
            int semi = meta.IndexOf(';');
            mime = semi > 0 ? meta[..semi] : meta;
            bytes = Convert.FromBase64String(payload);
            return bytes.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static void WriteThemePackageZip(string path, string manifestJson, byte[] logoBytes, string logoExt, byte[]? bannerBytes = null, string bannerExt = "")
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(path)) File.Delete(path);

        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create);
        var manEntry = zip.CreateEntry("manifest.json", System.IO.Compression.CompressionLevel.Optimal);
        using (var sw = new StreamWriter(manEntry.Open(), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            sw.Write(manifestJson);

        var logoName = "logo" + (logoExt.StartsWith('.') ? logoExt : "." + logoExt);
        var logoEntry = zip.CreateEntry(logoName, System.IO.Compression.CompressionLevel.Optimal);
        using (var ls = logoEntry.Open())
            ls.Write(logoBytes, 0, logoBytes.Length);

        if (bannerBytes != null && bannerBytes.Length > 0 && !string.IsNullOrEmpty(bannerExt))
        {
            var bannerName = "banner" + (bannerExt.StartsWith('.') ? bannerExt : "." + bannerExt);
            var bannerEntry = zip.CreateEntry(bannerName, System.IO.Compression.CompressionLevel.Optimal);
            using var bs = bannerEntry.Open();
            bs.Write(bannerBytes, 0, bannerBytes.Length);
        }
    }

    private void HandleOpenThemesFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.ThemesFolder);
            Process.Start(new ProcessStartInfo(AppPaths.ThemesFolder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            LogError($"[THEMES] Could not open Themes folder: {ex.Message}");
        }
    }

    private void HandleReloadUserThemes()
    {
        var result = _themePackageLoader.ReloadWithResult();
        SendDataToWeb();
        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "THEME_RELOAD_RESULT",
            themesFolder = result.ThemesFolder,
            loaded = result.Loaded.Select(t => new { id = t.Id, displayName = t.DisplayName, fileName = t.FileName }).ToArray(),
            rejected = result.Rejected.Select(t => new { fileName = t.FileName, error = t.Error }).ToArray(),
        }));
        LogActivity($"[THEMES] Reloaded {result.Loaded.Count} theme(s), {result.Rejected.Count} rejected.");
    }

    private void HandleDeleteUserTheme(string themeId)
    {
        void PostResult(bool ok, string? displayName, string? error) =>
            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "THEME_DELETE_RESULT",
                ok,
                themeId,
                displayName,
                activeTheme = uiTheme,
                error,
            }));

        try
        {
            themeId = (themeId ?? "").Trim();
            var theme = _themePackageLoader.GetTheme(themeId);
            if (theme == null || ThemeIds.IsBuiltIn(themeId))
            {
                PostResult(false, null, "Only custom themes can be deleted.");
                return;
            }

            var toDelete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(theme.SourceFile) && File.Exists(theme.SourceFile))
                toDelete.Add(theme.SourceFile);
            if (Directory.Exists(AppPaths.ThemesFolder))
            {
                foreach (var file in Directory.EnumerateFiles(AppPaths.ThemesFolder, "*.f76theme", SearchOption.TopDirectoryOnly))
                {
                    if (ThemePackageReader.TryRead(file, out var content, out _) && content?.Id == themeId)
                        toDelete.Add(file);
                }
            }

            foreach (var file in toDelete)
                File.Delete(file);

            try
            {
                var cacheDir = Path.Combine(AppPaths.ThemesCacheFolder, themeId);
                if (Directory.Exists(cacheDir)) Directory.Delete(cacheDir, true);
            }
            catch (Exception ex)
            {
                LogError($"[THEMES] Could not clear cache for '{themeId}': {ex.Message}");
            }

            _themePackageLoader.ReloadWithResult();

            if (string.Equals(uiTheme, themeId, StringComparison.Ordinal))
            {
                uiTheme = NormalizeUiTheme(null);
                ApplyWindowChromeFromTheme(uiTheme);
                SaveSettings();
            }

            SendDataToWeb();
            PostResult(true, theme.DisplayName, null);
            LogActivity($"[THEMES] Deleted theme '{theme.DisplayName}' ({themeId}), {toDelete.Count} package file(s).");
        }
        catch (Exception ex)
        {
            LogError($"[THEMES] Delete failed for '{themeId}': {ex.Message}");
            PostResult(false, null, ex.Message);
        }
    }

    private void HandleBrowseExecutable(string target, string? requestedPath)
    {
        using var ofd = new OpenFileDialog
        {
            Filter = "Executable (*.exe)|*.exe|All files (*.*)|*.*",
            Title = target == "rarToolExe"
                ? "Select WinRAR (WinRAR.exe) or UnRAR.exe / Rar.exe / 7z.exe"
                : "Select 7-Zip (7z.exe)"
        };
        string? hint = !string.IsNullOrWhiteSpace(requestedPath) ? requestedPath.Trim() : null;
        if (!string.IsNullOrEmpty(hint))
        {
            try
            {
                if (File.Exists(hint))
                {
                    ofd.InitialDirectory = Path.GetDirectoryName(hint);
                    ofd.FileName = Path.GetFileName(hint);
                }
                else if (Directory.Exists(hint))
                {
                    ofd.InitialDirectory = hint;
                }
            }
            catch { }
        }

        if (ofd.ShowDialog() != DialogResult.OK) return;

        string selected = ofd.FileName;
        if (target == "sevenZipExe")
            sevenZipPath = selected;
        else if (target == "rarToolExe")
            rarExtractorPath = selected;
        else
            return;

        SaveSettings();
        SyncAppPaths();
        SendDataToWeb();
    }

    private void RefreshConflictCount(bool showModal = false, bool sendDataUpdate = true, bool quickSync = false)
    {
        Task.Run(() => {
            try {
                SyncAppPaths(quick: quickSync);
                
                var enabledModPaths = _modManager.GetEnabledModPaths();
#if DEBUG
                LogActivity($"[UI] Enabled Mod Paths for Scan: {string.Join(", ", enabledModPaths.Select(Path.GetFileName))}");
#endif
                var searchPaths = new List<string> { AppPaths.DataPath };
                
                LogActivity($"[UI] Refreshing conflict count for {enabledModPaths.Count} enabled mods.");
                
                var conflicts = _conflictManager.DetectConflicts(enabledModPaths, searchPaths);
                var realCount = conflicts?.Count(c =>
                    !string.Equals(c.Status, "identical", StringComparison.OrdinalIgnoreCase)) ?? 0;
                if (showModal && realCount > 0) {
                    var enabledMods = ResolveActivePresetDeployList();
                    var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
                    SendMessageToWeb(JsonSerializer.Serialize(new {
                        type = "conflicts_found",
                        conflicts = conflicts,
                        identicalDuplicates = conflicts?.Count(c => string.Equals(c.Status, "identical", StringComparison.OrdinalIgnoreCase)) ?? 0,
                        requestedMods = enabledMods,
                        isFromDeploy = false
                    }, options));
                }
                
                if (sendDataUpdate) SendDataToWeb();
            } catch (Exception ex) {
                LogError($"RefreshConflictCount Error: {ex.Message}");
            }
        });
    }

    private void HandleNexusResolveModLink(JsonElement root)
    {
        long modId = 0;
        string url = "";
        if (TryGetInt64(root, "modId", out var mid) && mid > 0)
            modId = mid;
        if (TryGetString(root, "url", out var urlVal) && !string.IsNullOrWhiteSpace(urlVal))
            url = urlVal.Trim();
        long? currentFileId = null;
        if (TryGetInt64(root, "fileId", out var fidVal) && fidVal > 0)
            currentFileId = fidVal;
        string? currentVersion = null;
        if (TryGetString(root, "version", out var verVal) && !string.IsNullOrWhiteSpace(verVal))
            currentVersion = verVal.Trim();

        if (modId <= 0 && !string.IsNullOrWhiteSpace(url))
        {
            var m = System.Text.RegularExpressions.Regex.Match(
                url,
                @"nexusmods\.com/fallout76/mods/(\d+)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success && long.TryParse(m.Groups[1].Value, out var fromUrl) && fromUrl > 0)
                modId = fromUrl;
        }

        Task.Run(async () =>
        {
            try
            {
                if (_nexusManager == null || !nexusLoggedIn)
                {
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "NEXUS_RESOLVE_MOD_LINK_RESULT",
                        ok = false,
                        error = "Not logged in to Nexus Mods."
                    }));
                    return;
                }

                if (modId <= 0)
                {
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "NEXUS_RESOLVE_MOD_LINK_RESULT",
                        ok = false,
                        error = "Enter a Nexus mod ID or URL first."
                    }));
                    return;
                }

                var resolved = await _nexusManager.ResolveModLinkAsync(modId, currentFileId, currentVersion);
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "NEXUS_RESOLVE_MOD_LINK_RESULT",
                    ok = resolved.Ok,
                    error = resolved.Error,
                    nexusModId = resolved.NexusModId,
                    nexusFileId = resolved.NexusFileId,
                    nexusFileVersion = resolved.NexusFileVersion,
                    fileName = resolved.FileName,
                    nexusFileUploaded = resolved.NexusFileUploaded,
                    url = resolved.Url,
                    hasUpdate = resolved.HasUpdate
                }));
            }
            catch (Exception ex)
            {
                LogError($"[NEXUS] Resolve mod link failed: {ex.Message}");
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "NEXUS_RESOLVE_MOD_LINK_RESULT",
                    ok = false,
                    error = ex.Message
                }));
            }
        });
    }

    private void HandleNexusLogin()
    {
        if (!NexusManager.IsSsoAvailable)
        {
            SendStatusMessage(
                "error",
                "Nexus Mods sign-in is not available until this application is registered with Nexus Mods.",
                "nexus_auth_unavailable");
            return;
        }

        if (_nexusManager != null)
            Task.Run(async () => await _nexusManager.ConnectSSO());
    }

    private void HandleNexusLogout()
    {
        nexusLoggedIn = false;
        NexusCredentialStore.Clear();
        InitializeNexusManager(null);
        SaveSettings();
        SanitizeProfileCredentialSettings();
        SendStatusMessage("success", "Logged out of Nexus Mods.", "nexus_logout_success");
        SendDataToWeb();
    }

    private void HandleBackupIni() 
    {
        try {
            string backupsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Backups");
            if (!Directory.Exists(backupsDir)) Directory.CreateDirectory(backupsDir);

            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string customSrc = AppPaths.CustomIniPath;
            string prefsSrc = AppPaths.PrefsIniPath;

            bool anyBackedUp = false;

            if (File.Exists(customSrc)) {
                File.Copy(customSrc, Path.Combine(backupsDir, $"{Path.GetFileNameWithoutExtension(customSrc)}_{ts}.ini"));
                anyBackedUp = true;
            }
            if (File.Exists(prefsSrc)) {
                File.Copy(prefsSrc, Path.Combine(backupsDir, $"{Path.GetFileNameWithoutExtension(prefsSrc)}_{ts}.ini"));
                anyBackedUp = true;
            }

            if (anyBackedUp)
            {
                SendStatusMessage("success", "INIs backed up to /Backups folder.", "inis_backed_up");
                HandleListBackups();
            }
            else SendStatusMessage("error", "No INI files found to backup.", "no_ini_found");
        } catch (Exception ex) {
            LogError($"Backup INI Failed: {ex.Message}");
            SendStatusMessage("error", "Backup failed.", "backup_failed");
        }
    }

    private static string SanitizeConfigBackupEntryName(string relativeKey)
    {
        string s = (relativeKey ?? "").Replace('\\', '/').Trim().TrimStart('/');
        s = s.Replace("/", "_");
        foreach (char c in Path.GetInvalidFileNameChars())
            s = s.Replace(c, '_');
        if (string.IsNullOrWhiteSpace(s)) return "unknown";
        return s.Length > 200 ? s.Substring(s.Length - 200) : s;
    }

    private void HandleBackupConfigs()
    {
        try
        {
            string platformLabel = _platformManager.GetPlatformLabel();
            if (string.IsNullOrWhiteSpace(platformLabel)) platformLabel = "Unknown";

            string backupsRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Backups", "Configs", platformLabel);
            Directory.CreateDirectory(backupsRoot);

            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string destDir = Path.Combine(backupsRoot, $"ConfigsBackup_{ts}");
            Directory.CreateDirectory(destDir);

            var mods = SafeGetRealMods();
            int backedUp = 0;
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var m in mods)
            {
                string originalName = (string)((dynamic)m).originalName;
                if (string.IsNullOrWhiteSpace(originalName)) continue;

                string lower = originalName.ToLowerInvariant();
                if (!ConfigFileMerger.IsLooseConfigExtension(Path.GetExtension(lower)))
                    continue;

                string src = _modManager.ResolveListKeyToFullPath(originalName);
                if (string.IsNullOrWhiteSpace(src) || !File.Exists(src)) continue;

                string baseName = SanitizeConfigBackupEntryName(originalName);
                string ext = Path.GetExtension(baseName);
                string stem = string.IsNullOrEmpty(ext) ? baseName : baseName[..^ext.Length];
                string destFile = baseName;
                int n = 1;
                while (usedNames.Contains(destFile))
                {
                    destFile = string.IsNullOrEmpty(ext) ? $"{stem}_{n}" : $"{stem}_{n}{ext}";
                    n++;
                }
                usedNames.Add(destFile);

                File.Copy(src, Path.Combine(destDir, destFile), overwrite: false);
                backedUp++;
            }

            if (backedUp == 0)
            {
                try { if (Directory.Exists(destDir)) Directory.Delete(destDir, true); } catch { }
                SendStatusMessage("error", "No config files found to backup.", "no_config_files_to_backup");
                return;
            }

            string manifest = $"Platform: {platformLabel}{Environment.NewLine}Created (local): {DateTime.Now:u}{Environment.NewLine}";
            File.WriteAllText(Path.Combine(destDir, "README.txt"), manifest);

            SendStatusMessage("success",
                $"Backed up {backedUp} config file(s) to Backups/Configs/{platformLabel}/.",
                "configs_backed_up");
            HandleListBackups();
        }
        catch (Exception ex)
        {
            LogError($"Backup Configs failed: {ex.Message}");
            SendStatusMessage("error", "Config backup failed.", "configs_backup_failed");
        }
    }

    private static bool IsConfigListKey(string originalName)
    {
        return ConfigFileMerger.IsRootLooseConfigPath(originalName);
    }

    private static bool IsProtectedCoreConfigKey(string originalName) =>
        AppPaths.IsProtectedCoreIniListKey(originalName);

    private void HandleDeleteAllConfigs()
    {
        Task.Run(() =>
        {
            try
            {
                SyncAppPaths();
                var allMods = _modManager.GetModsList();
                var configMods = allMods
                    .Where(m => !string.IsNullOrWhiteSpace(m.originalName))
                    .Where(m => IsConfigListKey(m.originalName))
                    .Where(m => !IsProtectedCoreConfigKey(m.originalName))
                    .GroupBy(m => m.originalName, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToList();

                if (activeProfile != "Default Profile")
                {
                    var p = profiles.FirstOrDefault(x => x.Name == activeProfile);
                    if (p == null)
                    {
                        this.Invoke(() => SendStatusMessage("info", "No config files to delete.", "delete_all_configs_none"));
                        return;
                    }

                    p.ProfileMods ??= new List<string>();
                    p.EnabledMods ??= new List<string>();
                    var allowed = new HashSet<string>(p.ProfileMods, StringComparer.OrdinalIgnoreCase);

                    var profileConfigs = configMods
                        .Where(m => ProfileAllowsMod(allowed, m.originalName))
                        .ToList();

                    if (profileConfigs.Count == 0)
                    {
                        this.Invoke(() => SendStatusMessage("info", "No config files to delete.", "delete_all_configs_none"));
                        return;
                    }

                    LogActivity($"[RCV-DELETE-ALL-CONFIGS] Removing {profileConfigs.Count} config file(s) from profile '{activeProfile}'.");

                    foreach (var m in profileConfigs)
                    {
                        if (string.Equals(m.status, "enabled", StringComparison.OrdinalIgnoreCase))
                        {
                            _modManager.ToggleModEnabled(m.originalName, false, out _);
                        }
                        p.ProfileMods.RemoveAll(x =>
                            ProfileAllowsMod(new HashSet<string> { x }, m.originalName) ||
                            string.Equals(NormalizeProfileModPath(x), NormalizeProfileModPath(m.originalName), StringComparison.OrdinalIgnoreCase));
                        p.EnabledMods.RemoveAll(x =>
                            ProfileAllowsMod(new HashSet<string> { x }, m.originalName) ||
                            string.Equals(NormalizeProfileModPath(x), NormalizeProfileModPath(m.originalName), StringComparison.OrdinalIgnoreCase));
                    }
                    SaveProfiles();

                    int removedCount = profileConfigs.Count;
                    this.Invoke(() =>
                    {
                        RefreshConflictCount();
                        SendDataToWeb();
                        SendStatusMessage(
                            "success",
                            $"Removed {removedCount} config file{(removedCount == 1 ? "" : "s")} from profile.",
                            "removed_all_configs_from_profile",
                            new object[] { removedCount });
                    });
                    return;
                }

                EnsureModPresetsInitialized();
                var presets = LoadModPresetsDictionary();
                string activePresetName = string.IsNullOrWhiteSpace(activeModPreset) ? DefaultModPresetName : activeModPreset;
                presets.TryGetValue(activePresetName, out var activePresetState);

                var otherPresetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in presets)
                {
                    if (string.Equals(kvp.Key, activePresetName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (kvp.Value?.Mods == null) continue;
                    foreach (var m in kvp.Value.Mods)
                    {
                        string k = NormalizePresetModKey(m);
                        if (!string.IsNullOrWhiteSpace(k)) otherPresetKeys.Add(k);
                    }
                }

                var activePresetKeys = new HashSet<string>(
                    (activePresetState?.Mods ?? new List<string>())
                        .Select(NormalizePresetModKey)
                        .Where(k => !string.IsNullOrWhiteSpace(k)),
                    StringComparer.OrdinalIgnoreCase);

                var targetConfigs = configMods
                    .Where(m => activePresetKeys.Count == 0 || activePresetKeys.Contains(NormalizePresetModKey(m.originalName)))
                    .ToList();

                if (targetConfigs.Count == 0)
                {
                    this.Invoke(() => SendStatusMessage("info", "No config files to delete.", "delete_all_configs_none"));
                    return;
                }

                LogActivity($"[RCV-DELETE-ALL-CONFIGS] Processing {targetConfigs.Count} config file(s) in preset '{activePresetName}'.");

                int deletedCount = 0;
                int removedFromPresetCount = 0;
                bool profilesDirty = false;
                bool presetsDirty = false;
                foreach (var m in targetConfigs)
                {
                    string name = m.originalName;
                    string key = NormalizePresetModKey(name);

                    if (activePresetState != null && !string.IsNullOrWhiteSpace(key))
                    {
                        activePresetState.Mods ??= new List<string>();
                        activePresetState.Enabled ??= new List<string>();
                        int bm = activePresetState.Mods.Count;
                        int be = activePresetState.Enabled.Count;
                        activePresetState.Mods.RemoveAll(x => string.Equals(NormalizePresetModKey(x), key, StringComparison.OrdinalIgnoreCase));
                        activePresetState.Enabled.RemoveAll(x => string.Equals(NormalizePresetModKey(x), key, StringComparison.OrdinalIgnoreCase));
                        if (activePresetState.Mods.Count != bm || activePresetState.Enabled.Count != be)
                            presetsDirty = true;
                    }

                    if (!string.IsNullOrWhiteSpace(key) && otherPresetKeys.Contains(key))
                    {
                        if (string.Equals(m.status, "enabled", StringComparison.OrdinalIgnoreCase))
                        {
                            _modManager.ToggleModEnabled(name, false, out _);
                            SyncProfileModsAfterToggle(name, false);
                        }
                        removedFromPresetCount++;
                    }
                    else
                    {
                        foreach (var p in profiles)
                        {
                            if (p == null) continue;
                            p.ProfileMods ??= new List<string>();
                            p.EnabledMods ??= new List<string>();
                            int beforeProfile = p.ProfileMods.Count;
                            int beforeEnabled = p.EnabledMods.Count;
                            p.ProfileMods.RemoveAll(x =>
                                ProfileAllowsMod(new HashSet<string> { x }, name) ||
                                string.Equals(NormalizeProfileModPath(x), NormalizeProfileModPath(name), StringComparison.OrdinalIgnoreCase));
                            p.EnabledMods.RemoveAll(x =>
                                ProfileAllowsMod(new HashSet<string> { x }, name) ||
                                string.Equals(NormalizeProfileModPath(x), NormalizeProfileModPath(name), StringComparison.OrdinalIgnoreCase));
                            if (p.ProfileMods.Count != beforeProfile || p.EnabledMods.Count != beforeEnabled)
                                profilesDirty = true;
                        }
                        _modManager.DeleteMod(name);
                        deletedCount++;
                    }
                }
                if (presetsDirty) PersistModPresets(presets);
                if (profilesDirty) SaveProfiles();

                this.Invoke(() =>
                {
                    RefreshConflictCount();
                    SendDataToWeb();
                    if (deletedCount == 0 && removedFromPresetCount > 0)
                    {
                        SendStatusMessage(
                            "success",
                            $"Removed {removedFromPresetCount} config file{(removedFromPresetCount == 1 ? "" : "s")} from preset '{activePresetName}'.",
                            "removed_all_configs_from_preset",
                            new object[] { removedFromPresetCount, activePresetName });
                    }
                    else
                    {
                        SendStatusMessage(
                            "success",
                            $"Deleted {deletedCount} config file{(deletedCount == 1 ? "" : "s")}.",
                            "delete_all_configs_success",
                            new object[] { deletedCount });
                    }
                });
            }
            catch (Exception ex)
            {
                LogError($"[DELETE_ALL_CONFIGS_FAIL] {ex.Message}");
                this.Invoke(() => SendStatusMessage(
                    "error",
                    $"Delete all configs failed: {ex.Message}",
                    "delete_all_configs_failed",
                    new object[] { ex.Message }));
            }
        });
    }

    private void HandleBackupMods()
    {
        Task.Run(() =>
        {
            string? zipPath = null;
            try
            {
                SyncAppPaths();

                string backupsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Backups");
                Directory.CreateDirectory(backupsDir);

                string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                zipPath = Path.Combine(backupsDir, $"ModsBackup_{ts}.zip");
                int backedUpCount = 0;
                int skippedCount = 0;

                var modEntries = _modManager.CollectModsBackupEntries();
                var addedEntryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    foreach (var (sourcePath, entryName) in modEntries)
                    {
                        if (!addedEntryNames.Add(entryName))
                        {
                            skippedCount++;
                            continue;
                        }

                        try
                        {
                            archive.CreateEntryFromFile(sourcePath, entryName, CompressionLevel.Optimal);
                            backedUpCount++;
                        }
                        catch (Exception fileEx)
                        {
                            skippedCount++;
                            LogError($"[BACKUP] Skipped '{sourcePath}': {fileEx.Message}");
                        }
                    }

                    backedUpCount += AddOptionalFileToArchive(archive, AppPaths.ModsMetadataFile, "Settings/mods.json");
                    backedUpCount += AddOptionalFileToArchive(archive, AppPaths.ProfilesFile, "Profiles/profiles.json");

                    try
                    {
                        string presetsJson = GetModPresetsBackupJson();
                        var entry = archive.CreateEntry("Settings/presets.json", CompressionLevel.Optimal);
                        using var writer = new StreamWriter(entry.Open());
                        writer.Write(presetsJson);
                        backedUpCount++;
                    }
                    catch (Exception presetsEx)
                    {
                        LogError($"[BACKUP] Failed to write presets.json: {presetsEx.Message}");
                    }
                }

                if (backedUpCount > 0)
                {
                    if (skippedCount > 0)
                        LogActivity($"[BACKUP] Mods backup completed with {skippedCount} skipped file(s).");
                    SendStatusMessage("success", "Mods backed up to /Backups folder.", "mods_backed_up");
                    try { HandleListBackups(); } catch (Exception listEx) { LogError($"[BACKUP] List refresh failed: {listEx.Message}"); }
                }
                else
                {
                    if (zipPath != null && File.Exists(zipPath)) File.Delete(zipPath);
                    SendStatusMessage("error", "No mod files found to backup.", "no_mod_files_found");
                }
            }
            catch (Exception ex)
            {
                LogError($"Backup Mods Failed: {ex.Message}");
                try
                {
                    if (zipPath != null && File.Exists(zipPath)) File.Delete(zipPath);
                }
                catch { }
                SendStatusMessage("error", "Mods backup failed.", "mods_backup_failed");
            }
        });
    }

    private int AddFilteredFilesToArchive(ZipArchive archive, string sourceDirectory, string archiveDirectory, HashSet<string> allowedExtensions, bool recursive)
    {
        if (string.IsNullOrWhiteSpace(sourceDirectory) || !Directory.Exists(sourceDirectory)) return 0;

        int added = 0;
        var searchOption = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        foreach (var filePath in Directory.GetFiles(sourceDirectory, "*.*", searchOption))
        {
            if (!allowedExtensions.Contains(Path.GetExtension(filePath))) continue;

            string relativePath = Path.GetRelativePath(sourceDirectory, filePath).Replace("\\", "/");
            string entryName = $"{archiveDirectory}/{relativePath}";
            archive.CreateEntryFromFile(filePath, entryName, CompressionLevel.Optimal);
            added++;
        }

        return added;
    }

    private int AddOptionalFileToArchive(ZipArchive archive, string sourceFilePath, string archiveEntryName)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath)) return 0;
        archive.CreateEntryFromFile(sourceFilePath, archiveEntryName, CompressionLevel.Optimal);
        return 1;
    }

    private void HandleResetConfig() 
    {
        try {
            if (File.Exists(settingsPath)) File.Delete(settingsPath);
            LoadSettings();
            SyncAppPaths();
            SendStatusMessage("success", "Configuration reset to defaults.", "config_reset");
            SendDataToWeb(); 
        } catch (Exception ex) {
            SendStatusMessage("error", $"Reset failed: {ex.Message}", "reset_failed", new object[] { ex.Message });
        }
    }

    private void HandleClearErrorLog()
    {
        if (this.InvokeRequired)
        {
            this.Invoke(HandleClearErrorLog);
            return;
        }
        try
        {
            var dir = Path.GetDirectoryName(logErrorPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(logErrorPath, string.Empty);
            LogActivity("[LOGS] Error log cleared by user.");
            SendDataToWeb();
            NotifyLogsPopoutData();
        }
        catch (Exception ex)
        {
            LogError($"[LOGS] Failed to clear error log: {ex.Message}");
        }
    }

    private async Task HandleClearCacheTask() 
    { 
        if (this.InvokeRequired) { this.Invoke(async () => await HandleClearCacheTask()); return; }
        if (webView?.CoreWebView2 != null) {
            await webView.CoreWebView2.Profile.ClearBrowsingDataAsync(); 
            SendStatusMessage("success", "Application cache cleared.", "cache_cleared");
        }
    }
    
    private static string ResolveDataDirFromGamePath(string gamePathValue)
    {
        if (string.IsNullOrWhiteSpace(gamePathValue)) return "";
        return gamePathValue.EndsWith("Data", StringComparison.OrdinalIgnoreCase)
            ? gamePathValue
            : Path.Combine(gamePathValue, "Data");
    }

    private static string ResolveGameRootFromGamePath(string gamePathValue)
    {
        if (string.IsNullOrWhiteSpace(gamePathValue)) return "";
        try
        {
            return gamePathValue.EndsWith("Data", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFullPath(Path.Combine(gamePathValue, ".."))
                : Path.GetFullPath(gamePathValue.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }
        catch { return ""; }
    }

    private (string data, string strings, string gameRoot, string docs, string prefix) ResolvePlatformModLocation(GamePlatform platform)
    {
        bool isXboxPlat = platform == GamePlatform.Xbox;
        string prefix = isXboxPlat ? "Project76" : "Fallout76";
        string folder = isXboxPlat ? "Xbox" : "Steam";
        string docs = isXboxPlat
            ? (string.IsNullOrWhiteSpace(xboxDocsPath) ? documentsPath : xboxDocsPath)
            : (string.IsNullOrWhiteSpace(steamDocsPath) ? documentsPath : steamDocsPath);

        if (virtualModMode)
        {
            string baseStaging = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Managed Staging", folder);
            string vData = Path.Combine(baseStaging, "Data");
            return (vData, Path.Combine(vData, "Strings"), Path.Combine(baseStaging, "GameRoot"), docs, prefix);
        }

        bool isCurrent = _platformManager.CurrentPlatform == platform;
        string gp = isCurrent ? gamePath : (isXboxPlat ? xboxGamePath : steamGamePath);
        string data = ResolveDataDirFromGamePath(gp);
        string gameRoot = ResolveGameRootFromGamePath(gp);
        string sp = isCurrent ? stringsPath : (isXboxPlat ? xboxStringsPath : steamStringsPath);
        if (string.IsNullOrWhiteSpace(sp) && !string.IsNullOrEmpty(data)) sp = Path.Combine(data, "Strings");
        return (data, sp, gameRoot, docs, prefix);
    }

    private int MergeArchiveIniEntries(string srcDocs, string srcPrefix, string dstDocs, string dstPrefix)
    {
        if (string.IsNullOrWhiteSpace(srcDocs) || string.IsNullOrWhiteSpace(dstDocs)) return 0;
        string srcCustom = Path.Combine(srcDocs, $"{srcPrefix}Custom.ini");
        string dstCustom = Path.Combine(dstDocs, $"{dstPrefix}Custom.ini");
        if (!File.Exists(srcCustom)) return 0;

        int added = 0;
        foreach (var key in new[] { "sResourceArchive2List", "sResourceIndexFileList" })
        {
            string srcVal = _configManager.ReadIniValue(srcCustom, "Archive", key) ?? "";
            if (string.IsNullOrWhiteSpace(srcVal)) continue;
            string dstVal = _configManager.ReadIniValue(dstCustom, "Archive", key) ?? "";

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in dstVal.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (seen.Add(entry)) result.Add(entry);

            int addedThisKey = 0;
            foreach (var entry in srcVal.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (_modManager.IsVanillaModFile(entry)) continue;
                if (seen.Add(entry)) { result.Add(entry); added++; addedThisKey++; }
            }

            if (addedThisKey > 0)
            {
                _configManager.UpdateBothInis("Archive", key, string.Join(",", result),
                    overrideDocsPath: dstDocs, onlyCustom: true, overridePrefix: dstPrefix);
            }
        }
        return added;
    }

    private static bool IsFallout76Running()
    {
        return Process.GetProcessesByName("Fallout76").Length > 0
            || Process.GetProcessesByName("Project76_GamePass").Length > 0;
    }

    private const string InstallLive = "live";
    private const string InstallPts = "pts";
    private const string InstallXbox = "xbox";

    private string GetCurrentInstallId()
    {
        if (_platformManager.CurrentPlatform == GamePlatform.Xbox) return InstallXbox;
        return _platformManager.IsPts ? InstallPts : InstallLive;
    }

    private string GetLegacyOtherInstallId(string current) => current switch
    {
        InstallLive => InstallXbox,
        InstallPts => InstallLive,
        _ => steamPtsActive ? InstallPts : InstallLive,
    };

    private static string NormalizeInstallId(string? id)
    {
        string v = (id ?? "").Trim().ToLowerInvariant();
        return v switch
        {
            "live" or "steam" or "steam-live" => InstallLive,
            "pts" or "steam-pts" => InstallPts,
            "xbox" => InstallXbox,
            _ => "",
        };
    }

    private static string GetInstallLabel(string id) => id switch
    {
        InstallPts => "Steam PTS",
        InstallXbox => "Xbox",
        _ => "Steam Live",
    };

    private bool IsXboxPathAvailable()
    {
        if (_platformManager.CurrentPlatform == GamePlatform.Xbox) return true;
        if (virtualModMode) return true;
        return !string.IsNullOrWhiteSpace(xboxGamePath) && Directory.Exists(xboxGamePath);
    }

    private bool IsLivePathAvailable()
    {
        if (GetCurrentInstallId() == InstallLive) return true;
        return !string.IsNullOrWhiteSpace(steamGamePath) && Directory.Exists(steamGamePath);
    }

    private (string data, string strings, string gameRoot, string docs, string prefix, string metaFile) ResolveInstallLocation(string id)
    {
        bool isXbox = id == InstallXbox;
        bool isPts = id == InstallPts;
        bool isCurrent = GetCurrentInstallId() == id;
        string prefix = isXbox ? "Project76" : "Fallout76";
        string metaFile = isPts ? AppPaths.PtsModsMetadataFile : AppPaths.LiveModsMetadataFile;

        string docs;
        if (isXbox)
        {
            docs = isCurrent ? documentsPath : (string.IsNullOrWhiteSpace(xboxDocsPath) ? documentsPath : xboxDocsPath);
        }
        else
        {
            string steamDocs = _platformManager.CurrentPlatform == GamePlatform.Steam
                ? documentsPath
                : (string.IsNullOrWhiteSpace(steamDocsPath) ? _platformManager.GetDefaultDocumentsPath() : steamDocsPath);
            docs = isPts == steamPtsActive ? steamDocs : AppPaths.IniSnapshotFolder(isPts);
        }

        if (virtualModMode)
        {
            string folder = isXbox ? "Xbox" : (isPts ? "Steam PTS" : "Steam");
            string baseStaging = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Managed Staging", folder);
            string vData = Path.Combine(baseStaging, "Data");
            return (vData, Path.Combine(vData, "Strings"), Path.Combine(baseStaging, "GameRoot"), docs, prefix, metaFile);
        }

        string gp;
        string sp;
        if (isCurrent)
        {
            gp = gamePath;
            sp = stringsPath;
        }
        else if (isXbox)
        {
            gp = xboxGamePath;
            sp = xboxStringsPath;
        }
        else if (isPts)
        {
            gp = string.IsNullOrWhiteSpace(ptsGamePath) ? _platformManager.GetDefaultPtsGamePath() : ptsGamePath;
            sp = ptsStringsPath;
        }
        else
        {
            gp = steamGamePath;
            sp = steamStringsPath;
        }

        string data = ResolveDataDirFromGamePath(gp);
        string gameRoot = ResolveGameRootFromGamePath(gp);
        if (string.IsNullOrWhiteSpace(sp) && !string.IsNullOrEmpty(data)) sp = Path.Combine(data, "Strings");
        return (data, sp, gameRoot, docs, prefix, metaFile);
    }

    private void HandleCopyModToInstall(string modKey, string rawTarget)
    {
        try
        {
            if (IsFallout76Running())
            {
                SendStatusMessage("warning",
                    "Close Fallout 76 before transferring mods — its files are locked while the game is running.",
                    "transfer_mods_game_running");
                return;
            }

            string sourceId = GetCurrentInstallId();
            string targetId = NormalizeInstallId(rawTarget);
            if (string.IsNullOrWhiteSpace(modKey) || string.IsNullOrEmpty(targetId) || sourceId == targetId)
            {
                SendStatusMessage("warning", "Pick two different installs to copy between.", "transfer_same_install");
                return;
            }

            SyncAppPaths();
            string normalizedKey = modKey.Trim().Replace('\\', '/');
            string dstLabel = GetInstallLabel(targetId);

            // Creation / Bundle key between Steam Live and Steam PTS
            if (normalizedKey.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase) &&
                ((sourceId == InstallLive && targetId == InstallPts) || (sourceId == InstallPts && targetId == InstallLive)))
            {
                HandleTransferCreation(normalizedKey, targetId == InstallPts ? "pts" : "live");
                return;
            }

            if (targetId == InstallPts)
                EnsurePtsSeededForTransfer();

            var src = ResolveInstallLocation(sourceId);
            var dst = ResolveInstallLocation(targetId);

            if (string.IsNullOrWhiteSpace(dst.data))
            {
                SendStatusMessage("error",
                    $"The {dstLabel} install path isn't set. Configure it in Settings, then try again.",
                    "transfer_mods_no_path", new object[] { dstLabel });
                return;
            }

            var relKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string displayName = Path.GetFileName(normalizedKey);
            if (!string.IsNullOrWhiteSpace(src.metaFile) && File.Exists(src.metaFile))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(src.metaFile));
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in doc.RootElement.EnumerateObject())
                        {
                            if (!string.Equals(prop.Name.Replace('\\', '/'), normalizedKey, StringComparison.OrdinalIgnoreCase))
                                continue;
                            if (prop.Value.ValueKind == JsonValueKind.Object)
                            {
                                if (prop.Value.TryGetProperty("Name", out var nEl) && nEl.ValueKind == JsonValueKind.String)
                                {
                                    var n = nEl.GetString();
                                    if (!string.IsNullOrWhiteSpace(n)) displayName = n;
                                }
                                if (prop.Value.TryGetProperty("Files", out var fEl) && fEl.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var f in fEl.EnumerateArray())
                                    {
                                        var s = f.ValueKind == JsonValueKind.String ? f.GetString() : null;
                                        if (!string.IsNullOrWhiteSpace(s)) relKeys.Add(s.Trim().Replace('\\', '/'));
                                    }
                                }
                                if (prop.Value.TryGetProperty("Directories", out var dEl) && dEl.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var d in dEl.EnumerateArray())
                                    {
                                        var s = d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                                        if (!string.IsNullOrWhiteSpace(s)) relKeys.Add(s.Trim().Replace('\\', '/'));
                                    }
                                }
                            }
                            break;
                        }
                    }
                }
                catch { }
            }
            if (relKeys.Count == 0)
                relKeys.Add(normalizedKey);

            int copied = 0;
            var copiedKeys = new List<string>();
            Directory.CreateDirectory(dst.data);

            foreach (var rawKey in relKeys)
            {
                string key = rawKey.TrimStart('/');
                if (key.StartsWith("GameRoot/", StringComparison.OrdinalIgnoreCase))
                {
                    string rel = key.Substring("GameRoot/".Length);
                    string srcFile = Path.Combine(src.gameRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(srcFile))
                        srcFile = ModManager.GetDisabledGameRootFilePath(rel);
                    if (File.Exists(srcFile) && !string.IsNullOrWhiteSpace(dst.gameRoot))
                    {
                        string dstFile = Path.Combine(dst.gameRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
                        File.Copy(srcFile, dstFile, true);
                        copied++;
                        copiedKeys.Add(key);
                    }
                    continue;
                }

                if (key.StartsWith("Bundles/", StringComparison.OrdinalIgnoreCase))
                {
                    string fileName = Path.GetFileName(key);
                    string? srcBundle = null;
                    try { srcBundle = _modManager.ResolveArchiveOnDisk(key); } catch { }
                    if (!string.IsNullOrEmpty(srcBundle) && File.Exists(srcBundle))
                    {
                        string dstFile = Path.Combine(dst.data, fileName);
                        File.Copy(srcBundle, dstFile, true);
                        copied++;
                        copiedKeys.Add(fileName);
                    }
                    continue;
                }

                string cleanRel = key.StartsWith("Loose/", StringComparison.OrdinalIgnoreCase)
                    ? key.Substring("Loose/".Length)
                    : key;
                string relWin = cleanRel.Replace('/', Path.DirectorySeparatorChar);
                string srcPath = Path.Combine(src.data, relWin);
                if (!File.Exists(srcPath) && !Directory.Exists(srcPath))
                {
                    string disabledCandidate = Path.Combine(AppPaths.DisabledModsPath, relWin);
                    if (File.Exists(disabledCandidate) || Directory.Exists(disabledCandidate))
                        srcPath = disabledCandidate;
                }

                if (File.Exists(srcPath))
                {
                    string dstFile = Path.Combine(dst.data, relWin);
                    Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
                    File.Copy(srcPath, dstFile, true);
                    copied++;
                    copiedKeys.Add(key);
                }
                else if (Directory.Exists(srcPath))
                {
                    string dstDir = Path.Combine(dst.data, relWin);
                    CopyDirectoryContentsRecursive(srcPath, dstDir);
                    copied++;
                    copiedKeys.Add(key);
                }
            }

            if (copied == 0)
            {
                SendStatusMessage("warning", $"Could not find files for '{displayName}' to copy.", "transfer_mods_failed");
                return;
            }

            if (!copiedKeys.Any(k => string.Equals(k, normalizedKey, StringComparison.OrdinalIgnoreCase)))
                copiedKeys.Add(normalizedKey);

            // Clean up any stale disabled copy in the target's Disabled Mods folder for files we just copied into Data.
            string dstDisabledDir = targetId == InstallPts ? AppPaths.PtsDisabledModsPath : AppPaths.LiveDisabledModsPath;
            if (!string.IsNullOrWhiteSpace(dstDisabledDir) && Directory.Exists(dstDisabledDir))
            {
                foreach (var ck in copiedKeys)
                {
                    try
                    {
                        string rel = ck.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                        string stale = Path.Combine(dstDisabledDir, rel);
                        if (File.Exists(stale))
                            File.Delete(stale);
                    }
                    catch { }
                }
            }

            try
            {
                _modManager.MergeMetadataKeysFromFile(src.metaFile, copiedKeys, dst.metaFile);
                AddKeysToPresetSlot(targetId == InstallPts, copiedKeys);
                MergeArchiveIniEntries(src.docs, src.prefix, dst.docs, dst.prefix);
            }
            catch (Exception metaEx)
            {
                LogError($"[TRANSFER] Metadata/preset update skipped: {metaEx.Message}");
            }

            LogActivity($"[TRANSFER] Copied '{displayName}' ({copied} item(s)) from {GetInstallLabel(sourceId)} to {dstLabel}.");
            SendStatusMessage("success",
                $"Copied {displayName} to {dstLabel}.",
                "copy_mod_done", new object[] { displayName, dstLabel });
        }
        catch (UnauthorizedAccessException)
        {
            string dstLabel = GetInstallLabel(NormalizeInstallId(rawTarget));
            SendStatusMessage("error",
                $"Couldn't write to the {dstLabel} folder (access denied). Xbox/Game Pass installs are protected — run F76 Manager as administrator, or use Virtual Mod Mode.",
                "transfer_mods_denied", new object[] { dstLabel });
        }
        catch (Exception ex)
        {
            LogError($"[TRANSFER] Single mod copy failed: {ex.Message}");
            SendStatusMessage("error", $"Mod copy failed: {ex.Message}", "transfer_mods_failed");
        }
    }

    private void HandleTransferModsBetweenInstalls(string sourceId, string targetId, string scope, bool overwrite)
    {
        try
        {
            if (IsFallout76Running())
            {
                SendStatusMessage("warning",
                    "Close Fallout 76 before transferring mods — its files are locked while the game is running.",
                    "transfer_mods_game_running");
                return;
            }

            if (string.IsNullOrEmpty(sourceId) || string.IsNullOrEmpty(targetId) || sourceId == targetId)
            {
                SendStatusMessage("warning", "Pick two different installs to copy between.", "transfer_same_install");
                return;
            }

            bool configsOnly = string.Equals(scope, "configs", StringComparison.OrdinalIgnoreCase);
            string srcLabel = GetInstallLabel(sourceId);
            string dstLabel = GetInstallLabel(targetId);

            if (targetId == InstallPts)
                EnsurePtsSeededForTransfer();

            var src = ResolveInstallLocation(sourceId);
            var dst = ResolveInstallLocation(targetId);

            if (string.IsNullOrWhiteSpace(src.data) || !Directory.Exists(src.data))
            {
                SendStatusMessage("error",
                    $"No {srcLabel} mod folder found to copy from. Set the {srcLabel} game path in Settings (or import some mods there) first.",
                    "transfer_mods_no_source", new object[] { srcLabel });
                return;
            }
            if (string.IsNullOrWhiteSpace(dst.data))
            {
                SendStatusMessage("error",
                    $"The {dstLabel} install path isn't set. Configure it in Settings, then try again.",
                    "transfer_mods_no_path", new object[] { dstLabel });
                return;
            }

            int copied;
            List<string> copiedKeys;
            try
            {
                copied = _modManager.TransferModsToPlatform(
                    src.data, src.strings, src.gameRoot,
                    dst.data, dst.strings, dst.gameRoot, overwrite, out copiedKeys,
                    includeRelative: configsOnly ? ConfigFileMerger.IsRootLooseConfigPath : null,
                    includeGameRoot: !configsOnly);
            }
            catch (UnauthorizedAccessException)
            {
                SendStatusMessage("error",
                    $"Couldn't write to the {dstLabel} folder (access denied). Xbox/Game Pass installs are protected — run F76 Manager as administrator, or use Virtual Mod Mode.",
                    "transfer_mods_denied", new object[] { dstLabel });
                return;
            }
            catch (IOException ioEx)
            {
                LogError($"[TRANSFER] Mod transfer aborted (file in use): {ioEx.Message}");
                SendStatusMessage("warning",
                    "A mod file is in use, so the transfer was cancelled. Close Fallout 76 (and any tools using your mods), then try again.",
                    "transfer_mods_locked");
                return;
            }

            // Remove stale disabled copies in the target's Disabled Mods folder for any files we just copied into Data
            // so the same mod doesn't appear twice (once enabled in Data and once in Disabled Mods).
            if (!configsOnly && copiedKeys.Count > 0)
            {
                string dstDisabled = targetId == InstallPts ? AppPaths.PtsDisabledModsPath : AppPaths.LiveDisabledModsPath;
                if (!string.IsNullOrWhiteSpace(dstDisabled) && Directory.Exists(dstDisabled))
                {
                    foreach (var ck in copiedKeys)
                    {
                        try
                        {
                            string rel = ck.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                            string stale = Path.Combine(dstDisabled, rel);
                            if (File.Exists(stale))
                                File.Delete(stale);
                        }
                        catch { }
                    }
                }
            }

            try
            {
                int merged = _modManager.MergeMetadataKeysFromFile(src.metaFile, copiedKeys, dst.metaFile);
                if (merged > 0)
                    LogActivity($"[TRANSFER] Merged {merged} metadata entr(y/ies) into {dstLabel} mods file.");
                AddKeysToPresetSlot(targetId == InstallPts, copiedKeys);
            }
            catch (Exception metaEx)
            {
                LogError($"[TRANSFER] Metadata/preset update skipped: {metaEx.Message}");
            }

            int iniAdded = 0;
            if (!configsOnly)
                iniAdded = MergeArchiveIniEntries(src.docs, src.prefix, dst.docs, dst.prefix);

            string what = configsOnly ? "config" : "mod";
            LogActivity($"[TRANSFER] {srcLabel} -> {dstLabel}: copied {copied} {what} file(s), {iniAdded} INI archive entr(y/ies) (mode={(virtualModMode ? "VMM" : "direct")}).");
            if (configsOnly)
            {
                SendStatusMessage("success",
                    $"Copied {copied} config file(s) from {srcLabel} to {dstLabel}.",
                    "transfer_configs_done", new object[] { copied, srcLabel, dstLabel });
            }
            else
            {
                SendStatusMessage("success",
                    $"Copied {copied} mod file(s) from {srcLabel} to {dstLabel}. Names and Nexus info were copied with them.",
                    "transfer_mods_done", new object[] { copied, srcLabel, dstLabel });
            }

            _modManager.InvalidateModsListCache();
            RefreshConflictCount(false, sendDataUpdate: false);
            SendDataToWeb();
        }
        catch (Exception ex)
        {
            LogError($"[TRANSFER] Mod transfer failed: {ex.Message}");
            SendStatusMessage("error", $"Mod transfer failed: {ex.Message}", "transfer_mods_failed");
        }
    }

    private void HandleSwitchSteamBranch()
    {
        if (_platformManager.CurrentPlatform != GamePlatform.Steam)
        {
            SendStatusMessage("warning", "Live / PTS switching is only available on Steam.", "steam_branch_steam_only");
            return;
        }

        if (IsGameRunning())
        {
            SendStatusMessage("warning",
                "Close Fallout 76 before switching between Live and PTS.",
                "steam_branch_game_running");
            return;
        }

        bool fromPts = _platformManager.IsPts;
        bool switchingToPts = !fromPts;
        if (switchingToPts && !IsPtsPathAvailable() && string.IsNullOrWhiteSpace(ptsGamePath))
        {
            string detected = _platformManager.GetDefaultPtsGamePath();
            if (string.IsNullOrWhiteSpace(detected) || !Directory.Exists(detected))
            {
                SendStatusMessage("error",
                    "Fallout 76 Public Test Server was not found. Install it in Steam, or set the PTS game path in Settings.",
                    "pts_not_found");
                return;
            }
            ptsGamePath = detected;
        }

        DisposeTweakIniWatcher();

        try
        {
            PersistCurrentSteamBranchPaths();
            SaveIniSnapshot(fromPts);
            StashActiveModPresetsForBranch(fromPts);

            if (switchingToPts)
                SeedPtsFromLiveIfNeeded();

            ApplySteamBranchPaths(switchingToPts);

            if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            {
                ApplySteamBranchPaths(fromPts);
                SyncAppPaths();
                LoadModPresetsForBranch(fromPts);
                RestoreIniSnapshot(fromPts);
                EnsureTweakIniWatcher();
                SendStatusMessage("error",
                    switchingToPts
                        ? "Fallout 76 Public Test Server was not found. Install it in Steam, or set the PTS game path in Settings."
                        : "Steam Live Fallout 76 was not found. Set the game path in Settings.",
                    switchingToPts ? "pts_not_found" : "steam_live_not_found");
                SendDataToWeb();
                return;
            }

            SyncAppPaths();
            _modManager.InvalidateModsListCache();
            RestoreIniSnapshot(switchingToPts);
            LoadModPresetsForBranch(switchingToPts);
            RepairUnsafeArchiveNames();
            EnsureAllPrefsIniWritable();

            if (virtualModMode)
            {
                int hydrated = _modManager.EnsureManagedStagingHydrated();
                LogActivity($"[SETTINGS] Steam branch switched to {_platformManager.GetGameLabel()} with VirtualModMode enabled. Staging hydration copied {hydrated} files.");
            }
            else
            {
                try
                {
                    _modManager.RedeployDirect();
                    LogActivity($"[SETTINGS] Steam branch switched to {_platformManager.GetGameLabel()}; rewritten archive list + plugins.txt for this branch.");
                }
                catch (Exception ex)
                {
                    LogError($"[SETTINGS] Steam branch redeploy failed: {ex.Message}");
                }
            }

            try { SyncTweakValuesFromIni(); }
            catch (Exception syncEx) { LogActivity($"[BRANCH] SyncTweakValuesFromIni skipped: {syncEx.Message}"); }

            SaveSettings();
            EnsureTweakIniWatcher();

            string branchLabel = _platformManager.IsPts ? "PTS" : "Live";
            SendStatusMessage("success",
                $"Switched to Steam {branchLabel}. Loaded that game's mods, configs, and INI settings.",
                "steam_branch_switched", new object[] { branchLabel });
            SendDataToWeb();
        }
        catch (Exception ex)
        {
            LogError($"[BRANCH] Switch failed; rolling back to {(fromPts ? "PTS" : "Live")}: {ex.Message}");
            try
            {
                ApplySteamBranchPaths(fromPts);
                SyncAppPaths();
                _modManager.InvalidateModsListCache();
                LoadModPresetsForBranch(fromPts);
                RestoreIniSnapshot(fromPts);
                EnsureAllPrefsIniWritable();
            }
            catch (Exception rollbackEx)
            {
                LogError($"[BRANCH] Rollback also failed: {rollbackEx.Message}");
            }
            EnsureTweakIniWatcher();
            SendStatusMessage("error",
                $"Failed to switch Steam branch: {ex.Message}",
                "steam_branch_switch_failed");
            SendDataToWeb();
        }
    }

    private void ApplyUserSelectedGamePath(
        string newGamePath,
        bool docsExplicitlyChanged,
        bool localExplicitlyChanged,
        bool stringsExplicitlyChanged)
    {
        string normalized = (newGamePath ?? "").Trim();
        string previousGamePath = gamePath;
        string previousStringsPath = stringsPath;
        var previousPlatform = _platformManager.CurrentPlatform;
        var detectedPlatform = PlatformManager.TryDetectPlatformFromGamePath(normalized);

        if (detectedPlatform.HasValue && detectedPlatform.Value != previousPlatform)
        {
            bool leavingPtsSlot = ActivePresetSlotIsPts;
            if (previousPlatform == GamePlatform.Steam)
                PersistCurrentSteamBranchPaths();
            else
                PersistCurrentXboxPaths();

            _platformManager.SetPlatform(detectedPlatform.Value);
            if (detectedPlatform.Value == GamePlatform.Xbox)
            {
                _platformManager.SetPts(false);
                xboxGamePath = normalized;
                gamePath = normalized;
                if (!docsExplicitlyChanged)
                    documentsPath = !string.IsNullOrEmpty(xboxDocsPath) ? xboxDocsPath : _platformManager.GetDefaultDocumentsPath();
                if (!localExplicitlyChanged)
                    localAppDataPath = !string.IsNullOrEmpty(xboxLocalPath) ? xboxLocalPath : _platformManager.GetDefaultLocalAppDataPath();
                if (!stringsExplicitlyChanged)
                {
                    stringsPath = GetDefaultStringsPathFromGamePath(gamePath);
                    xboxStringsPath = stringsPath;
                }
            }
            else
            {
                bool targetPts = PlatformManager.LooksLikePtsGamePath(normalized);
                _platformManager.SetPts(targetPts);
                steamPtsActive = targetPts;
                gamePath = normalized;
                if (targetPts) ptsGamePath = normalized;
                else steamGamePath = normalized;
                if (!docsExplicitlyChanged)
                    documentsPath = !string.IsNullOrEmpty(steamDocsPath) ? steamDocsPath : _platformManager.GetDefaultDocumentsPath();
                if (!localExplicitlyChanged)
                    localAppDataPath = !string.IsNullOrEmpty(steamLocalPath) ? steamLocalPath : _platformManager.GetDefaultLocalAppDataPath();
                if (!stringsExplicitlyChanged)
                {
                    stringsPath = GetDefaultStringsPathFromGamePath(gamePath);
                    if (targetPts) ptsStringsPath = stringsPath;
                    else steamStringsPath = stringsPath;
                }
            }

            bool enteringPtsSlot = ActivePresetSlotIsPts;
            if (leavingPtsSlot != enteringPtsSlot)
            {
                StashActiveModPresetsForBranch(leavingPtsSlot);
                LoadModPresetsForBranch(enteringPtsSlot);
            }
            return;
        }

        gamePath = normalized;
        if (_platformManager.CurrentPlatform == GamePlatform.Steam && _platformManager.IsPts)
            ptsGamePath = gamePath;
        else if (_platformManager.CurrentPlatform == GamePlatform.Steam)
            steamGamePath = gamePath;
        else
            xboxGamePath = gamePath;

        bool pathChanged = !string.Equals(normalized, (previousGamePath ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        if (!stringsExplicitlyChanged && pathChanged)
        {
            string prevDefaultStrings = GetDefaultStringsPathFromGamePath(previousGamePath);
            bool followedOldGamePath =
                string.IsNullOrWhiteSpace(previousStringsPath) ||
                string.Equals(
                    previousStringsPath.Trim().TrimEnd('\\', '/'),
                    prevDefaultStrings.Trim().TrimEnd('\\', '/'),
                    StringComparison.OrdinalIgnoreCase);
            if (followedOldGamePath)
            {
                stringsPath = GetDefaultStringsPathFromGamePath(gamePath);
                if (_platformManager.CurrentPlatform == GamePlatform.Steam && _platformManager.IsPts)
                    ptsStringsPath = stringsPath;
                else if (_platformManager.CurrentPlatform == GamePlatform.Steam)
                    steamStringsPath = stringsPath;
                else
                    xboxStringsPath = stringsPath;
            }
        }
    }

    private void HandleSwitchPlatform()
    {
        bool leavingPtsSlot = ActivePresetSlotIsPts;
        if (_platformManager.CurrentPlatform == GamePlatform.Steam)
        {
            PersistCurrentSteamBranchPaths();
            steamDocsPath = documentsPath;
            steamLocalPath = localAppDataPath;
        }
        else
        {
            PersistCurrentXboxPaths();
        }

        var newPlatform = _platformManager.CurrentPlatform == GamePlatform.Steam ? GamePlatform.Xbox : GamePlatform.Steam;

        if (newPlatform == GamePlatform.Steam)
        {
            bool targetPts = steamPtsActive && IsPtsPathAvailable();
            ApplySteamBranchPaths(targetPts);
        }
        else
        {
            ApplyXboxPaths();
        }

        bool enteringPtsSlot = ActivePresetSlotIsPts;
        if (leavingPtsSlot != enteringPtsSlot)
        {
            StashActiveModPresetsForBranch(leavingPtsSlot);
            LoadModPresetsForBranch(enteringPtsSlot);
        }

        SyncAppPaths();
        _modManager.InvalidateModsListCache();
        EnsureAllPrefsIniWritable();
        try { SyncTweakValuesFromIni(); }
        catch (Exception syncEx) { LogActivity($"[SETTINGS] SyncTweakValuesFromIni on platform switch skipped: {syncEx.Message}"); }
        if (virtualModMode)
        {
            int hydrated = _modManager.EnsureManagedStagingHydrated();
            LogActivity($"[SETTINGS] Platform switched to {_platformManager.GetPlatformLabel()} with VirtualModMode enabled. Platform staging hydration copied {hydrated} files.");
        }
        RepairUnsafeArchiveNames();
        LogActivity($"[SETTINGS] Platform switched to {_platformManager.GetGameLabel()}. GamePath: {gamePath}");
        SaveSettings();
        SendDataToWeb();
    }

    private void ApplyIndividualSettingObject(string key, JsonElement val, bool writeIni = false)
    {
        if (IsNexusCredentialSettingKey(key))
            return;

        switch (key)
        {
            case "gamePath":
                ApplyUserSelectedGamePath(
                    val.GetString() ?? "",
                    docsExplicitlyChanged: false,
                    localExplicitlyChanged: false,
                    stringsExplicitlyChanged: false);
                SyncAppPaths();
                _modManager.InvalidateModsListCache();
                break;
            case "documentsPath": documentsPath = val.GetString() ?? ""; SyncAppPaths(); break;
            case "localAppDataPath": localAppDataPath = val.GetString() ?? ""; SyncAppPaths(); break;
            case "stringsPath":
                stringsPath = val.GetString() ?? "";
                if (_platformManager.CurrentPlatform == GamePlatform.Steam && _platformManager.IsPts)
                    ptsStringsPath = stringsPath;
                else if (_platformManager.CurrentPlatform == GamePlatform.Steam)
                    steamStringsPath = stringsPath;
                else
                    xboxStringsPath = stringsPath;
                SyncAppPaths();
                break;
            case "minimizeToTray": minimizeToTray = val.GetBoolean(); break;
            case "uiAnimations":
                uiAnimations = val.GetBoolean();
                NotifyLogsPopoutTheme();
                NotifyPreviewPopoutTheme();
                break;
            case "hideKofi": hideKofi = val.GetBoolean(); break;
            case "logsPopoutReopenOnLaunch": logsPopoutReopenOnLaunch = val.GetBoolean(); break;
            case "logsPopoutKeepOpen": logsPopoutKeepOpen = val.GetBoolean(); break;
            case "platformBadgeGlow": platformBadgeGlow = val.GetBoolean(); break;
            case "configEditorSpellCheck": configEditorSpellCheck = val.GetBoolean(); break;
            case "configEditorKeepOpen": configEditorKeepOpen = val.GetBoolean(); break;
            case "configEditorFontSize": configEditorFontSize = NormalizeConfigEditorFontSize(val, configEditorFontSize); break;
            case "configEditorFontFamily": configEditorFontFamily = NormalizeConfigEditorFontFamily(val, configEditorFontFamily); break;
            case "confirmBeforeDeleteMod": confirmBeforeDeleteMod = val.GetBoolean(); break;
            case "confirmBeforeRemoveOldModOnUpdate": confirmBeforeRemoveOldModOnUpdate = val.GetBoolean(); break;
            case "updateModsInAllPresets": updateModsInAllPresets = val.GetBoolean(); break;
            case "ignoreArchiveIniFiles":
                ignoreArchiveIniFiles = val.GetBoolean();
                _modManager.IgnoreArchiveIniFiles = ignoreArchiveIniFiles;
                break;
            case "virtualModMode":
            case "managedVanillaMode":
            {
                bool previous = virtualModMode;
                virtualModMode = val.GetBoolean();
                SyncAppPaths();
                if (previous != virtualModMode)
                {
                    ApplyVirtualModModeTransition(previous, virtualModMode);
                    if (previous == virtualModMode)
                        SaveSettings();
                }
                break;
            }
            default:
                string sVal = "";
                if (val.ValueKind == JsonValueKind.String)
                {
                    sVal = val.GetString() ?? "";
                }
                else if (val.ValueKind == JsonValueKind.True || val.ValueKind == JsonValueKind.False) 
                {
                    sVal = val.GetBoolean().ToString().ToLower();
                }
                else 
                {
                    sVal = val.ToString();
                }
                ApplyIndividualSettingString(key, sVal, writeIni);
                break;
        }
    }

    private void ApplyIndividualSettingString(string key, string val, bool writeIni = false)
    {
        if (IsNexusCredentialSettingKey(key))
            return;

        LogActivity($"[SETTINGS] Apply: {key} = {val}");
        
        string customIniPath = Path.Combine(documentsPath, $"{AppPaths.IniPrefix}Custom.ini");
        void WritePrefsIni(string section, string iniKey, string iniVal)
        {
            if (writeIni) _configManager.UpdatePrefsIni(section, iniKey, iniVal);
        }
        void WriteBothInis(string section, string iniKey, string iniVal)
        {
            if (writeIni) _configManager.UpdateBothInis(section, iniKey, iniVal);
        }
        void WriteCustomIni(string section, string iniKey, string iniVal)
        {
            if (writeIni) _configManager.UpdateBothInis(section, iniKey, iniVal, onlyCustom: true);
        }
        int? WriteFovCustom(string iniKey, string iniVal)
        {
            if (!float.TryParse(iniVal, NumberStyles.Float, CultureInfo.InvariantCulture, out float fovF))
                return null;
            if (writeIni) _configManager.SaveCustomFov(iniKey, iniVal);
            return (int)Math.Round(fovF);
        }
        int? WriteWorldFovCustom(string displayedVal)
        {
            if (!float.TryParse(displayedVal, NumberStyles.Float, CultureInfo.InvariantCulture, out float displayedF))
                return null;
            if (writeIni)
                _configManager.SaveCustomFov("fDefaultWorldFOV", WorldFovDisplayedToEngine(displayedF).ToString("0.####", CultureInfo.InvariantCulture));
            return (int)Math.Round(displayedF);
        }
        void ScrubPipboyCrtFromPrefs()
        {
            if (!writeIni) return;
            string prefsIni = Path.Combine(documentsPath, $"{AppPaths.IniPrefix}Prefs.ini");
            foreach (string key in PipboyCrtIniKeys)
                RemoveIniKey(prefsIni, "Pipboy", key);
        }
        void RemoveIniKey(string iniFilePath, string section, string iniKey)
        {
            if (writeIni) _configManager.RemoveKey(iniFilePath, section, iniKey);
        }
        void RemoveBothIniKeys(string section, string iniKey)
        {
            if (!writeIni) return;
            string customIni = Path.Combine(documentsPath, $"{AppPaths.IniPrefix}Custom.ini");
            string prefsIni = Path.Combine(documentsPath, $"{AppPaths.IniPrefix}Prefs.ini");
            RemoveIniKey(customIni, section, iniKey);
            RemoveIniKey(prefsIni, section, iniKey);
        }

        switch (key.ToLower())
        {
            case "godrays":
                bool gr = (val == "true" || val == "1");
                WritePrefsIni("Display", "bVolumetricLightingEnable", gr ? "1" : "0");
                if (_platformManager.IsXbox()) xboxGodrays = gr; else steamGodrays = gr;
                break;
            case "grass":
                bool grass = (val == "true" || val == "1");
                WriteBothInis("Grass", "bAllowCreateGrass", grass ? "1" : "0");
                if (_platformManager.IsXbox()) xboxGrass = grass; else steamGrass = grass;
                break;
            case "motionblur":
                bool mb = (val == "true" || val == "1");
                    WriteBothInis("ImageSpace", "bMBEnable", mb ? "1" : "0");
                    WriteBothInis("ImageSpace", "bMBForce", mb ? "1" : "0");
                if (!mb)
                {
                        WriteBothInis("ImageSpace", "bDoDepthOfField", "0");
                        WriteBothInis("ImageSpace", "bDynamicDepthOfField", "0");
                        WriteBothInis("ImageSpace", "bLensFlare", "0");
                        WriteBothInis("ImageSpace", "bDoRadialBlur", "0");
                        WriteBothInis("ImageSpace", "bScreenSpaceBokeh", "0");
                        WriteBothInis("ImageSpace", "iRadialBlurLevel", "0");
                        WriteBothInis("Display", "fDOFMaxBlurRadius", "0.0000");
                        WriteBothInis("Display", "fDOFMinBlurRadius", "0.0000");
                        WriteBothInis("Display", "fDOFFarBlur", "0.0000");
                        WriteBothInis("Display", "fDOFNearBlur", "0.0000");
                }
                if (_platformManager.IsXbox()) xboxDof = mb; else steamDof = mb;
                break;
            case "fov":
                {
                    int? kept = WriteWorldFovCustom(val);
                    if (kept.HasValue) {
                        if (_platformManager.IsXbox()) xboxFov = kept.Value; else steamFov = kept.Value;
                    }
                }
                break;
            case "fov1st":
                {
                    int? kept1 = WriteFovCustom("fDefault1stPersonFOV", val);
                    if (kept1.HasValue) {
                        if (_platformManager.IsXbox()) xboxFov1st = kept1.Value; else steamFov1st = kept1.Value;
                    }
                }
                break;
            case "fovpipboy":
                {
                    int? keptPb = WriteFovCustom("fPipboy1stFOV", val);
                    if (keptPb.HasValue) {
                        if (_platformManager.IsXbox()) xboxFovPipboy = keptPb.Value; else steamFovPipboy = keptPb.Value;
                    }
                }
                break;
            case "shadows":
                int shadowDist = 9000;
                int dirShadowDist = 9000;
                if (val == "Low") { shadowDist = 6000; dirShadowDist = 6000; }
                else if (val == "High") { shadowDist = 14000; dirShadowDist = 14000; }
                else if (val == "Ultra") { shadowDist = 20000; dirShadowDist = 20000; }
                    WritePrefsIni("Display", "fShadowDistance", shadowDist.ToString());
                    WritePrefsIni("Display", "fDirShadowDistance", dirShadowDist.ToString());
                if (_platformManager.IsXbox()) xboxShadows = val; else steamShadows = val;
                break;
            case "taa":
                WritePrefsIni("Display", "sAntiAliasing", val);
                if (_platformManager.IsXbox()) xboxTaa = val; else steamTaa = val;
                break;
            case "fastload":
                bool fl = (val == "true" || val == "1");
                if (fl) {
                        WriteBothInis("Interface", "fFadeToBlack time", "0.2");
                        WriteBothInis("Login", "fFirstLoginFadeOutTime", "0.0");
                        WriteBothInis("Login", "fLoginFadeOutTime", "0.0");
                        WriteBothInis("Interface", "fFadeToBlackFadeSeconds", "0.2000");
                        WriteBothInis("Interface", "fMinSecondsForLoadFadeIn", "0.0000");
                        WriteBothInis("Display", "fLoadingFadeOutTime", "0.0000");
                        WriteBothInis("Display", "fLoadingFadeInTime", "0.0000");
                        WriteBothInis("General", "bAlwaysAnimateTightLoop", "1");
                        WriteBothInis("General", "sIntroSequence", "0");
                        WriteBothInis("General", "uMainMenuDelayBeforeAllowSkip", "0");
                        WriteBothInis("General", "bSkipSplash", "1");
                } else {
                        RemoveBothIniKeys("Interface", "fFadeToBlack time");
                        RemoveBothIniKeys("Interface", "fFadeToBlackFadeSeconds");
                        RemoveBothIniKeys("Interface", "fMinSecondsForLoadFadeIn");
                        RemoveBothIniKeys("Login", "fFirstLoginFadeOutTime");
                        RemoveBothIniKeys("Login", "fLoginFadeOutTime");
                        RemoveBothIniKeys("Display", "fLoadingFadeOutTime");
                        RemoveBothIniKeys("Display", "fLoadingFadeInTime");
                        RemoveBothIniKeys("General", "bAlwaysAnimateTightLoop");
                        RemoveBothIniKeys("General", "sIntroSequence");
                        RemoveBothIniKeys("General", "uMainMenuDelayBeforeAllowSkip");
                        RemoveBothIniKeys("General", "bSkipSplash");
                }
                if (_platformManager.IsXbox()) {
                    xboxFastload = fl;
                    xboxSkipSplash = fl;
                } else {
                    steamFastload = fl;
                    steamSkipSplash = fl;
                }
                break;
            case "ping":
                bool ping = (val == "true" || val == "1");
                WriteBothInis("General", "bCheckPing", ping ? "0" : "1");
                if (_platformManager.IsXbox()) xboxPing = ping; else steamPing = ping;
                break;
            case "bandwidth":
                bool bw = (val == "true" || val == "1");
                if (bw) {
                        WriteBothInis("General", "fMaxProjectedBytesPerFrame", "30000000.0");
                        WriteBothInis("General", "fLoadingKVMBuSize", "4096");
                } else {
                        RemoveBothIniKeys("General", "fMaxProjectedBytesPerFrame");
                        RemoveBothIniKeys("General", "fLoadingKVMBuSize");
                }
                if (_platformManager.IsXbox()) xboxBandwidth = bw; else steamBandwidth = bw;
                break;
            case "vsync":
                bool vs = (val == "true" || val == "1");
                WriteBothInis("Display", "iPresentInterval", vs ? "1" : "0");
                if (_platformManager.IsXbox()) xboxVsync = vs; else steamVsync = vs;
                break;
            case "ao":
                bool ao = (val == "true" || val == "1");
                WriteBothInis("Display", "bSAOEnable", ao ? "1" : "0");
                if (_platformManager.IsXbox()) xboxAo = ao; else steamAo = ao;
                break;
            case "blood":
                bool blood = (val == "true" || val == "1");
                WriteBothInis("Decals", "bBloodSplatterEnabled", blood ? "1" : "0");
                if (_platformManager.IsXbox()) xboxBlood = blood; else steamBlood = blood;
                break;
            case "dof":
                bool dof = (val == "true" || val == "1");
                    WriteBothInis("ImageSpace", "bDynamicDepthOfField", dof ? "1" : "0");
                    WriteBothInis("ImageSpace", "bDoDepthOfField", dof ? "1" : "0");
                if (!dof) {
                        WriteBothInis("Display", "fDOFMaxBlurRadius", "0.0000");
                        WriteBothInis("Display", "fDOFMinBlurRadius", "0.0000");
                        WriteBothInis("Display", "fDOFFarBlur", "0.0000");
                        WriteBothInis("Display", "fDOFNearBlur", "0.0000");
                        WriteBothInis("ImageSpace", "bScreenSpaceBokeh", "0");
                        WriteBothInis("ImageSpace", "iRadialBlurLevel", "0");
                        WriteBothInis("Display", "fDOFBlendRatio", "0.0000");
                        WriteBothInis("Display", "fDOFMinFocalCoefDist", "999999.0");
                        WriteBothInis("Display", "fDOFMaxFocalCoefDist", "999999.0");
                        WriteBothInis("Display", "fDOFDynamicFarRange", "9999.0");
                        WriteBothInis("Display", "fDOFCenterWeightInt", "0.0");
                        WriteBothInis("Display", "fDOFFarDistance", "999999.0");
                } else {
                    string cIni = Path.Combine(documentsPath, $"{AppPaths.IniPrefix}Custom.ini");
                        RemoveIniKey(cIni, "Display", "fDOFMaxBlurRadius");
                        RemoveIniKey(cIni, "Display", "fDOFMinBlurRadius");
                        RemoveIniKey(cIni, "Display", "fDOFFarBlur");
                        RemoveIniKey(cIni, "Display", "fDOFNearBlur");
                        RemoveIniKey(cIni, "ImageSpace", "iRadialBlurLevel");
                        RemoveIniKey(cIni, "Display", "fDOFBlendRatio");
                        RemoveIniKey(cIni, "Display", "fDOFMinFocalCoefDist");
                        RemoveIniKey(cIni, "Display", "fDOFMaxFocalCoefDist");
                        RemoveIniKey(cIni, "Display", "fDOFDynamicFarRange");
                        RemoveIniKey(cIni, "Display", "fDOFCenterWeightInt");
                        RemoveIniKey(cIni, "Display", "fDOFFarDistance");
                }
                if (_platformManager.IsXbox()) xboxDofSpecific = dof; else steamDofSpecific = dof;
                break;
            case "lensflare":
                bool lf = (val == "true" || val == "1");
                WriteBothInis("ImageSpace", "bLensFlare", lf ? "1" : "0");
                if (_platformManager.IsXbox()) xboxLensFlare = lf; else steamLensFlare = lf;
                break;
            case "extrablur":
                bool xb = (val == "true" || val == "1");
                    WriteBothInis("ImageSpace", "bDoRadialBlur", xb ? "1" : "0");
                    WriteBothInis("ImageSpace", "bScreenSpaceBokeh", xb ? "1" : "0");
                if (_platformManager.IsXbox()) xboxExtraBlur = xb; else steamExtraBlur = xb;
                break;
            case "steamfpscap":
            case "xboxfpscap":
            case "fpscap":
                string cap = val;

                if (cap == "60")
                {
                        WriteBothInis("Display", "iPresentInterval", "1");
                        WriteBothInis("Display", "iFPSClamp", "60");
                    if (_platformManager.IsXbox()) xboxVsync = true; else steamVsync = true;
                }
                else if (cap == "Unlimited")
                {
                        WriteBothInis("Display", "iPresentInterval", "0");
                        WriteBothInis("Display", "iFPSClamp", "0");
                        WriteBothInis("Display", "bLockFramerate", "0");
                    if (_platformManager.IsXbox()) xboxVsync = false; else steamVsync = false;
                }
                else
                {
                        WriteBothInis("Display", "iPresentInterval", "0");
                        WriteBothInis("Display", "iFPSClamp", cap);
                        WriteBothInis("Display", "bLockFramerate", "0");
                    if (_platformManager.IsXbox()) xboxVsync = false; else steamVsync = false;
                }

                int parsedCap;
                int capValue = 0;
                if (cap == "Unlimited") capValue = 0;
                else if (int.TryParse(cap, out parsedCap)) capValue = parsedCap;

                if (key.ToLower() == "steamfpscap") steamFpsCap = capValue;
                else if (key.ToLower() == "xboxfpscap") xboxFpsCap = capValue;
                else { if (_platformManager.IsXbox()) xboxFpsCap = capValue; else steamFpsCap = capValue; }

                if (writeIni)
                {
                    string targetExe = _platformManager.IsXbox() ? "Project76_GamePass.exe" : "Fallout76.exe";
                    GpuFpsLimiter.SetLogger(LogActivity);
                    GpuFpsLimiter.SetFpsLimit(targetExe, capValue);
                }
                break;
            case "aniso":
                string anisoStr = val.Replace("x", "").Trim();
                if (anisoStr == "Off" || anisoStr == "None") anisoStr = "0";
                WritePrefsIni("Display", "iMaxAnisotropy", anisoStr);
                if (_platformManager.IsXbox()) xboxAniso = val; else steamAniso = val;
                break;
            case "water":
                if (val == "Low") {
                        WritePrefsIni("Water", "bUseWaterHiRes", "0");
                        WritePrefsIni("Water", "bUseWaterDisplacements", "0");
                        WritePrefsIni("Water", "bUseWaterRefractions", "0");
                        WritePrefsIni("Water", "bUseWaterReflections", "0");
                        WritePrefsIni("Water", "bUseWaterDepth", "0");
                } else if (val == "Medium") {
                        WritePrefsIni("Water", "bUseWaterHiRes", "0");
                        WritePrefsIni("Water", "bUseWaterDisplacements", "0");
                        WritePrefsIni("Water", "bUseWaterRefractions", "1");
                        WritePrefsIni("Water", "bUseWaterReflections", "1");
                        WritePrefsIni("Water", "bUseWaterDepth", "1");
                } else {
                        WritePrefsIni("Water", "bUseWaterHiRes", "1");
                        WritePrefsIni("Water", "bUseWaterDisplacements", "1");
                        WritePrefsIni("Water", "bUseWaterRefractions", "1");
                        WritePrefsIni("Water", "bUseWaterReflections", "1");
                        WritePrefsIni("Water", "bUseWaterDepth", "1");
                }
                if (_platformManager.IsXbox()) xboxWater = val; else steamWater = val;
                break;
            case "lod":
                if (int.TryParse(val, out int lodVal)) {
                    float lodMult = lodVal / 10.0f;
                    string lodStr = lodMult.ToString("0.0000", CultureInfo.InvariantCulture);
                        WritePrefsIni("LOD", "fLODFadeOutMultObjects", lodStr);
                        WritePrefsIni("LOD", "fLODFadeOutMultItems", lodStr);
                        WritePrefsIni("LOD", "fLODFadeOutMultActors", lodStr);
                    if (_platformManager.IsXbox()) xboxLod = lodVal; else steamLod = lodVal;
                }
                break;
            case "decals":
                if (val == "Off" || val == "None") {
                        WritePrefsIni("Decals", "bDecals", "0");
                        WritePrefsIni("Decals", "bSkinnedDecals", "0");
                        WritePrefsIni("Decals", "uMaxDecals", "0");
                        WritePrefsIni("Decals", "uMaxSkinDecals", "0");
                } else if (val == "Low") {
                        WritePrefsIni("Decals", "bDecals", "1");
                        WritePrefsIni("Decals", "bSkinnedDecals", "0");
                        WritePrefsIni("Decals", "uMaxDecals", "100");
                        WritePrefsIni("Decals", "uMaxSkinDecals", "0");
                } else if (val == "Medium") {
                        WritePrefsIni("Decals", "bDecals", "1");
                        WritePrefsIni("Decals", "bSkinnedDecals", "1");
                        WritePrefsIni("Decals", "uMaxDecals", "250");
                        WritePrefsIni("Decals", "uMaxSkinDecals", "35");
                } else if (val == "High") {
                        WritePrefsIni("Decals", "bDecals", "1");
                        WritePrefsIni("Decals", "bSkinnedDecals", "1");
                        WritePrefsIni("Decals", "uMaxDecals", "500");
                        WritePrefsIni("Decals", "uMaxSkinDecals", "50");
                } else {
                        WritePrefsIni("Decals", "bDecals", "1");
                        WritePrefsIni("Decals", "bSkinnedDecals", "1");
                        WritePrefsIni("Decals", "uMaxDecals", "1000");
                        WritePrefsIni("Decals", "uMaxSkinDecals", "100");
                }
                if (_platformManager.IsXbox()) xboxDecals = val; else steamDecals = val;
                break;
            case "pipboyfx":
                bool pbfx = (val == "true" || val == "1");
                if (!pbfx) {
                        WriteCustomIni("Pipboy", "bPipboyDisableFX", "1");
                        WriteCustomIni("Pipboy", "fPipboyScreenEmitIntensity", "1.25");
                        WriteCustomIni("Pipboy", "fPipboyScreenDiffuseIntensity", "0.15");
                        WriteCustomIni("Pipboy", "bPipboyEffectColorOnly", "1");
                } else {
                        WriteCustomIni("Pipboy", "bPipboyDisableFX", "0");
                        RemoveBothIniKeys("Pipboy", "fPipboyScreenEmitIntensity");
                        RemoveBothIniKeys("Pipboy", "fPipboyScreenDiffuseIntensity");
                        RemoveBothIniKeys("Pipboy", "bPipboyEffectColorOnly");
                }
                ScrubPipboyCrtFromPrefs();
                if (_platformManager.IsXbox()) xboxPipboyFx = pbfx; else steamPipboyFx = pbfx;
                if (writeIni) MarkPipboyCrtUserConfigured();
                break;
            case "volumquality":
                int vqLvl = val == "Low" ? 0 : val == "Medium" ? 1 : 2;
                int vqTex = vqLvl;
                WritePrefsIni("Display", "iVolumetricLightingQuality", vqLvl.ToString());
                WritePrefsIni("Display", "iVolumetricLightingTextureQuality", vqTex.ToString());
                if (_platformManager.IsXbox()) xboxVolumQuality = val; else steamVolumQuality = val;
                break;
            case "shadowres":
                WritePrefsIni("Display", "iShadowMapResolution", val);
                if (_platformManager.IsXbox()) xboxShadowRes = val; else steamShadowRes = val;
                break;
            case "shadowfilter":
                string sfVal = val == "Low" ? "0" : val == "Medium" ? "1" : "3";
                WritePrefsIni("Display", "uiShadowFilter", sfVal);
                WritePrefsIni("Display", "uiOrthoShadowFilter", sfVal);
                if (_platformManager.IsXbox()) xboxShadowFilter = val; else steamShadowFilter = val;
                break;
            case "focusshadows":
                bool dfs = (val == "true" || val == "1");
                int focusCnt = dfs ? 4 : 0;
                WritePrefsIni("Display", "iMaxFocusShadows", focusCnt.ToString());
                WritePrefsIni("Display", "iMaxFocusShadowsDialogue", focusCnt.ToString());
                if (_platformManager.IsXbox()) xboxFocusShadows = dfs; else steamFocusShadows = dfs;
                break;
            case "rendergrass":
                bool drg = (val == "true" || val == "1");
                WritePrefsIni("Grass", "bRenderGrass", drg ? "1" : "0");
                if (_platformManager.IsXbox()) xboxRenderGrass = drg; else steamRenderGrass = drg;
                break;
            case "grassfade":
                if (int.TryParse(val, out int gfVal)) {
                    string gfStr = gfVal.ToString("0.0000", CultureInfo.InvariantCulture);
                    WritePrefsIni("Grass", "fGrassStartFadeDistance", gfStr);
                    WritePrefsIni("Grass", "fGrassMaxStartFadeDistance", gfStr);
                    if (_platformManager.IsXbox()) xboxGrassFade = gfVal; else steamGrassFade = gfVal;
                }
                break;
            case "treedist":
                if (int.TryParse(val, out int tdVal)) {
                    string tdStr = tdVal.ToString("0.0000", CultureInfo.InvariantCulture);
                    WritePrefsIni("TerrainManager", "fTreeLoadDistance", tdStr);
                    WritePrefsIni("TerrainManager", "fBlockLevel0Distance", (tdVal * 2.4).ToString("0.0000", CultureInfo.InvariantCulture));
                    WritePrefsIni("TerrainManager", "fBlockLevel1Distance", (tdVal * 3.6).ToString("0.0000", CultureInfo.InvariantCulture));
                    WritePrefsIni("TerrainManager", "fBlockLevel2Distance", (tdVal * 4.4).ToString("0.0000", CultureInfo.InvariantCulture));
                    WritePrefsIni("TerrainManager", "fBlockMaximumDistance", (tdVal * 10.0).ToString("0.0000", CultureInfo.InvariantCulture));
                    if (_platformManager.IsXbox()) xboxTreeDist = tdVal; else steamTreeDist = tdVal;
                }
                break;
            case "texturequality":
                int tqLvl = val == "Low" ? 0 : val == "Medium" ? 1 : val == "High" ? 2 : 3;
                WritePrefsIni("Texture", "iTextureQualityLevel", tqLvl.ToString());
                if (val == "Low") {
                    WritePrefsIni("Texture", "iTextureMipSkipMinDimension", "512");
                    WritePrefsIni("Texture", "iLargeTextureArrayMipSkip", "1");
                } else {
                    string customIniTex = Path.Combine(documentsPath, $"{AppPaths.IniPrefix}Custom.ini");
                    RemoveIniKey(customIniTex, "Texture", "iTextureMipSkipMinDimension");
                    RemoveIniKey(Path.Combine(documentsPath, $"{AppPaths.IniPrefix}Prefs.ini"), "Texture", "iTextureMipSkipMinDimension");
                    WritePrefsIni("Texture", "iLargeTextureArrayMipSkip", "0");
                }
                if (_platformManager.IsXbox()) xboxTextureQuality = val; else steamTextureQuality = val;
                break;
            case "ssr":
                bool ssrOn = (val == "true" || val == "1");
                WritePrefsIni("LightingShader", "bScreenSpaceReflections", ssrOn ? "1" : "0");
                if (_platformManager.IsXbox()) xboxSsr = ssrOn; else steamSsr = ssrOn;
                break;
            case "rainocclusion":
                bool rainOn = (val == "true" || val == "1");
                WritePrefsIni("Weather", "iRainOcclusionMapResolution", rainOn ? "512" : "0");
                if (_platformManager.IsXbox()) xboxRainOcclusion = rainOn; else steamRainOcclusion = rainOn;
                break;
            case "npcshadowlights":
                bool npcSh = (val == "true" || val == "1");
                WritePrefsIni("Display", "bAllowShadowcasterNPCLights", npcSh ? "1" : "0");
                if (_platformManager.IsXbox()) xboxNpcShadowLights = npcSh; else steamNpcShadowLights = npcSh;
                break;
            case "decalsperframe":
                int maxDec = 100, maxSkin = 25;
                if (val == "Low") { maxDec = 50; maxSkin = 10; }
                else if (val == "Medium") { maxDec = 250; maxSkin = 35; }
                else if (val == "High") { maxDec = 500; maxSkin = 50; }
                WritePrefsIni("Display", "iMaxDecalsPerFrame", maxDec.ToString());
                WritePrefsIni("Display", "iMaxSkinDecalsPerFrame", maxSkin.ToString());
                if (_platformManager.IsXbox()) xboxDecalsPerFrame = val; else steamDecalsPerFrame = val;
                break;
            case "gridload":
                WriteBothInis("General", "uGridsToLoad", val);
                if (_platformManager.IsXbox()) xboxGridLoad = val; else steamGridLoad = val;
                break;
            case "cellloads":
                bool cellLd = (val == "true" || val == "1");
                WriteBothInis("General", "bBackgroundCellLoads", cellLd ? "1" : "0");
                if (_platformManager.IsXbox()) xboxCellLoads = cellLd; else steamCellLoads = cellLd;
                break;
            case "tiledlighting":
                bool tiled = (val == "true" || val == "1");
                WritePrefsIni("Display", "bComputeShaderDeferredTiledLighting", tiled ? "1" : "0");
                if (_platformManager.IsXbox()) xboxTiledLighting = tiled; else steamTiledLighting = tiled;
                break;
            case "skipsplash":
                bool skipLegacy = (val == "true" || val == "1");
                bool fastloadActive = _platformManager.IsXbox() ? xboxFastload : steamFastload;
                if (skipLegacy) {
                    WriteBothInis("General", "bSkipSplash", "1");
                    WriteBothInis("General", "sIntroSequence", "0");
                    WriteBothInis("General", "uMainMenuDelayBeforeAllowSkip", "0");
                    if (_platformManager.IsXbox()) { xboxSkipSplash = true; xboxFastload = true; }
                    else { steamSkipSplash = true; steamFastload = true; }
                } else if (!fastloadActive) {
                    RemoveBothIniKeys("General", "bSkipSplash");
                    RemoveBothIniKeys("General", "sIntroSequence");
                    RemoveBothIniKeys("General", "uMainMenuDelayBeforeAllowSkip");
                    if (_platformManager.IsXbox()) xboxSkipSplash = false; else steamSkipSplash = false;
                } else if (_platformManager.IsXbox()) xboxSkipSplash = false;
                else steamSkipSplash = false;
                break;
            case "gamma":
                double gammaVal;
                if (int.TryParse(val, out int gammaInt) && gammaInt >= 8 && gammaInt <= 14)
                    gammaVal = gammaInt / 10.0;
                else if (!double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out gammaVal))
                    break;
                gammaVal = Math.Max(gammaVal, 0.1);
                string gammaStr = gammaVal.ToString("0.0000", CultureInfo.InvariantCulture);
                WriteBothInis("Display", "fGamma", gammaStr);
                if (_platformManager.IsXbox()) xboxGamma = gammaVal; else steamGamma = gammaVal;
                break;
            case "glassshader":
                bool glass = (val == "true" || val == "1");
                WritePrefsIni("Display", "bEnableGlassShader", glass ? "1" : "0");
                if (_platformManager.IsXbox()) xboxGlassShader = glass; else steamGlassShader = glass;
                break;
            case "pbrshadows":
                bool pbr = (val == "true" || val == "1");
                WritePrefsIni("Display", "bEffectShaderAllowPBRShadows", pbr ? "1" : "0");
                if (_platformManager.IsXbox()) xboxPbrShadows = pbr; else steamPbrShadows = pbr;
                break;
            case "lodsky":
                if (int.TryParse(val, out int lodSkyUi)) {
                    float lodSkyMult = lodSkyUi / 10.0f;
                    string lsStr = lodSkyMult.ToString("0.0000", CultureInfo.InvariantCulture);
                    WritePrefsIni("LOD", "fLODFadeOutMultSkyCell", lsStr);
                    if (_platformManager.IsXbox()) xboxLodSky = lodSkyUi; else steamLodSky = lodSkyUi;
                }
                break;
            case "leafanim":
                if (int.TryParse(val, out int leafStart)) {
                    string ls = leafStart.ToString("0.0000", CultureInfo.InvariantCulture);
                    string le = (leafStart + 1000).ToString("0.0000", CultureInfo.InvariantCulture);
                    WritePrefsIni("Display", "fLeafAnimDampenDistStart", ls);
                    WritePrefsIni("Display", "fLeafAnimDampenDistEnd", le);
                    if (_platformManager.IsXbox()) xboxLeafAnim = leafStart; else steamLeafAnim = leafStart;
                }
                break;
            case "corpsehighlight":
                string chIni = val == "Off" ? "0" : val == "Low" ? "1" : "2";
                WritePrefsIni("Display", "uiShowCorpseHighlighting", chIni);
                if (_platformManager.IsXbox()) xboxCorpseHighlight = val; else steamCorpseHighlight = val;
                break;
            case "playernames":
                bool showNames = (val == "true" || val == "1");
                WritePrefsIni("Display", "bShowOtherPlayersNames", showNames ? "1" : "0");
                if (_platformManager.IsXbox()) xboxPlayerNames = showNames; else steamPlayerNames = showNames;
                break;
            case "playerpings":
                bool showPings = (val == "true" || val == "1");
                WritePrefsIni("Display", "bShowOtherPlayersPings", showPings ? "1" : "0");
                if (_platformManager.IsXbox()) xboxPlayerPings = showPings; else steamPlayerPings = showPings;
                break;
            case "conversationhistory":
                if (int.TryParse(val, out int convHist)) {
                    string chs = convHist.ToString("0.0000", CultureInfo.InvariantCulture);
                    WritePrefsIni("Display", "fConversationHistorySize", chs);
                    if (_platformManager.IsXbox()) xboxConversationHistory = convHist; else steamConversationHistory = convHist;
                }
                break;
            case "vatsblur":
                bool vatsBlur = (val == "true" || val == "1");
                WriteBothInis("VATS", "bVATSBlur", vatsBlur ? "1" : "0");
                if (_platformManager.IsXbox()) xboxVatsBlur = vatsBlur; else steamVatsBlur = vatsBlur;
                break;
        }

    }

    private void HandleRenameMod(string currentName, string newName, string details = "")
    {
        _modManager.RenameMod(currentName, newName, details);
        if (!string.IsNullOrWhiteSpace(_modManager.LastRenameFrom) &&
            !string.IsNullOrWhiteSpace(_modManager.LastRenameTo))
        {
            ReplaceModKeyEverywhere(_modManager.LastRenameFrom, _modManager.LastRenameTo);
            foreach (var (from, to) in _modManager.LastRenameCompanions)
                ReplaceModKeyEverywhere(from, to);
            RenameCreationInOtherBranchPresets(_modManager.LastRenameFrom, _modManager.LastRenameTo, _modManager.LastRenameCompanions);
        }
        SendDataToWeb();
    }

    private void RepairUnsafeArchiveNames()
    {
        try
        {
            if (IsGameRunning() || (virtualModMode && _modManager.HasPendingManagedArtifacts())) return;
            foreach (var (from, to) in _modManager.RepairUnsafeArchiveNames())
            {
                ReplaceModKeyEverywhere(from, to);
                RenameCreationInOtherBranchPresets(from, to, Array.Empty<(string, string)>());
            }
        }
        catch (Exception ex)
        {
            LogError($"[MODS] Repairing archive names failed: {ex.Message}");
        }
    }

    private void ReplaceModKeyEverywhere(string oldKey, string newKey)
    {
        bool changed = false;
        var presets = LoadModPresetsDictionary();
        foreach (var preset in presets.Values)
        {
            if (ReplaceModKeyInList(preset.Mods, oldKey, newKey)) changed = true;
            if (ReplaceModKeyInList(preset.Enabled, oldKey, newKey)) changed = true;
        }
        if (changed) PersistModPresets(presets);

        bool profilesChanged = false;
        foreach (var profile in profiles)
        {
            if (ReplaceModKeyInList(profile.ProfileMods, oldKey, newKey)) profilesChanged = true;
            if (ReplaceModKeyInList(profile.EnabledMods, oldKey, newKey)) profilesChanged = true;
        }
        if (profilesChanged) SaveProfiles();
    }

    private static bool ReplaceModKeyInList(List<string> list, string oldKey, string newKey)
    {
        if (list == null || list.Count == 0) return false;
        bool changed = false;
        for (int i = 0; i < list.Count; i++)
        {
            string stored = list[i] ?? "";
            string norm = stored.Replace('\\', '/').Trim();
            bool disabled = norm.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase);
            if (disabled) norm = norm.Substring("Disabled/".Length);
            string oldNorm = (oldKey ?? "").Replace('\\', '/').Trim();
            if (oldNorm.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
                oldNorm = oldNorm.Substring("Disabled/".Length);
            if (!string.Equals(norm, oldNorm, StringComparison.OrdinalIgnoreCase)) continue;
            string newNorm = (newKey ?? "").Replace('\\', '/').Trim();
            if (newNorm.StartsWith("Disabled/", StringComparison.OrdinalIgnoreCase))
                newNorm = newNorm.Substring("Disabled/".Length);
            list[i] = disabled ? "Disabled/" + newNorm : newNorm;
            changed = true;
        }
        return changed;
    }

    private void HandleSaveModDetails(string name, string details = "")
    {
        _modManager.SaveModDetails(name, details);
        SendDataToWeb();
    }

    private static bool IsEditableModConfigExtension(string relativePath)
    {
        string ext = Path.GetExtension(relativePath ?? "").ToLowerInvariant();
        return EditableModConfigExtensions.Contains(ext);
    }

    private bool TryResolveOwnedEditableFile(string modKey, string relativePath, out string fullPath, out string error)
    {
        fullPath = "";
        error = "";
        try
        {
            if (_modManager == null)
            {
                error = "Mod manager not ready.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(modKey) || string.IsNullOrWhiteSpace(relativePath))
            {
                error = "Missing mod key or file path.";
                return false;
            }

            string relNorm = relativePath.Replace("\\", "/").Trim();
            if (relNorm.Contains("..", StringComparison.Ordinal))
            {
                error = "Invalid path.";
                return false;
            }

            if (!IsEditableModConfigExtension(relNorm))
            {
                error = "This file type is not editable.";
                return false;
            }

            string modKeyNorm = modKey.Replace("\\", "/").Trim();

            bool selfOwnedConfig =
                string.Equals(modKeyNorm, relNorm, StringComparison.OrdinalIgnoreCase) ||
                (modKeyNorm.EndsWith("/" + Path.GetFileName(relNorm), StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(Path.GetFileName(modKeyNorm), Path.GetFileName(relNorm), StringComparison.OrdinalIgnoreCase));

            if (!selfOwnedConfig)
            {
                var meta = _modManager.GetMetadataForMod(modKeyNorm);
                if (meta == null)
                {
                    error = "Mod metadata record not found.";
                    LogActivity($"[MOD_FILE] No metadata for key='{modKeyNorm}' rel='{relNorm}'");
                    return false;
                }

                bool owned = (meta.Files ?? new List<string>())
                    .Any(f => string.Equals((f ?? "").Replace("\\", "/").Trim(), relNorm, StringComparison.OrdinalIgnoreCase));
                if (!owned)
                {
                    error = "This file is not part of that mod.";
                    LogActivity($"[MOD_FILE] Not owned: key='{modKeyNorm}' rel='{relNorm}' files=[{string.Join(", ", meta.Files ?? new List<string>())}]");
                    return false;
                }
            }

            string? resolvedFull = _modManager.ResolveListKeyToFullPath(relNorm);
            if (string.IsNullOrWhiteSpace(resolvedFull))
            {
                error = "Failed to resolve file path.";
                LogActivity($"[MOD_FILE] Path resolve failed for '{relNorm}'");
                return false;
            }

            fullPath = Path.GetFullPath(resolvedFull);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            LogError($"[MOD_FILE] Resolve failed: {ex.Message}");
            return false;
        }
    }

    private void HandleReadModFile(string modKey, string relativePath)
    {
        try
        {
            if (!TryResolveOwnedEditableFile(modKey, relativePath, out var fullPath, out var error))
            {
                LogActivity($"[MOD_FILE] READ failed key='{modKey}' rel='{relativePath}': {error}");
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "MOD_FILE_CONTENT",
                    name = modKey,
                    relativePath = relativePath,
                    error = error,
                    content = ""
                }));
                return;
            }

            string encoding = TextFileEncoding.Utf8;
            string content = File.Exists(fullPath)
                ? TextFileEncoding.Read(fullPath, out encoding)
                : "";

            LogActivity($"[MOD_FILE] READ ok key='{modKey}' path='{fullPath}' bytes={content.Length} encoding={encoding}");
            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "MOD_FILE_CONTENT",
                name = modKey,
                relativePath = relativePath,
                content = content,
                encoding = encoding,
                encodingLabel = TextFileEncoding.Label(encoding)
            }));
        }
        catch (Exception ex)
        {
            LogError($"[MOD_FILE] READ exception: {ex.Message}");
            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "MOD_FILE_CONTENT",
                name = modKey,
                relativePath = relativePath,
                error = ex.Message,
                content = ""
            }));
        }
    }

    private void HandleWriteModFile(string modKey, string relativePath, string content, bool applyToIni = false, string encodingToken = "")
    {
        try
        {
            if (!TryResolveOwnedEditableFile(modKey, relativePath, out var fullPath, out var error))
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "MOD_FILE_WRITE_RESULT",
                    ok = false,
                    name = modKey,
                    relativePath = relativePath,
                    error = error
                }));
                return;
            }

            string ext = Path.GetExtension(relativePath ?? "").ToLowerInvariant();
            if (string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var _ = JsonDocument.Parse(content ?? "", new JsonDocumentOptions
                    {
                        AllowTrailingCommas = true,
                        CommentHandling = JsonCommentHandling.Skip
                    });
                }
                catch (Exception jex)
                {
                    SendMessageToWeb(JsonSerializer.Serialize(new
                    {
                        type = "MOD_FILE_WRITE_RESULT",
                        ok = false,
                        name = modKey,
                        relativePath = relativePath,
                        error = $"Invalid JSON: {jex.Message}"
                    }));
                    return;
                }
            }

            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            if (applyToIni && AppPaths.IsF76AddToOverlayFileName(relativePath) &&
                string.IsNullOrWhiteSpace(AppPaths.DocumentsPath))
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "MOD_FILE_WRITE_RESULT",
                    ok = false,
                    name = modKey,
                    relativePath = relativePath,
                    error = "Documents path is not set. Configure it in Settings, then try again."
                }));
                return;
            }

            bool isIni = string.Equals(ext, ".ini", StringComparison.OrdinalIgnoreCase);
            string encodingName = TextFileEncoding.Normalize(encodingToken);
            if (isIni && encodingName == TextFileEncoding.Utf8Bom)
                encodingName = TextFileEncoding.Utf8;
            Encoding fileEncoding = TextFileEncoding.GetEncoding(encodingName, strictEncode: true);
            try
            {
                fileEncoding.GetByteCount(content ?? "");
            }
            catch (EncoderFallbackException)
            {
                string label = TextFileEncoding.Label(encodingName);
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "MOD_FILE_WRITE_RESULT",
                    ok = false,
                    name = modKey,
                    relativePath = relativePath,
                    error = $"Can't save: some characters aren't supported by {label}. Remove or replace them, then try again.",
                    errorKey = "config_editor_encoding_unsupported",
                    errorArgs = new[] { label }
                }));
                return;
            }

            if (isIni)
                GameConfigManager.WriteIniText(fullPath, content ?? "", fileEncoding);
            else
                File.WriteAllText(fullPath, content ?? "", fileEncoding);

            int? applied = null;
            string? appliedTarget = null;
            if (applyToIni && AppPaths.IsF76AddToOverlayFileName(relativePath))
            {
                string overlayName = Path.GetFileName(relativePath) ?? relativePath;
                applied = _configManager.ApplyF76AddToOverlay(overlayName, out appliedTarget);
                LogActivity($"[F76-Manager-AddTo] Saved overlay and applied {applied} key(s) → {appliedTarget ?? "(unknown)"}.");
            }
            else
            {
                _modManager.RefreshLiveRuntimeConfigCopy(relativePath ?? "");
            }

            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "MOD_FILE_WRITE_RESULT",
                ok = true,
                name = modKey,
                relativePath = relativePath,
                applied = applied,
                appliedTarget = appliedTarget
            }));

            RefreshConflictCount();
            SendDataToWeb();
        }
        catch (Exception ex)
        {
            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "MOD_FILE_WRITE_RESULT",
                ok = false,
                name = modKey,
                relativePath = relativePath,
                error = ex.Message
            }));
        }
    }

    private void HandleAdoptDataFile(string relativePath, string targetMod)
    {
        try
        {
            string relNorm = (relativePath ?? "").Replace("\\", "/").Trim();
            if (string.IsNullOrWhiteSpace(relNorm))
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "MOD_FILE_ADOPT_RESULT",
                    ok = false,
                    relativePath = relativePath,
                    targetMod = targetMod,
                    error = "Missing relativePath."
                }));
                return;
            }

            if (!IsEditableModConfigExtension(relNorm))
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "MOD_FILE_ADOPT_RESULT",
                    ok = false,
                    relativePath = relativePath,
                    targetMod = targetMod,
                    error = "This file type is not adoptable."
                }));
                return;
            }

            string dataRoot = AppPaths.DataPath;
            string sourceFull = Path.GetFullPath(Path.Combine(dataRoot, relNorm.Replace("/", "\\")));
            string rootFull = Path.GetFullPath(dataRoot);
            if (!sourceFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "MOD_FILE_ADOPT_RESULT",
                    ok = false,
                    relativePath = relativePath,
                    targetMod = targetMod,
                    error = "Invalid path."
                }));
                return;
            }
            if (!File.Exists(sourceFull))
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "MOD_FILE_ADOPT_RESULT",
                    ok = false,
                    relativePath = relativePath,
                    targetMod = targetMod,
                    error = "File not found in Data."
                }));
                return;
            }

            var loadMeta = _modManager.GetType()
                .GetMethod("LoadMetadata", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var resolveKey = _modManager.GetType()
                .GetMethod("ResolveMetadataKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var saveMeta = _modManager.GetType()
                .GetMethod("SaveMetadata", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

            if (loadMeta == null || resolveKey == null || saveMeta == null)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "MOD_FILE_ADOPT_RESULT",
                    ok = false,
                    relativePath = relativePath,
                    targetMod = targetMod,
                    error = "Metadata helpers not available."
                }));
                return;
            }

            var allMeta = loadMeta.Invoke(_modManager, Array.Empty<object>()) as Dictionary<string, ModManager.ModMetadata>
                          ?? new Dictionary<string, ModManager.ModMetadata>(StringComparer.OrdinalIgnoreCase);

            string resolvedTarget = resolveKey.Invoke(_modManager, new object[] { allMeta, targetMod }) as string ?? "";
            if (string.IsNullOrWhiteSpace(resolvedTarget) || !allMeta.TryGetValue(resolvedTarget, out var meta) || meta == null)
            {
                SendMessageToWeb(JsonSerializer.Serialize(new
                {
                    type = "MOD_FILE_ADOPT_RESULT",
                    ok = false,
                    relativePath = relativePath,
                    targetMod = targetMod,
                    error = "Target mod not found."
                }));
                return;
            }

            meta.Files ??= new List<string>();
            bool alreadyOwned = meta.Files.Any(f => string.Equals((f ?? "").Replace("\\", "/").Trim(), relNorm, StringComparison.OrdinalIgnoreCase));
            if (!alreadyOwned)
            {
                meta.Files.Add(relNorm);
            }

            string existingLooseKey = resolveKey.Invoke(_modManager, new object[] { allMeta, relNorm }) as string ?? "";
            if (!string.IsNullOrWhiteSpace(existingLooseKey) &&
                !string.Equals(existingLooseKey, resolvedTarget, StringComparison.OrdinalIgnoreCase) &&
                allMeta.ContainsKey(existingLooseKey))
            {
                allMeta.Remove(existingLooseKey);
            }

            allMeta[resolvedTarget] = meta;
            saveMeta.Invoke(_modManager, new object[] { allMeta });

            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "MOD_FILE_ADOPT_RESULT",
                ok = true,
                relativePath = relNorm,
                targetMod = resolvedTarget,
                alreadyOwned = alreadyOwned
            }));

            SendDataToWeb();
        }
        catch (Exception ex)
        {
            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "MOD_FILE_ADOPT_RESULT",
                ok = false,
                relativePath = relativePath,
                targetMod = targetMod,
                error = ex.Message
            }));
        }
    }

    private void HandleGetIniContent(string type)
    {
        try
        {
            string fileName = type == "prefs" ? $"{AppPaths.IniPrefix}Prefs.ini" : $"{AppPaths.IniPrefix}Custom.ini";
            string path = Path.Combine(documentsPath, fileName);
            string content = "";

            if (File.Exists(path))
            {
                content = File.ReadAllText(path);
            }

            string json = JsonSerializer.Serialize(new { 
                type = "INI_CONTENT", 
                iniType = type, 
                content = content 
            });
            SendMessageToWeb(json);
        }
        catch (Exception ex)
        {
            SendStatusMessage("error", $"Failed to load INI: {ex.Message}", "ini_load_error", new object[] { ex.Message });
        }
    }

    private void HandleSaveIniContent(string type, string content)
    {
        try
        {
            string fileName = type == "prefs" ? $"{AppPaths.IniPrefix}Prefs.ini" : $"{AppPaths.IniPrefix}Custom.ini";
            string path = Path.Combine(documentsPath, fileName);

            if (File.Exists(path))
            {
                try { File.Copy(path, path + ".bak", true); } catch (Exception ex) { LogError($"[INI-SAVE] Failed to create backup for {fileName}: {ex.Message}"); }
            }

            GameConfigManager.WriteIniTextNoBom(path, content);
            
            SendStatusMessage("success", $"{fileName} saved successfully.", "ini_save_success");
            
            LogActivity($"[INI-SAVE] Saved {fileName} and created backup.");
        }
        catch (Exception ex)
        {
            SendStatusMessage("error", $"Failed to save INI: {ex.Message}", "ini_save_error");
        }
    }


    private static readonly string FallbackEnglish = """
{
  "install_paths": "Installation Paths",
  "manager_preferences": "Manager Preferences",
  "minimize_to_tray": "Minimize to Tray",
  "ui_animations": "UI Animations",
  "platform_badge_glow": "Platform Badge Glow (Steam/Xbox)",
  "platform_badge_glow_desc": "Adds a glow effect to the Steam/Xbox platform badge in the sidebar.",
  "sync_platforms": "Sync Platforms (Steam/Xbox)",
  "auto_conflict_override": "Auto Conflict Override",
  "ignore_archive_ini": "Ignore config files in mod archives",
  "ignore_archive_ini_desc": "When importing ZIP/7z/RAR mods, skip any config files inside (.ini, .json, .txt, .toml) so only the BA2/plugin files are installed. Your existing config files are never changed.",
  "virtual_mod_mode": "Virtual Mod Mode",
  "advanced_maintenance": "Advanced Maintenance",
  "save_changes": "Save Changes",
  "backup_all": "Backup All",
  "backup_inis": "Backup INIs",
  "backup_mods": "Backup Mods",
  "backup_configs": "Backup Configs",
  "configs_backed_up": "Config files backed up under Backups/Configs for this platform.",
  "no_config_files_to_backup": "No config files found to backup.",
  "configs_backup_failed": "Config backup failed.",
  "reset_config": "Reset Config",
  "clear_cache": "Clear Cache",
  "game_path": "Game Installation Path",
  "documents_path": "Documents / INI Path",
  "local_appdata_path": "Local AppData (plugins.txt)",
  "strings_path": "Strings Mod Path",
  "manager_settings_desc": "Configure your F76 Manager environment.",
  "settings_paths_desc": "Set game, documents, and mod paths.",
  "settings_advanced_desc": "Backup INI files, reset config, or clear cache.",
  "ui_language_label": "UI Language:",
  "ui_theme_label": "UI Theme:",
  "theme_fallout": "Fallout (default)",
  "theme_vault_tec": "Vault-Tec Blue",
  "theme_red_black": "Red & Black",
  "theme_black_white": "Enclave",
  "game_path_placeholder": "Game EXE folder",
  "docs_path_placeholder": "My Games folder",
  "local_appdata_path_placeholder": "Fallout76 AppData folder",
  "strings_path_placeholder": "Data/Strings folder",
  "created_for_wastelanders": "Created for the Wastelanders",
  "auto_detect": "Auto Detect",
  "welcome_back_hero": "Welcome back, {0}.",
  "hero_desc": "Appalachia is waiting. Your configuration is optimal.",
  "hero_desc_attention": "Appalachia is waiting. Your configuration needs attention.",
  "update_title": "App update",
  "update_desc": "Check Nexus Mods for a newer F76 Manager. Your mods, tweaks, bundles, and profiles stay on disk. Only the app and Tools folder are replaced.",
  "update_installed": "Installed version",
  "update_latest": "Latest on Nexus",
  "update_checking": "Checking Nexus Mods…",
  "update_up_to_date": "You are on the latest version.",
  "update_available": "Version {0} is available.",
  "update_install": "Download and install",
  "update_open_nexus": "Update F76 Manager",
  "update_login_required": "Sign in with Nexus Mods in Settings to check for updates.",
  "update_go_settings": "Open Settings",
  "update_nxm_started": "F76 Manager update received from Nexus. Installing…",
  "update_installing": "Downloading update… {0}%",
  "update_preparing": "Preparing update. The app will close and reopen.",
  "update_failed": "Update failed: {0}",
  "update_cancel": "Cancel update",
  "update_cancelling": "Cancelling update…",
  "update_cancelled": "Update cancelled.",
  "update_badge": "New",
  "update_changelog": "Changelog",
  "update": "Update",
  "play_fallout_76": "Play Fallout 76",
  "launch_game_with_mods": "Launch the game with current mods",
  "apply_changes": "Apply Changes",
  "save_sync_ini": "Save and sync INI settings",
  "deploy_mods": "Deploy Mods",
  "update_load_order": "Update load order and BA2 files",
  "test_config": "Test Config",
  "run_integrity_check": "Run integrity check",
  "join_discord": "Join Discord",
  "join_discord_desc": "Get Help and Report Issues",
  "join_github": "GitHub",
  "join_github_desc": "View releases and report issues",
  "add_button": "Add Button",
  "add_button_desc": "Add a quick action",
  "remove_button": "Remove",
  "add_quick_action": "Add Quick Action",
  "nexus_tip_title": "Tip:",
  "nexus_tip_desc": "Sign in with Nexus Mods in Settings for one-click downloads.",
  "login_to_nexus": "Sign in with Nexus Mods",
  "dismiss": "Dismiss",
  "login_success": "Signed in to Nexus Mods.",
  "nexus_logout_success": "Signed out of Nexus Mods.",
  "manager_settings_saved": "Manager settings saved.",
  "nexus_connection": "Nexus Mods",
  "nexus_connected": "Signed in to Nexus Mods",
  "nexus_logout": "Sign out",
  "nexus_login": "Sign in with Nexus Mods",
  "nexus_connected_desc": "Your Nexus account is connected. Credentials are stored locally on this computer only.",
  "nexus_login_desc": "Sign in with your Nexus account to search and download mods in-app.",
  "nexus_sso_pending": "Nexus Mods sign-in will be available after this application is registered with Nexus Mods.",
  "nexus_sso_pending_title": "Nexus Mods integration pending",
  "nexus_sso_pending_desc": "In-app Nexus search and downloads require application registration with Nexus Mods. Use Mod Manager Download on the Nexus website — F76 Manager will import mods via NXM links.",
  "nexus_auth_unavailable": "Nexus Mods sign-in is not available until this application is registered with Nexus Mods.",
  "nexus_login_required_title": "Sign in with Nexus Mods",
  "nexus_login_sso_hint": "Opens your browser to authorize this application with your Nexus account.",
  "dashboard": "Dashboard",
  "mods": "Mods",
  "bundle": "Bundle",
  "tweaks": "Tweaks",
  "pip_boy": "Pip-Boy",
  "profiles": "Profiles",
  "logs": "Logs",
  "settings": "Settings",
  "cancel": "Cancel",
  "delete": "Delete",
  "create": "Create",
  "edit": "Edit",
  "enable": "Enable",
  "disable": "Disable",
  "ok": "OK",
  "name": "Name",
  "save": "Save",
  "apply": "Apply",
  "reset": "Reset",
  "refresh": "Refresh",
  "rename": "Rename",
  "delete_file": "Delete File",
  "all_mods": "All Mods",
  "uncategorized": "Uncategorized",
  "add_mod": "Add Mod",
  "deploy_n_mods": "Deploy {0} Mods",
  "no_mods_found": "No mods found",
  "no_mods_hint": "Drag and drop mods or preset packs (.f76presetpack) here, or use the \"Add Mod\" button to get started.",
  "add_first_mod": "Add Your First Mod",
  "new_preset_prompt": "Enter new preset name:",
  "delete_preset": "Delete Preset",
  "delete_preset_confirm": "Delete Preset \"{0}\"? Mods will remain in your list.",
  "cannot_delete_default_preset": "The Default preset cannot be deleted.",
  "preset_add_to": "Add to \"{0}\"",
  "preset_remove_from": "Remove from \"{0}\"",
  "preset_in_all_presets": "Already in every preset",
  "preset_added_to": "Added to preset \"{0}\".",
  "preset_imported": "Preset imported.",
  "preset_import_missing": "Preset imported. {0} mod(s) in the preset are not installed.",
  "preset_import_failed": "Preset import failed.",
  "preset_exported": "Preset exported.",
  "preset_export_failed": "Preset export failed.",
  "preset_pack_exported": "Preset pack exported (mods + Nexus metadata).",
  "preset_pack_imported": "Preset pack imported (mods + Nexus metadata).",
  "preset_pack_invalid": "Preset pack is missing preset.json.",
  "preset_not_found": "Preset not found.",
  "preset_apply_failed": "Failed to apply preset.",
  "cat_performance": "Performance",
  "cat_graphics": "Graphics",
  "cat_network": "Network",
  "tweak_godrays": "Godrays",
  "tweak_godrays_desc": "Volumetric lighting from the sun. Turn off for a small FPS boost.",
  "tweak_grass": "Grass",
  "tweak_grass_desc": "Ground grass and foliage. Turn off to improve visibility and performance in forest areas.",
  "tweak_shadows": "Shadow Quality",
  "tweak_shadows_desc": "Adjust the distance and resolution of shadows.",
  "tweak_fastload": "Faster Loading",
  "tweak_fastload_desc": "Reduces fade-in times, skips intro splash, and loads into worlds faster.",
  "tweak_fastload_warning": "May freeze on startup. If that happens, close the game completely and launch again.",
  "version": "Version",
  "mod_update_available": "Update This Mod",
  "mod_already_up_to_date": "This mod is already up to date.",
  "mod_nexus_link_unverified": "Nexus link not verified — add file ID in Edit",
  "rename_mod_nexus_file_id_label": "Nexus file ID",
  "rename_mod_nexus_file_id_placeholder": "e.g. 98765",
  "rename_mod_nexus_file_id_hint": "From the mod's Files tab on Nexus (file_id). Required for accurate update checks.",
  "rename_mod_nexus_uploaded_label": "File uploaded (Unix timestamp)",
  "rename_mod_nexus_uploaded_placeholder": "Optional",
  "mod_update_starting": "Downloading mod update from Nexus...",
  "mod_update_remove_confirm": "Remove the previous version of \"{0}\"? The new update is already installed.",
  "mod_update_remove_cancelled": "Kept the previous version of {0}. Both versions remain in your mod list.",
  "mod_update_unavailable": "This mod is not linked to Nexus or no update file is available.",
  "mod_update_replaced": "Mod update installed. Removed previous version of {0}.",
  "mod_nexus_link_saved": "Nexus link saved for this mod.",
  "rename_mod_tabs_label": "Mod editor sections",
  "rename_mod_tab_general": "Details",
  "rename_mod_tab_nexus": "Nexus",
  "rename_mod_nexus_heading": "Nexus tracking",
  "rename_mod_nexus_hint": "Link this mod to its Nexus page so the manager can check for updates.",
  "rename_mod_nexus_url_label": "Nexus URL",
  "rename_mod_nexus_url_placeholder": "https://www.nexusmods.com/fallout76/mods/12345",
  "rename_mod_nexus_mod_id_label": "Nexus Mod ID",
  "rename_mod_nexus_version_label": "Installed version",
  "tweak_vsync": "VSync",
  "tweak_vsync_desc": "Synchronizes frame rate with your monitor refresh rate to reduce screen tearing.",
  "tweak_vsync_warning": "When turning VSync off, set your FPS cap below via Frame Rate Cap, and match it in your GPU driver (NVIDIA Control Panel / AMD Adrenalin).",
  "tweak_ao": "Ambient Occlusion",
  "tweak_ao_desc": "Adds contact shadows where surfaces meet. Turn off for a performance gain at the cost of depth detail.",
  "tweak_blood": "Blood Splatter",
  "tweak_blood_desc": "Blood splatter decals on surfaces. Turn off for a small performance boost and clearer visuals.",
  "tweak_fpscap": "Frame Rate Cap",
  "tweak_fpscap_desc": "60 enables VSync. Higher values disable VSync and auto-apply on NVIDIA GPUs. AMD users: set the same limit in AMD Adrenalin.",
  "tweak_save_btn": "Save Changes",
  "tweak_edit_ini_btn": "Edit INI",
  "ini_editor_title": "INI Editor",
  "ini_tab_custom": "Custom.ini",
  "ini_tab_prefs": "Prefs.ini",
  "ini_save_success": "INI file saved successfully.",
  "ini_save_error": "Failed to save INI file.",
  "tweak_changes_pending": "You have unsaved changes.",
  "tweak_saved_msg": "Tweaks saved successfully.",
  "no_changes_to_save": "No changes to save.",
  "discard_changes": "Discard Changes",
  "tweak_fov": "World / Third-Person FOV",
  "tweak_fov_desc": "Third-person / world camera FOV as shown in game on 16:9. Saved to Fallout76Custom.ini [Display] fDefaultWorldFOV as the engine value (in-game × 3/4, e.g. 135 → 101.25).",
  "tweak_motionblur": "Motion Blur",
  "tweak_motionblur_desc": "Enable or disable background blur, radial blur, lens flare, and bokeh effects.",
  "tweak_dof": "Depth of Field",
  "tweak_dof_desc": "Blurs distant objects for a cinematic look. Turn off to keep the image sharp and improve clarity.",
  "tweak_lensflare": "Lens Flares",
  "tweak_lensflare_desc": "Lens flares from bright light sources. Turn off to remove the effect.",
  "tweak_extrablur": "Extra Blur Effects",
  "tweak_extrablur_desc": "Radial blur and bokeh-style post effects. Turn off for a crisper image.",
  "tweak_vatsblur": "VATS Blur",
  "tweak_vatsblur_desc": "Enable or disable background blur while VATS targeting is active.",
  "tweak_taa": "Anti-Aliasing",
  "tweak_taa_desc": "Choose between TAA, FXAA, or None.",
  "tweak_aniso": "Anisotropic Filtering",
  "tweak_aniso_desc": "Improves clarity of textures viewed at an angle.",
  "tweak_water": "Water Quality",
  "tweak_water_desc": "Adjust reflections and displacement of water surfaces.",
  "tweak_lod": "Draw Distance (LOD)",
  "tweak_lod_desc": "Controls how far away items and characters appear before popping in.",
  "tweak_decals": "Decal Quantity",
  "tweak_decals_desc": "Controls the number of bullet holes, scorch marks, and blood splatters.",
  "tweak_pipboyfx": "Pip-Boy CRT Effect",
  "tweak_pipboyfx_desc": "Scanlines and screen curve on the Pip-Boy display. Turn off for a flat, crisp screen.",
  "tweak_pipboyfx_warning": "Turning the CRT effect off may make your Pip-Boy difficult or impossible to see and use. Turn this setting back on if that happens.",
  "tweak_ping": "Network Optimization",
  "tweak_ping_desc": "Attempts to reduce latency and jitter.",
  "tweak_bandwidth": "Bandwidth Uncap",
  "tweak_bandwidth_desc": "Allow the game to use more available bandwidth.",
  "opt_low": "Low",
  "opt_medium": "Medium",
  "opt_high": "High",
  "opt_ultra": "Ultra",
  "opt_60": "60",
  "opt_90": "90",
  "opt_120": "120",
  "opt_144": "144",
  "opt_unlimited": "Unlimited",
  "opt_none": "None",
  "opt_fxaa": "FXAA",
  "opt_taa": "TAA",
  "opt_4x": "4x",
  "opt_8x": "8x",
  "opt_16x": "16x",
  "quick_presets": "Quick Presets",
  "search_mods_placeholder": "Search mods...",
  "applied_preset_banner": "Applied {0} preset!",
  "pip_boy_desc": "Customize your Pip-Boy and Flashlight color.",
  "presets_label": "PRESETS",
  "custom_values_label": "CUSTOM VALUES",
  "preset_classic": "Classic",
  "preset_amber": "Amber",
  "preset_blue": "Blue",
  "preset_white": "White",
  "interface_tab_pipboy": "Pip-Boy",
  "interface_tab_quickboy": "Quick-Boy",
  "interface_tab_pa": "Power Armor",
  "interface_sync_label": "Sync All Colors",
  "interface_sync_desc": "Apply the same color to Pip-Boy, Quick-Boy, and Power Armor.",
  "interface_settings": "Settings",
  "interface_not_set": "Not yet configured in your INI. Set a color and click Apply to add it.",
  "quickboy_desc": "Customize your Quick-Boy overlay color.",
  "pa_desc": "Customize your Pip-Boy color while in Power Armor.",
  "configuration_profiles": "Configuration Profiles",
  "profiles_desc": "Create snapshots of your mods and settings for easy switching.",
  "profile_name_placeholder": "Profile Name (e.g. Ultra Graphics)",
  "create_from_current": "Create from Current",
  "tag_active": "Active",
  "tag_inactive": "Inactive",
  "switch": "Switch",
  "profiles_tip": "Each profile saves its own unique set of enabled mods, load order, and game settings. Switching profiles automatically applies these changes.",
  "delete_profile_confirm": "Are you sure you want to delete profile \"{0}\"?",
  "activity_log": "Activity Log",
  "error_log": "Error Log",
  "settings_saved": "Settings saved successfully.",
  "game_launched": "Game launched successfully!",
  "launching_game_via_platform": "Launching Fallout 76 through {0}...",
  "game_exe_not_found": "Game executable not found. Please check your path in Settings.",
  "changes_applied": "Changes applied successfully.",
  "config_test_success": "Configuration test successful.",
  "config_test_success_with_warnings": "Game install looks valid, but some optional paths or tools need attention. See the activity log for details.",
  "config_test_game_path_empty": "Game path is not set. Choose your Fallout 76 folder in Settings.",
  "config_test_game_path_missing": "Game folder not found: {0}",
  "config_test_data_missing": "Game Data folder not found under: {0}",
  "save_settings_failed": "Failed to save settings.",
  "interface_colors_updated": "Interface colors updated.",
  "interface_colors_synced": "All interface colors synced.",
  "import_no_new_files": "Import finished. No new mod files were added.",
  "nexus_download_complete": "Download complete. Importing {0}...",
  "nexus_download_premium": "Direct Nexus downloads require Premium. Opening the mod page — use Slow Download or Mod Manager Download.",
  "nexus_download_free_user": "Free Nexus account: opening Mod Manager Download in your browser. Confirm once — F76 Manager will import automatically.",
  "bulk_update_opened_in_browser": "Free Nexus account: opened {0} mod page(s) in your browser. Confirm each download — F76 Manager will import and replace them automatically.",
  "nexus_download_forbidden": "Nexus blocked the download request. Try reconnecting your Nexus account in Settings, or download from the opened mod page.",
  "nexus_collection_heading": "Import Nexus Collection",
  "nexus_collection_desc": "Paste a collection URL to download all mods via the Nexus API.",
  "nexus_collection_url_placeholder": "https://www.nexusmods.com/games/fallout76/collections/y0zdof/mods",
  "nexus_collection_import": "Import",
  "nexus_collection_fetching": "Fetching collection from Nexus...",
  "nexus_collection_queueing": "Queueing {0} mods from \"{1}\"...",
  "nexus_collection_started": "Starting collection import: {0} ({1} mods)...",
  "nexus_collection_download_progress": "Collection download {0}% ({1}/{2})",
  "nexus_collection_progress": "Collection download {0}/{1}: {2}",
  "nexus_collection_complete": "Collection \"{0}\" queued: {1} mod(s) downloading.",
  "nexus_collection_complete_partial": "Collection \"{0}\" finished with {1} queued and {2} skipped/failed.",
  "nexus_collection_login_required": "Log in to Nexus Mods in Settings before importing a collection.",
  "nexus_collection_invalid_link": "Unsupported collection link. Log in to Nexus Mods and try again, or paste the collection URL in Settings.",
  "nexus_collection_invalid_url": "Invalid Nexus collection URL.",
  "nexus_collection_missing_input": "Provide a collection URL or slug.",
  "nexus_collection_in_progress": "A collection import is already in progress.",
  "nexus_collection_fetch_failed": "Failed to fetch collection from Nexus.",
  "nexus_collection_empty": "Collection has no downloadable mods.",
  "nexus_collection_mod_skipped": "Skipped a collection mod (file {0}) — could not resolve mod info.",
  "nexus_collection_mod_failed": "Failed to queue mod file {0}: {1}",
  "removed_mod_from_profile": "Removed '{0}' from profile.",
  "remove_from_profile": "Remove from Profile",
  "remove_mod_from_profile_confirm": "Remove \"{0}\" from profile \"{1}\"? It will remain available in your other profiles.",
  "remove_all_mods_from_profile": "Remove All from Profile",
  "remove_all_mods_from_profile_confirm": "Remove all {0} mods from profile \"{1}\"? Your mod files will remain available in other profiles.",
  "removed_all_mods_from_profile": "Removed {0} mod(s) from profile.",
  "remove_all_configs_from_profile": "Remove All from Profile",
  "remove_all_configs_from_profile_confirm": "Remove all {0} config files from profile \"{1}\"? They will remain available in other profiles.",
  "removed_all_configs_from_profile": "Removed {0} config file(s) from profile.",
  "remove_from_preset": "Remove from Preset",
  "remove_mod_from_preset_confirm": "Remove \"{0}\" from preset \"{1}\"? It will remain available in your other presets.",
  "removed_mod_from_preset": "Removed '{0}' from preset '{1}'.",
  "removed_all_mods_from_preset": "Removed {0} mod(s) from preset '{1}'.",
  "removed_all_configs_from_preset": "Removed {0} config file(s) from preset '{1}'.",
  "delete_success": "Deleted bundle file: {0}",
  "delete_failed": "Failed to delete bundle file.",
  "delete_mod_failed": "Delete failed: {0}",
  "mod_updated_status": "{0} updated to {1}.",
  "update_metadata_failed": "Failed to update mod metadata.",
  "profile_created": "Profile '{0}' created ({1}).",
  "profile_exists": "Profile with this name already exists.",
  "profile_deleted": "Profile deleted.",
  "profile_switched": "Switched to {0}.",
  "inis_backed_up": "INIs backed up to /Backups folder.",
  "mods_backed_up": "Mods backed up to /Backups folder.",
  "no_ini_found": "No INI files found to backup.",
  "no_mod_files_found": "No mod files found to backup.",
  "backup_failed": "Backup failed.",
  "mods_backup_failed": "Mods backup failed.",
  "config_reset": "Configuration reset to defaults.",
  "reset_failed": "Reset failed: {0}",
  "cache_cleared": "Application cache cleared.",
  "deploy_success": "Successfully deployed {0} archives!",
  "deploy_failed": "Deployment failed: {0}",
  "delete_default_profile_error": "Cannot delete Default Profile.",
  "import_no_valid_files": "Import failed: No valid mod files found (or all were duplicates).",
  "dll_conflicts_game_file": "'{0}' is already in your game folder and isn't managed by F76 Manager, so it was not replaced.",
  "config_health_header": "Configuration Health",
  "health_no_conflicts": "No conflicts detected in your current load order.",
  "health_status_ready": "Ready",
  "health_ini_verified": "INI integrity verified",
  "health_mod_files_present": "Mod files present",
  "health_profile_synced": "Profile synced",
  "health_status_needs_attention": "Needs attention",
  "health_missing_summary": "{0} mod file missing: {1}",
  "health_missing_summary_plural": "{0} mod files missing: {1}",
  "health_missing_summary_count": "{0} mod file(s) missing",
  "health_profile_out_of_sync": "Profile out of sync",
  "health_ini_issue": "INI check needs attention",
  "stat_mods_active": "Mods Active",
  "stat_active_mod_storage": "Active Mod Storage",
  "stat_conflicts": "Conflicts",
  "never": "Never",
  "widget_conflict_detected": "Conflict Detected",
  "widget_conflict_count": "{0} Conflicts",
  "mod_bundles": "Mod Bundles",
  "create_new_bundle": "Create New Mod",
  "no_bundles_found": "No Creations Found",
  "no_bundles_desc": "Combine multiple mods into a single optimized BA2 archive to improve game stability and bypass the mod limit.",
  "create_first_bundle": "Create Your First Mod",
  "in_mod_list": "In Mod List",
  "storage_only": "Storage Only",
  "bundling_workspace": "Bundling Workspace",
  "add_mod_from_list": "Add From Mod List",
  "add_external_ba2": "Add External BA2",
  "staged_items": "Staged Items ({0})",
  "workspace_empty": "Workspace is Empty",
  "workspace_empty_hint": "Workspace is empty.",
  "compression_default": "Standard",
  "create_bundle": "Create Ba2",
  "create_ba2_info_label": "About creating a Ba2",
  "create_ba2_info": "Combine loose mod files into one optimized BA2 archive (general and/or textures). Name the output, pick compression, then create it to stay under the mod limit and improve stability.",
  "select_internal_mods": "Select Internal Mods",
  "n_selected_badge": "{0} Selected",
  "no_ba2_mods_found": "No BA2 mods found",
  "rename_bundle_prompt": "Enter new name for this bundle:",
  "added_to_workspace_banner": "Added to bundle workspace.",
  "delete_bundle_confirm": "Permanently delete \"{0}\"? This cannot be undone.",
  "select_external_ba2_title": "Select External BA2 Mods",
  "starting_bundle_banner": "Starting bundle process for \"{0}\"...",
  "remove_from_list": "Remove from Mod List",
  "add_to_list": "Add to Mod List",
  "finalize_bundle": "Finalize Bundle",
  "output_name": "Output Name",
  "created_in_bundles_dir": "Saved to the game's Data folder. Find it on the Mod Bundles page.",
  "compression_level": "Compression Level",
  "total_items": "Total Items",
  "bundle_format": "Format",
  "bundle_format_general": "General (non-texture)",
  "bundle_format_dds": "DDS (texture only)",
  "bundle_format_auto": "Auto (general + textures)",
  "bundle_format_auto_dds": "Detected texture-only content — switched Format to DDS.",
  "bundle_format_auto_mixed": "Mixed content detected — Format set to Auto.",
  "loose_mod_expand": "Show files",
  "loose_mod_collapse": "Hide files",
  "loose_mod_file_count": "{0} files",
  "loose_mod_file_count_one": "1 file",
  "loose_mod_no_files": "No files listed",
  "compression_level_1": "1 (Fast decompression)",
  "compression_level_2": "2",
  "compression_level_3": "3",
  "compression_level_4": "4",
  "compression_level_5": "5",
  "compression_level_6": "6 (Default by Bethesda)",
  "compression_level_7": "7",
  "compression_level_8": "8",
  "compression_level_9": "9 (High compression)",
  "compression_level_0": "0 (No compression)",
  "conflict_title": "Mod Conflicts Detected",
  "maybe_later": "Maybe Later",
  "endorse_on_nexus": "Endorse on Nexus",
  "no_log_entries": "No log entries found for this category.",
  "status": "Status",
  "initiating_sync": "Initiating system synchronization...",
  "conflict_desc": "The following mods are attempting to overwrite the same game files.",
  "conflict_auto_override": "Auto Conflict Override",
  "conflict_auto_override_desc": "Skip this warning in the future and always force deploy.",
  "conflict_cancel": "Cancel & Review",
  "conflict_force": "Force Deploy Anyway",
  "tweak_preset_vanilla": "Vanilla+",
  "tweak_preset_performance": "Performance",
  "tweak_preset_ultra": "Ultra",
  "tweak_preset_potato": "Potato PC",
  "archive_key_label": "Archive INI Key",
  "archive_key_desc": "Controls which INI key the manager uses for the mod load list. Use sResourceIndexFileList if your game language requires it (e.g. Spanish voice-over in newer areas).",
  "archive_key_auto": "Auto-Detect",
  "tweak_fov1st": "First-Person FOV",
  "tweak_fov1st_desc": "Fallout76Custom.ini [Display] fDefault1stPersonFOV — first-person view (default in-game often 70).",
  "tweak_fov_pipboy": "Pip-Boy FOV",
  "tweak_fov_pipboy_desc": "Fallout76Custom.ini [Display] fPipboy1stFOV — Pip-Boy screen; Creation Engine setting (may be ignored in some builds).",
  "preview_audio_codec": "Codec",
  "preview_audio_sample_rate": "Sample rate",
  "preview_audio_channels_label": "Channels",
  "preview_audio_channels": "{0} channels",
  "preview_audio_mono": "Mono",
  "preview_audio_stereo": "Stereo",
  "preview_audio_duration": "Duration",
  "preview_audio_size": "Size",
  "preview_audio_lip": "Contains lip-sync data ({0})",
  "preview_audio_play": "Play",
  "preview_audio_pause": "Pause",
  "preview_audio_mute": "Mute",
  "preview_audio_unmute": "Unmute",
  "preview_audio_loop": "Loop",
  "preview_audio_volume": "Volume",
  "preview_audio_seek": "Seek",
  "preview_audio_space_hint": "Press Space to play or pause",
  "preview_audio_info": "File details",
  "preview_audio_silent_label": "Silent",
  "preview_extract_file": "Extract This File",
  "inspector_expand_all": "Expand all",
  "inspector_collapse_all": "Collapse all",
  "preview_audio_prev": "Previous sound",
  "preview_audio_next": "Next sound",
  "bundle_extract_success_to": "Extracted {0} to {1}",
  "bundle_extract_saved_to": "Saved {0} to {1}",
  "preview_audio_decode_failed": "This audio file couldn't be decoded. Showing a hex dump instead.",
  "preview_audio_codec_unsupported": "This audio codec can't be previewed yet. Showing a hex dump instead.",
  "preview_animation": "Animation · {0} bones · {1}",
  "preview_hkx_behavior": "Behavior graphs pick clips at runtime and can't be played as one animation.",
  "preview_hkx_character": "Character setup points at a behavior graph and a skeleton. It isn't a clip you can play.",
  "preview_hkx_project": "Project data points at a character setup. Open the behavior or an animation clip to preview motion.",
  "preview_hkx_not_clip": "This Havok file isn't a playable animation.",
  "preview_hkx_no_skeleton": "This clip decoded, but no skeleton was found in this archive or the game meshes.",
  "preview_hkx_unsupported": "This Havok version isn't supported for animation preview. Showing a hex dump instead.",
  "preview_hkx_trimmed": "Clip trimmed to the first 60 seconds."
}
""";

    private void HandleLoadLanguage(string lang)
    {
        try
        {
            if (TryReadEmbeddedLocaleJson(lang, out string embeddedJson, out string? resourceName))
            {
                string escapedLang = JsonSerializer.Serialize(lang);
                SendMessageToWeb($"{{\"type\":\"LANGUAGE_CONTENT\",\"lang\":{escapedLang},\"content\":{embeddedJson}}}");
                LogActivity($"[I18N] Served {lang} from Embedded: {resourceName}");
                return;
            }
            else 
            {
                if (lang.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                {
                     LogActivity($"[I18N] Resource not found for {lang}. Using HARDCODED FALLBACK.");
                     string escapedLang = JsonSerializer.Serialize(lang);
                     SendMessageToWeb($"{{\"type\":\"LANGUAGE_CONTENT\",\"lang\":{escapedLang},\"content\":{FallbackEnglish}}}");
                     return;
                }

                LogActivity($"[I18N] Resource not found for {lang}.");
            }

            string localesDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebSrc", "locales");
            
            if (!Directory.Exists(localesDir))
            {
                string candidate = AppDomain.CurrentDomain.BaseDirectory;
                for (int i = 0; i < 5; i++)
                {
                    candidate = Directory.GetParent(candidate)?.FullName;
                    if (candidate == null) break;
                    string check = Path.Combine(candidate, "WebSrc", "locales");
                    if (Directory.Exists(check))
                    {
                        localesDir = check;
                        break;
                    }
                }
            }

            string filePath = Path.Combine(localesDir, $"{lang}.json");
            
            if (File.Exists(filePath))
            {
                string json = File.ReadAllText(filePath, Encoding.UTF8);
                SendMessageToWeb(JsonSerializer.Serialize(new { 
                    type = "LANGUAGE_CONTENT", 
                    lang = lang, 
                    content = JsonDocument.Parse(json).RootElement 
                }));
                 LogActivity($"[I18N] Served {lang}.json");
            }
            else
            {
                LogActivity($"[I18N] Language file not found: {filePath}");
                SendMessageToWeb(JsonSerializer.Serialize(new { type = "LANGUAGE_CONTENT", lang = lang, error = "not_found" }));
            }
        }
        catch (Exception ex)
        {
            LogActivity($"[I18N] Error loading language {lang}: {ex.Message}");
             SendMessageToWeb(JsonSerializer.Serialize(new { type = "LANGUAGE_CONTENT", lang = lang, error = ex.Message }));
        }
    }
}
