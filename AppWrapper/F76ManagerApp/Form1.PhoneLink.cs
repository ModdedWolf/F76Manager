using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using F76ManagerApp.Managers;

namespace F76ManagerApp;

public partial class Form1
{
    internal const string PhonePipeName = "F76ManagerPhone";
    internal const int PhoneExitOtherInstance = 3;

    private enum PageOrigin { None, Window, Phone }

    private readonly AsyncLocal<PageOrigin> _pageOrigin = new();

    private sealed class PhoneSession
    {
        public required string Id;
        public readonly Channel<(byte[] Header, byte[] Body)> Outgoing =
            Channel.CreateUnbounded<(byte[], byte[])>(new UnboundedChannelOptions { SingleReader = true });
    }

    private volatile PhoneSession? _phoneSession;
    private long _lastPageMessageTicks = Environment.TickCount64;
    private long _phoneGoneTicks = Environment.TickCount64;
    private bool _startedForPhone;

    internal static void RememberExeForPhone()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return;
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "F76Manager");
            string file = Path.Combine(folder, "phone-link.txt");
            if (File.Exists(file) && string.Equals(File.ReadAllText(file).Trim(), exe, StringComparison.OrdinalIgnoreCase)) return;
            Directory.CreateDirectory(folder);
            File.WriteAllText(file, exe);
        }
        catch { }
    }

    internal void StartForPhone()
    {
        _startedForPhone = true;
        _ = Handle;
        StartupTrace.Mark("Started for the phone, no window");
        KickoffPostShellStartup();

        var timer = new System.Windows.Forms.Timer { Interval = 5000 };
        timer.Tick += (_, _) =>
        {
            if (isShuttingDown || _startupLoadHooked) { timer.Stop(); return; }
            long now = Environment.TickCount64;
            if (_phoneSession != null || !_applicationReady) return;
            if (now - Interlocked.Read(ref _phoneGoneTicks) < 60_000 || now - Interlocked.Read(ref _lastPageMessageTicks) < 60_000) return;
            timer.Stop();
            LogActivity("[PHONE] No phone and no window for a minute. Closing.");
            RunGracefulExit(0);
        };
        timer.Start();
    }

    private void StartPhoneServer()
    {
        _ = Task.Run(async () =>
        {
            int failures = 0;
            while (!isShuttingDown)
            {
                NamedPipeServerStream? pipe = null;
                try
                {
                    pipe = new NamedPipeServerStream(PhonePipeName, PipeDirection.InOut, 6, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 1 << 16, 1 << 16);
                    await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                    failures = 0;
                    var connected = pipe;
                    pipe = null;
                    _ = Task.Run(() => ServePhoneConnectionAsync(connected));
                }
                catch (Exception ex)
                {
                    pipe?.Dispose();
                    if (failures++ == 0) LogError($"[PHONE] Waiting for the phone failed: {ex.Message}");
                    await Task.Delay(Math.Min(1000 * failures, 30_000)).ConfigureAwait(false);
                }
            }
        });
    }

    private async Task ServePhoneConnectionAsync(NamedPipeServerStream pipe)
    {
        await using var owned = pipe;
        PhoneSession? session = null;
        bool listening = false;
        try
        {
            using var patience = new CancellationTokenSource(5000);
            var hello = await ReadPhoneFrameAsync(pipe, patience.Token).ConfigureAwait(false);
            if (hello == null) return;
            string role, id;
            using (var doc = JsonDocument.Parse(hello.Value.Header))
            {
                if (!TryGetString(doc.RootElement, "t", out var kind) || kind != "hello") return;
                if (!TryGetString(doc.RootElement, "role", out role) || !TryGetString(doc.RootElement, "session", out id)) return;
            }

            if (role == "listen")
            {
                listening = true;
                session = new PhoneSession { Id = id };
                var old = Interlocked.Exchange(ref _phoneSession, session);
                old?.Outgoing.Writer.TryComplete();
                LogActivity("[PHONE] Connected.");
                await WritePhoneFrameAsync(pipe, PhoneHeader(new { t = "hello", version = CurrentVersion }), Array.Empty<byte>()).ConfigureAwait(false);
                await foreach (var (header, body) in session.Outgoing.Reader.ReadAllAsync().ConfigureAwait(false))
                    await WritePhoneFrameAsync(pipe, header, body).ConfigureAwait(false);
                return;
            }

            if (role != "talk") return;
            while (true)
            {
                var frame = await ReadPhoneFrameAsync(pipe, CancellationToken.None).ConfigureAwait(false);
                if (frame == null) return;
                session = _phoneSession;
                if (session == null || session.Id != id) return;
                using var doc = JsonDocument.Parse(frame.Value.Header);
                if (!TryGetString(doc.RootElement, "t", out var kind)) continue;
                if (kind == "msg")
                {
                    string json = Encoding.UTF8.GetString(frame.Value.Body);
                    RunOnUiThreadSafe(() => _ = HandlePhoneMessageAsync(json));
                }
                else if (kind == "get" && doc.RootElement.TryGetProperty("id", out var number) && number.TryGetInt64(out long request)
                    && TryGetString(doc.RootElement, "path", out var path))
                {
                    var target = session;
                    _ = Task.Run(async () =>
                    {
                        var (status, type, bytes) = await ReadAppFileForPhoneAsync(path).ConfigureAwait(false);
                        target.Outgoing.Writer.TryWrite((PhoneHeader(new { t = "file", id = request, status, type }), bytes));
                    });
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception ex) { LogError($"[PHONE] {ex.Message}"); }
        finally
        {
            if (session != null && Interlocked.CompareExchange(ref _phoneSession, null, session) == session)
            {
                session.Outgoing.Writer.TryComplete();
                Interlocked.Exchange(ref _phoneGoneTicks, Environment.TickCount64);
                LogActivity("[PHONE] Disconnected.");
            }
            else if (listening) session?.Outgoing.Writer.TryComplete();
        }
    }

    private static byte[] PhoneHeader(object header) => JsonSerializer.SerializeToUtf8Bytes(header);

    private static async Task WritePhoneFrameAsync(Stream pipe, byte[] header, byte[] body)
    {
        var lengths = new byte[8];
        BitConverter.TryWriteBytes(lengths.AsSpan(0, 4), header.Length);
        BitConverter.TryWriteBytes(lengths.AsSpan(4, 4), body.Length);
        await pipe.WriteAsync(lengths).ConfigureAwait(false);
        await pipe.WriteAsync(header).ConfigureAwait(false);
        if (body.Length > 0) await pipe.WriteAsync(body).ConfigureAwait(false);
        await pipe.FlushAsync().ConfigureAwait(false);
    }

    private static async Task<(byte[] Header, byte[] Body)?> ReadPhoneFrameAsync(Stream pipe, CancellationToken stop)
    {
        var lengths = new byte[8];
        if (await pipe.ReadAtLeastAsync(lengths, 8, false, stop).ConfigureAwait(false) < 8) return null;
        int headerLength = BitConverter.ToInt32(lengths, 0), bodyLength = BitConverter.ToInt32(lengths, 4);
        if (headerLength is < 2 or > 65536 || bodyLength is < 0 or > 32 * 1024 * 1024) return null;
        var header = new byte[headerLength];
        var body = new byte[bodyLength];
        await pipe.ReadExactlyAsync(header, stop).ConfigureAwait(false);
        await pipe.ReadExactlyAsync(body, stop).ConfigureAwait(false);
        return (header, body);
    }

    private void PostToPages(string json, bool everyone = false)
    {
        Interlocked.Exchange(ref _lastPageMessageTicks, Environment.TickCount64);
        var origin = everyone ? PageOrigin.None : _pageOrigin.Value;
        var phone = _phoneSession;
        if (origin == PageOrigin.Phone && phone == null) origin = PageOrigin.None;
        if (origin != PageOrigin.Phone) webView?.CoreWebView2?.PostWebMessageAsJson(json);
        if (origin != PageOrigin.Window && phone != null)
            phone.Outgoing.Writer.TryWrite((PhoneHeader(new { t = "msg" }), Encoding.UTF8.GetBytes(json)));
    }

    private static readonly HashSet<string> NotForPhone = new(StringComparer.Ordinal)
    {
        "HERO_BANNER_SIZE", "SET_WINDOW_CHROME", "SET_MOD_FILE_DROP_TARGET", "CONFIG_EDITOR_FIND_ACTIVE",
    };

    private static readonly HashSet<string> OnlyOnPc = new(StringComparer.Ordinal)
    {
        "SHARE_LOGS", "OPEN_LOGS_FOLDER", "OPEN_LOGS_POPOUT", "ADD_MOD", "EXPORT_MOD_PRESET", "IMPORT_MOD_PRESET",
        "BROWSE_FOLDER", "BROWSE_EXECUTABLE", "BROWSE_FILE", "IMPORT_USER_THEME", "OPEN_THEME_CREATOR", "SAVE_THEME_PACKAGE",
        "OPEN_THEMES_FOLDER", "OPEN_IN_BROWSER", "BUNDLE_BROWSE_FOLDER", "BUNDLE_PICK_OVERLAY", "BUNDLE_OVERLAY_FROM_FOLDERS",
        "BUNDLE_EXTRACT", "BUNDLE_ADD_DROPPED_FILES", "BUNDLE_SOUND_PICK_SOURCE", "BUNDLE_PICK_REPLACEMENT",
        "ANIM_STUDIO_PICK_TARGET_FILE", "ANIM_STUDIO_PICK_SOURCE", "ANIM_STUDIO_APPLY", "ANIM_STUDIO_SAVE_PROJECT",
        "ANIM_STUDIO_LOAD_PROJECT", "OPEN_BUNDLE_PREVIEW_POPOUT", "ESP_PICK_IMPORT_BA2", "ADD_FILES_TO_MOD",
        "OPEN_BUNDLE_FOLDER", "OPEN_MOD_FOLDER", "SHARE_BUNDLE", "NEXUS_LOGIN", "INSTALL_APP_UPDATE", "OPEN_APP_UPDATE_PAGE",
    };

    private static readonly HashSet<string> NeedsPremiumOnPhone = new(StringComparer.Ordinal)
    {
        "NEXUS_DOWNLOAD", "UPDATE_MOD_FROM_NEXUS", "BULK_UPDATE_MODS", "NEXUS_IMPORT_COLLECTION", "APPLY_COLLECTION_REVISION",
    };

    private async Task HandlePhoneMessageAsync(string json)
    {
        _pageOrigin.Value = PageOrigin.Phone;
        try
        {
            string type;
            string section = "";
            using (var doc = JsonDocument.Parse(json))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !TryGetString(doc.RootElement, "type", out type)) return;
                if (type == "NAVIGATE_TO") TryGetString(doc.RootElement, "section", out section);
            }

            if (NotForPhone.Contains(type)) return;
            if (OnlyOnPc.Contains(type))
            {
                LogActivity($"[PHONE] {type} is only done on the PC.");
                SendStatusMessage("warning", "This opens a window on the PC. Do it in F76 Manager there.");
                return;
            }
            if (NeedsPremiumOnPhone.Contains(type) && _applicationReady && !await _nexusManager.IsPremiumUserAsync())
            {
                SendStatusMessage("warning", "With a free Nexus account downloads go through the web browser. Do it in F76 Manager on the PC.");
                return;
            }
            if (type == "NAVIGATE_TO")
            {
                string own = lastSection;
                if (_applicationReady && !string.IsNullOrEmpty(section)) HandleNavigation(section);
                lastSection = own;
                return;
            }
            await HandlePageMessageAsync(json, null);
        }
        catch (Exception ex) { LogError($"[PHONE] Message failed: {ex.Message}"); }
    }

    private async Task<(int Status, string Type, byte[] Bytes)> ReadAppFileForPhoneAsync(string path)
    {
        var missing = (404, "text/plain", Array.Empty<byte>());
        try
        {
            int cut = path.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0) path = path[..cut];
            path = Uri.UnescapeDataString(path).TrimStart('/');
            if (path.Length == 0) path = "index.html";
            if (path.Contains("..") || path.Contains('\\') || path.Contains(':')) return missing;

            if (path.Equals("js/user-themes-boot.js", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            {
                try { await _themesLoadTask.ConfigureAwait(false); } catch { }
                _themesReady = true;
                if (!_settingsApplied) TryPeekUiThemeFromSettings();
            }
            if (path.Equals("js/user-themes-boot.js", StringComparison.OrdinalIgnoreCase))
                return (200, "application/javascript", Encoding.UTF8.GetBytes(BuildUserThemesBootScript()));

            if (path.StartsWith("preview-audio/", StringComparison.OrdinalIgnoreCase))
                return _audioPreviewCache.TryGet(path["preview-audio/".Length..], out var audio, out var mime) ? (200, mime, audio) : missing;

            string? file = path.StartsWith("user-theme-logo/", StringComparison.OrdinalIgnoreCase) ? _themePackageLoader.ResolveLogoPhysicalPath(path)
                : path.StartsWith("user-theme-banner/", StringComparison.OrdinalIgnoreCase) ? _themePackageLoader.ResolveBannerPhysicalPath(path)
                : null;
            if (file != null)
                return File.Exists(file) && TryOpenFileAsMemoryStream(file, out var picture) && picture != null
                    ? (200, GetContentType(file), picture.ToArray()) : missing;

            string name = path.Equals("favicon.ico", StringComparison.OrdinalIgnoreCase)
                ? "F76ManagerApp.www.assets.Icon.png"
                : "F76ManagerApp.www." + path.Replace('/', '.');
            if (!EmbeddedResourceMap.TryGetValue(name, out var match)) return missing;
            await using var stream = typeof(Form1).Assembly.GetManifestResourceStream(match);
            if (stream == null) return missing;
            var bytes = new byte[stream.Length];
            await stream.ReadExactlyAsync(bytes).ConfigureAwait(false);
            if (path.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8);
                string html = ProcessHtmlForWebView(await reader.ReadToEndAsync().ConfigureAwait(false));
                html = html.Replace("<html lang=\"en\" class=\"", "<html lang=\"en\" class=\"on-phone ").Replace("</head>", "<link rel=\"stylesheet\" href=\"css/phone.css\"></head>");
                return (200, "text/html", Encoding.UTF8.GetBytes(html));
            }
            string type = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : GetContentType(path);
            return (200, type, bytes);
        }
        catch (Exception ex)
        {
            LogError($"[PHONE] Could not read a page file: {ex.Message}");
            return (500, "text/plain", Array.Empty<byte>());
        }
    }
}
