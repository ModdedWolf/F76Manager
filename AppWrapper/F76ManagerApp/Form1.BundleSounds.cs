using System.Text.Json;
using F76ManagerApp.Managers;

namespace F76ManagerApp;

public partial class Form1
{
    private CancellationTokenSource? _soundReplaceCancel;

    private static int GetSoundRequestId(JsonElement root) =>
        root.TryGetProperty("requestId", out var id) && id.TryGetInt32(out int value) ? value : 0;

    private void HandleBundleSoundPickSource(JsonElement root)
    {
        int requestId = GetSoundRequestId(root);
        this.Invoke(() =>
        {
            string pattern = string.Join(";", SoundReplacer.SourceExtensions.Select(e => "*" + e));
            using var ofd = new OpenFileDialog
            {
                Title = "Choose a sound file",
                Filter = $"Sound files|{pattern}|All files (*.*)|*.*",
                InitialDirectory = GetBundleExtractStartDir(),
                CheckFileExists = true
            };
            if (ofd.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(ofd.FileName)) return;
            string path = ofd.FileName;
            _lastBundleExtractDir = Path.GetDirectoryName(path);

            SendMessageToWeb(JsonSerializer.Serialize(new { type = "BUNDLE_SOUND_READING", requestId }));
            Task.Run(() => SendSoundSource(requestId, path, Path.GetFileName(path), tryBrowser: true));
        });
    }

    private void SendSoundSource(int requestId, string path, string name, bool tryBrowser)
    {
        string? error = null;
        PcmSound? sound = null;
        try
        {
            sound = new SoundReplacer(LogActivity).DecodeSource(path, NewSoundStagingDir());
        }
        catch (Exception ex)
        {
            // Windows cannot read OGG, but the WebView can.
            if (tryBrowser && TryGetFileSize(path) is > 0 and <= BA2Utility.MaxPreviewBytes)
            {
                string audioUrl = _audioPreviewCache.Store(File.ReadAllBytes(path), "application/octet-stream");
                SendMessageToWeb(JsonSerializer.Serialize(new { type = "BUNDLE_SOUND_DECODE", requestId, name, audioUrl }));
                return;
            }
            error = ex.Message;
            LogError($"[SOUND] Could not read '{path}': {ex.Message}");
        }
        SendMessageToWeb(JsonSerializer.Serialize(new
        {
            type = "BUNDLE_SOUND_SOURCE",
            requestId,
            path,
            name,
            duration = sound?.Duration ?? 0,
            sampleRate = sound?.SampleRate ?? 0,
            channels = sound?.Channels ?? 0,
            error
        }));
    }

    private void HandleBundleSoundDecoded(JsonElement root)
    {
        int requestId = GetSoundRequestId(root);
        TryGetString(root, "name", out var name);
        TryGetString(root, "wav", out var wav);
        Task.Run(() =>
        {
            string dir = NewSoundStagingDir(), path = Path.Combine(dir, "source.wav");
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(path, Convert.FromBase64String(wav ?? ""));
            }
            catch (Exception ex)
            {
                LogError($"[SOUND] Could not store decoded sound: {ex.Message}");
            }
            SendSoundSource(requestId, path, name ?? "", tryBrowser: false);
        });
    }

    private void HandleBundleSoundReplace(JsonElement root)
    {
        int requestId = GetSoundRequestId(root);
        TryGetString(root, "archive", out var archive);
        TryGetString(root, "sourcePath", out var sourcePath);
        int sampleRate = root.TryGetProperty("sampleRate", out var rateProp) && rateProp.TryGetInt32(out int rate)
            && rate is 22050 or 44100 or 48000 ? rate : 44100;
        int channels = root.TryGetProperty("channels", out var chProp) && chProp.TryGetInt32(out int ch) && ch == 2 ? 2 : 1;
        bool matchLength = root.TryGetProperty("matchLength", out var matchProp) && matchProp.ValueKind == JsonValueKind.True;
        double volume = root.TryGetProperty("volume", out var volumeProp) && volumeProp.ValueKind == JsonValueKind.Number ? volumeProp.GetDouble() : 1;

        // After "Add to bundle" the sounds are in a workspace folder instead of a BA2.
        bool isFolder = root.TryGetProperty("isFolder", out var folderProp) && folderProp.ValueKind == JsonValueKind.True;
        bool volumeOnly = root.TryGetProperty("volumeOnly", out var onlyProp) && onlyProp.ValueKind == JsonValueKind.True;

        // Sounds that were added or already replaced are not inside the BA2 or folder yet, so they are read from disk.
        var readFrom = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        if (TryGetArray(root, "files", out var filesArr, required: false))
        {
            foreach (var item in filesArr.EnumerateArray())
            {
                if (!TryGetString(item, "path", out var path) || string.IsNullOrWhiteSpace(path)) continue;
                paths.Add(path);
                if (TryGetString(item, "source", out var source) && !string.IsNullOrWhiteSpace(source)) readFrom[path] = source;
            }
        }

        _soundReplaceCancel?.Cancel();
        var cancel = _soundReplaceCancel = new CancellationTokenSource();
        CancellationToken token = cancel.Token;

        Task.Run(() =>
        {
            SoundReplacer.Result? result = null;
            string? error = null;
            string stagingDir = NewSoundStagingDir();
            try
            {
                string sourceRoot = isFolder ? archive ?? "" : ResolveBundleBa2Path(archive);
                var options = new SoundReplacer.Options(
                    string.IsNullOrWhiteSpace(sourcePath) ? null : sourcePath, sampleRate, channels, matchLength, volume, volumeOnly);
                LogActivity(volumeOnly
                    ? $"[SOUND] Setting {paths.Count} sound(s) in '{archive}' to {volume:P0} volume."
                    : $"[SOUND] Replacing {paths.Count} sound(s) in '{archive}' with {options.SourcePath ?? "silence"} ({sampleRate} Hz, {channels} ch, {(options.Silent ? 0 : volume):P0} volume).");

                long lastSent = 0;
                result = new SoundReplacer(LogActivity).Run(paths, options, stagingDir,
                    path => readFrom.TryGetValue(path, out var file) ? File.ReadAllBytes(file)
                        : isFolder ? ReadPreviewFolderFile(sourceRoot, path)
                        : BA2Utility.ReadEntryBytes(sourceRoot, path, LogActivity),
                    done =>
                    {
                        long now = Environment.TickCount64, last = Interlocked.Read(ref lastSent);
                        if (now - last < 100 || Interlocked.CompareExchange(ref lastSent, now, last) != last) return;
                        SendMessageToWeb(JsonSerializer.Serialize(new { type = "BUNDLE_SOUND_PROGRESS", requestId, done, total = paths.Count }));
                    }, token);
                LogActivity($"[SOUND] Converted {result.Files.Count} sound(s), {result.Failures.Count} failed.");
            }
            catch (OperationCanceledException)
            {
                LogActivity("[SOUND] Sound replacement cancelled.");
                try { Directory.Delete(stagingDir, recursive: true); } catch { }
                return;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                LogError($"[SOUND] Sound replacement failed: {ex.Message}");
            }

            SendMessageToWeb(JsonSerializer.Serialize(new
            {
                type = "BUNDLE_SOUND_RESULT",
                requestId,
                archive,
                files = (result?.Files ?? Array.Empty<SoundReplacer.Output>())
                    .Select(f => new { path = f.Path, source = f.Source, size = TryGetFileSize(f.Source) }),
                failed = result?.Failures.Count ?? 0,
                error = error ?? result?.Failures.FirstOrDefault()?.Error
            }));
        });
    }

    // Emptied with the rest of the Bundle Workspace when the app starts.
    private static string NewSoundStagingDir() =>
        Path.Combine(AppPaths.BundleIsolatePath, "_sounds", Guid.NewGuid().ToString("N")[..12]);
}
