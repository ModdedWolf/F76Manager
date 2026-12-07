using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using F76ManagerApp.Managers;
using System.Diagnostics;

namespace F76ManagerApp;

public partial class Form1
{
    // Playable audio built for the bundle preview pane (decoded WAVs and
    // pass-through files), served at preview-audio/<token> instead of being
    // pushed through the message bridge as base64. Keeps the newest few so
    // switching back and forth between files still works.
    private sealed class AudioPreviewCache
    {
        private sealed class Entry
        {
            public required byte[] Bytes;
            public required string Mime;
        }

        private const int MaxEntries = 4;
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
        private readonly Queue<string> _order = new();
        private readonly object _gate = new();

        public string Store(byte[] bytes, string mime)
        {
            string token = Guid.NewGuid().ToString("N");
            lock (_gate)
            {
                _entries[token] = new Entry { Bytes = bytes, Mime = mime };
                _order.Enqueue(token);
                while (_entries.Count > MaxEntries && _order.Count > 0)
                    _entries.Remove(_order.Dequeue());
            }
            return "preview-audio/" + token;
        }

        public bool TryGet(string token, out byte[] bytes, out string mime)
        {
            lock (_gate)
            {
                if (_entries.TryGetValue(token, out var entry) && entry != null)
                {
                    bytes = entry.Bytes;
                    mime = entry.Mime;
                    return true;
                }
            }
            bytes = Array.Empty<byte>();
            mime = "application/octet-stream";
            return false;
        }
    }

    private readonly AudioPreviewCache _audioPreviewCache = new();

    private sealed class WebViewAttempt
    {
        public string Name { get; }
        public string UserDataFolder { get; }
        public string? BrowserArgs { get; }

        public WebViewAttempt(string name, string userDataFolder, string? browserArgs)
        {
            Name = name;
            UserDataFolder = userDataFolder;
            BrowserArgs = browserArgs;
        }
    }

    private int _webViewAttemptIndex;
    private int _webViewHandlerGeneration;
    private bool _webViewRestartQueued;
    private bool _webViewFailureShown;
    private bool _webViewPageLoaded;
    private int _lastWebViewExitCode;
    private string _lastWebViewFailReason = "";

    private List<WebViewAttempt> BuildWebViewAttempts()
    {
        try { Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebView2_Cache_v2")); } catch { }

        // --no-sandbox only sticks when it is on the first CreateAsync in the
        // process. A failed sandboxed browser cannot adopt it later.
        if (Program.WebViewNoSandbox)
        {
            return new List<WebViewAttempt>
            {
                new WebViewAttempt(
                    "no_sandbox",
                    GetNoSandboxWebViewUserDataFolder(),
                    Program.WebViewNoSandboxBrowserArgs)
            };
        }

        return new List<WebViewAttempt>
        {
            new WebViewAttempt("default", GetDefaultWebViewUserDataFolder(), null),
        };
    }

    private async Task<CoreWebView2Environment> CreateWebViewEnvironmentAsync(WebViewAttempt attempt)
    {
        CoreWebView2EnvironmentOptions? options = null;
        if (!string.IsNullOrWhiteSpace(attempt.BrowserArgs))
            options = new CoreWebView2EnvironmentOptions(attempt.BrowserArgs);

        bool canUsePrewarm =
            _prewarmedWebViewEnvironment != null &&
            ((attempt.Name == "default" && options == null && !Program.WebViewNoSandbox) ||
             (attempt.Name == "no_sandbox" && Program.WebViewNoSandbox));

        if (canUsePrewarm)
        {
            var prewarm = _prewarmedWebViewEnvironment;
            _prewarmedWebViewEnvironment = null;
            try
            {
                return await prewarm!.ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                try { LogActivity($"[WEBVIEW] Prewarmed environment failed, creating fresh: {ex.Message}"); } catch { }
            }
        }

        return await CoreWebView2Environment.CreateAsync(null, attempt.UserDataFolder, options);
    }

    private void TearDownWebView()
    {
        try
        {
            if (webView != null)
            {
                try { this.Controls.Remove(webView); } catch { }
                try { webView.Dispose(); } catch { }
            }
        }
        catch { }
        finally
        {
            webView = null;
            _webViewHandlersAttached = false;
            _findAcceleratorHooked = false;
        }
    }

    private void ShowStartupError(string text, string caption)
    {
        void ShowDialog()
        {
            try
            {
                if (!Visible) base.Show();
                if (WindowState == FormWindowState.Minimized)
                    WindowState = FormWindowState.Normal;
                Activate();
                MessageBox.Show(this, text, caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch
            {
                try { MessageBox.Show(text, caption, MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
            }
        }

        try
        {
            if (InvokeRequired)
                Invoke(ShowDialog);
            else
                ShowDialog();
        }
        catch { }
    }

    private static string FormatWebViewInitFailure(Exception ex) =>
        $"{ex.GetType().Name} HResult=0x{ex.HResult:X8} {ex.Message}";

    private async Task InitializeWebViewWithAttempt(WebViewAttempt attempt)
    {
        PrepareWebViewShell();
        this.Text = "F76 Manager";

        var env = await CreateWebViewEnvironmentAsync(attempt);
        StartupTrace.Mark($"WebView2: environment ready ({attempt.Name})");
        await webView!.EnsureCoreWebView2Async(env);
        StartupTrace.Mark("WebView2: CoreWebView2 ready");
        try { LogActivity("[WEBVIEW] CoreWebView2 initialized."); } catch { }
        try { LogActivity($"[WEBVIEW] Attempt={attempt.Name} UserDataFolder={attempt.UserDataFolder} Args={attempt.BrowserArgs}"); } catch { }

        if (!_webViewHandlersAttached)
        {
            AttachWebViewCoreHandlersAndNavigate();
            _webViewHandlersAttached = true;
        }
    }

    private bool _findAcceleratorHooked;

    internal void SetConfigEditorFindActive(bool active)
    {
        if (_findAcceleratorHooked || webView?.CoreWebView2 == null) return;
        webView.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = !active;
    }

    private void TryHookFindKeys()
    {
        if (webView == null || _findAcceleratorHooked) return;
        try
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            object? controllerObj = null;
            foreach (var prop in webView.GetType().GetProperties(flags))
            {
                if (prop.PropertyType.Name != "CoreWebView2Controller") continue;
                controllerObj = prop.GetValue(webView);
                break;
            }
            if (controllerObj == null)
            {
                foreach (var field in webView.GetType().GetFields(flags))
                {
                    if (field.FieldType.Name != "CoreWebView2Controller") continue;
                    controllerObj = field.GetValue(webView);
                    break;
                }
            }
            if (controllerObj is not CoreWebView2Controller controller) return;
            controller.AcceleratorKeyPressed += OnFindAccelerator;
            _findAcceleratorHooked = true;
        }
        catch (Exception ex)
        {
            try { LogActivity($"[WEBVIEW] Find key hook failed: {ex.Message}"); } catch { }
        }
    }

    private void OnFindAccelerator(object? sender, CoreWebView2AcceleratorKeyPressedEventArgs e)
    {
        if (e.KeyEventKind != CoreWebView2KeyEventKind.KeyDown &&
            e.KeyEventKind != CoreWebView2KeyEventKind.SystemKeyDown) return;

        bool ctrl = (ModifierKeys & Keys.Control) == Keys.Control;
        bool alt = (ModifierKeys & Keys.Alt) == Keys.Alt;
        bool shift = (ModifierKeys & Keys.Shift) == Keys.Shift;
        string? action = null;
        if (!alt && ctrl && !shift && e.VirtualKey == 0x46) action = "open";
        else if (!alt && !ctrl && e.VirtualKey == 0x72) action = shift ? "prev" : "next";
        else if (!alt && ctrl && e.VirtualKey == 0x47) action = shift ? "prev" : "next";
        if (action == null) return;

        e.Handled = true;
        if (action == "open" && e.PhysicalKeyStatus.WasKeyDown != 0) return;
        string payload = action;
        try
        {
            BeginInvoke(new Action(() =>
            {
                try
                {
                    webView?.CoreWebView2?.PostWebMessageAsJson($"{{\"type\":\"FIND_SHORTCUT\",\"action\":\"{payload}\"}}");
                }
                catch { }
            }));
        }
        catch { }
    }

    private void AttachWebViewCoreHandlersAndNavigate()
    {
        if (webView?.CoreWebView2 == null) return;
        int generation = _webViewHandlerGeneration;

        webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
        webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        TryHookFindKeys();

        webView.CoreWebView2.SourceChanged += (s, e) =>
        {
            try { LogActivity($"[WEBVIEW] SourceChanged: {webView?.Source}"); } catch { }
        };
        webView.CoreWebView2.DOMContentLoaded += (s, e) =>
        {
            StartupTrace.Mark("WebView2: DOMContentLoaded");
            try { LogActivity("[WEBVIEW] DOMContentLoaded."); } catch { }
        };

        webView.CoreWebView2.NavigationStarting += CoreWebView2_NavigationStarting;
        webView.CoreWebView2.DownloadStarting += CoreWebView2_DownloadStarting;
        webView.CoreWebView2.NewWindowRequested += CoreWebView2_NewWindowRequested;
        webView.CoreWebView2.FrameNavigationStarting += CoreWebView2_FrameNavigationStarting;
        webView.CoreWebView2.ProcessFailed += (s, e) =>
        {
            if (generation != _webViewHandlerGeneration) return;
            try
            {
                LogActivity($"[WEBVIEW] ProcessFailed: Kind={e.ProcessFailedKind}");
                try
                {
                    var props = e.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    foreach (var p in props)
                    {
                        if (p == null) continue;
                        var n = p.Name ?? "";
                        if (n == nameof(e.ProcessFailedKind)) continue;
                        object? v = null;
                        try { v = p.GetValue(e); } catch { }
                        LogActivity($"[WEBVIEW] ProcessFailed.{n}={v}");
                    }
                }
                catch { }
            }
            catch
            {
                LogActivity("[WEBVIEW] ProcessFailed (exception while logging).");
            }

            try { _lastWebViewExitCode = e.ExitCode; } catch { }
            try { _lastWebViewFailReason = e.Reason.ToString(); } catch { }

            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.GpuProcessExited)
            {
                try { LogActivity("[WEBVIEW] GPU process exited (WebView2 will restart it)."); } catch { }
                return;
            }

            bool launchFailed = IsWebViewLaunchFailed(e) || _lastWebViewExitCode == 18;
            bool renderer = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited
                || (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.FrameRenderProcessExited
                    && IsMainFrameAffectedByProcessFailure(e));
            bool browserGone = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;

            // Sandbox could not create the renderer. GPU profile switches in
            // this process cannot fix that — relaunch with --no-sandbox.
            if (!_webViewPageLoaded && (launchFailed || browserGone || renderer))
            {
                HandleWebViewStartupFailure($"{e.ProcessFailedKind} {_lastWebViewFailReason} exit={_lastWebViewExitCode}");
                return;
            }

            if (renderer)
            {
                TryReloadAfterRendererCrash();
                return;
            }

            if (browserGone)
                HandleWebViewStartupFailure($"BrowserProcessExited exit={_lastWebViewExitCode}");
        };

        webView.CoreWebView2.AddWebResourceRequestedFilter("https://f76manager.app/*", CoreWebView2WebResourceContext.All);
        webView.CoreWebView2.AddWebResourceRequestedFilter("file://*", CoreWebView2WebResourceContext.All);
        webView.CoreWebView2.WebResourceRequested += CoreWebView2_WebResourceRequested;

        webView.CoreWebView2.NavigationCompleted += CoreWebView2_NavigationCompleted;
        webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;

        // This profile is live. A failure while navigating may start the next one.
        _webViewRestartQueued = false;
        webView.Source = new Uri("https://f76manager.app/index.html");
        LogActivity("[WEBVIEW] Navigating to https://f76manager.app/index.html");

        webView.AllowExternalDrop = true;
        ((Control)webView).AllowDrop = true;

        webView.DragEnter += WebView_DragEnter;
        webView.DragDrop += WebView_DragDrop;

        if (IsRunningAsAdmin()) ApplyDeepUIPI();
    }

    private static bool IsMainFrameAffectedByProcessFailure(CoreWebView2ProcessFailedEventArgs e)
    {
        try
        {
            var frames = e.FrameInfosForFailedProcess;
            if (frames == null || frames.Count == 0) return true;
            foreach (var frame in frames)
            {
                if (frame == null) continue;
                if (string.IsNullOrEmpty(frame.Name)) return true;
            }
        }
        catch { }
        return false;
    }

    private void TryReloadAfterRendererCrash()
    {
        const int maxReloads = 3;
        if (_webViewRendererReloadCount >= maxReloads)
        {
            try { LogActivity($"[WEBVIEW] Renderer crash recovery exhausted ({maxReloads} reloads)."); } catch { }
            HandleWebViewStartupFailure("renderer reloads exhausted");
            return;
        }

        _webViewRendererReloadCount++;
        int attempt = _webViewRendererReloadCount;
        try { LogActivity($"[WEBVIEW] Renderer process exited; reloading ({attempt}/{maxReloads})."); } catch { }

        void Reload()
        {
            try { webView?.CoreWebView2?.Reload(); }
            catch (Exception ex)
            {
                try { LogActivity($"[WEBVIEW] Renderer reload failed: {ex.Message}"); } catch { }
                HandleWebViewStartupFailure("renderer reload failed");
            }
        }

        try
        {
            if (InvokeRequired)
                BeginInvoke(Reload);
            else
                Reload();
        }
        catch { }
    }

    private async Task InitializeWebViewFromAttemptList(int startIndex = 0)
    {
        var attempts = BuildWebViewAttempts();
        bool defaultRetried = false;
        for (int i = startIndex; i < attempts.Count; i++)
        {
            var attempt = attempts[i];
            try
            {
                try { Directory.CreateDirectory(attempt.UserDataFolder); } catch { }
                await InitializeWebViewWithAttempt(attempt);
                _webViewAttemptIndex = i;
                return;
            }
            catch (Exception ex)
            {
                try { LogActivity($"[WEBVIEW] Attempt {attempt.Name} failed to initialize: {FormatWebViewInitFailure(ex)}"); } catch { }
                try
                {
                    if (InvokeRequired)
                        Invoke(TearDownWebView);
                    else
                        TearDownWebView();
                }
                catch { }

                if (attempt.Name == "default" && !defaultRetried && !Program.WebViewNoSandbox)
                {
                    defaultRetried = true;
                    try { LogActivity("[WEBVIEW] Retrying default profile after short delay."); } catch { }
                    await Task.Delay(750).ConfigureAwait(true);
                    i--;
                    continue;
                }
            }
        }

        HandleWebViewStartupFailure("all init attempts failed");
    }

    private static bool IsWebViewLaunchFailed(CoreWebView2ProcessFailedEventArgs e)
    {
        try { return e.Reason == CoreWebView2ProcessFailedReason.LaunchFailed; }
        catch { return false; }
    }

    /// <summary>
    /// Sandbox launch failure (exit 18) cannot be fixed inside this process.
    /// Relaunch once with --webview-no-sandbox so the first CreateAsync has the flag.
    /// </summary>
    private void HandleWebViewStartupFailure(string why)
    {
        if (_webViewFailureShown || _webViewRestartQueued) return;

        if (Program.WebViewNoSandbox)
        {
            ShowWebViewGiveUp();
            return;
        }

        _webViewRestartQueued = true;
        _webViewHandlerGeneration++;
        try { LogActivity($"[WEBVIEW] {why}; relaunching with {Program.WebViewNoSandboxArg}."); } catch { }

        try
        {
            string exe = Environment.ProcessPath
                ?? Process.GetCurrentProcess().MainModule?.FileName
                ?? Application.ExecutablePath;
            var args = new List<string> { Program.WebViewNoSandboxArg };
            if (!string.IsNullOrWhiteSpace(InitialNxmLink))
                args.Add(InitialNxmLink);

            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
            };
            foreach (var a in args)
                psi.ArgumentList.Add(a);

            Program.ReleaseSingleInstanceMutex();
            Process.Start(psi);
            RequestGracefulExit(0);
        }
        catch (Exception ex)
        {
            _webViewRestartQueued = false;
            try { LogActivity($"[WEBVIEW] Relaunch failed: {ex.Message}"); } catch { }
            ShowWebViewGiveUp();
        }
    }

    private void ShowWebViewGiveUp()
    {
        if (_webViewFailureShown) return;
        _webViewFailureShown = true;
        string detail = string.IsNullOrWhiteSpace(_lastWebViewFailReason)
            ? ""
            : $"Last failure: {_lastWebViewFailReason}, exit {_lastWebViewExitCode}.\r\n\r\n";
        string modeNote = Program.WebViewNoSandbox
            ? "Already relaunched without the WebView2 sandbox.\r\n\r\n"
            : "Tried the normal profile, then a no-sandbox relaunch.\r\n\r\n";
        ShowStartupError(
            "WebView2 failed to start (browser process exited).\r\n\r\n" +
            detail +
            modeNote +
            "Fixes to try:\r\n" +
            "1) Install/repair Microsoft Edge WebView2 Runtime\r\n" +
            "2) Update GPU drivers (or try a different GPU)\r\n" +
            "3) Delete the app's WebView2 cache folder and relaunch\r\n\r\n" +
            $"Cache folder:\r\n- {Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebView2_Cache_v2")}\r\n\r\n" +
            "A detailed log was written to Release/Logs/activity.log.",
            "WebView2 Startup Failure");
    }

    private async void InitializeWebView()
    {
        try 
        {
            _webViewAttemptIndex = 0;
            _webViewHandlerGeneration = 0;
            _webViewRestartQueued = false;
            _webViewFailureShown = false;
            _webViewPageLoaded = false;
            _webViewRendererReloadCount = 0;
            _lastWebViewExitCode = 0;
            _lastWebViewFailReason = "";
            await InitializeWebViewFromAttemptList(startIndex: 0);
        }
        catch (Exception ex)
        {
            ShowStartupError($"WebView2 Error: {ex.Message}", "Fatal Error");
        }
    }

    private void KickoffPostShellStartup()
    {
        _ = StartStartupEssentialsOnceAsync();
        ScheduleDeferredStartup();
    }

    private void CoreWebView2_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.IsSuccess)
        {
            _webViewPageLoaded = true;
            StartupTrace.Mark($"WebView2: NavigationCompleted (appReady={_applicationReady}, initialDataSent={_initialGetDataHandled})");
            LogActivity("[WEBVIEW] Navigation Completed.");
            if (_applicationReady)
            {
                if (!_initialGetDataHandled)
                {
                    _initialGetDataHandled = true;
                    SendDataToWeb(deferHeavyWork: true, deferModScan: false);
                }
                TryRestoreLogsPopout();
            }
            else if (!_initialGetDataHandled)
            {
                _pendingGetDataRequest = true;
            }
            ScheduleDeferredStartup();
            ApplyDeepUIPI();
            return;
        }

        string status = "(unknown)";
        string src = "(unknown)";
        try
        {
            status = e.WebErrorStatus.ToString();
            src = webView?.Source?.ToString() ?? "(unknown)";
            LogActivity($"[WEBVIEW] Navigation FAILED. Status={status} Source={src}");
        }
        catch
        {
            LogActivity("[WEBVIEW] Navigation FAILED (exception while logging status).");
        }

        // Empty black window: the control came up but the page never loaded.
        if (!_webViewPageLoaded)
            HandleWebViewStartupFailure($"Navigation FAILED Status={status}");
    }

    private void CoreWebView2_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (e.Uri.StartsWith("https://f76manager.app/index.html", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(e.Uri, "https://f76manager.app/", StringComparison.OrdinalIgnoreCase))
        {
            _initialGetDataHandled = false;
        }

        if (IsModFile(e.Uri)) 
        {
             e.Cancel = true;
             LogActivity($"[DND] Intercepted Navigation: {e.Uri}");
             HandleModImportUri(e.Uri);
        }
        else if (e.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase) && 
                 !e.Uri.StartsWith("https://f76manager.app/", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            try {
                Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true });
            } catch (Exception ex) {
                LogActivity($"[ERROR] Failed to open external link from nav: {ex.Message}");
            }
        }
    }

    private void CoreWebView2_FrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (IsModFile(e.Uri)) 
        { 
            e.Cancel = true; 
            LogActivity($"[DND] Intercepted Frame Nav: {e.Uri}");
            HandleModImportUri(e.Uri); 
        }
    }

    private void CoreWebView2_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (IsModFile(e.Uri)) 
        { 
            e.Handled = true; 
            LogActivity($"[DND] Intercepted NewWindow: {e.Uri}");
            HandleModImportUri(e.Uri); 
        }
        else if (e.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            e.Handled = true;
            try {
                Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true });
            } catch (Exception ex) {
                LogActivity($"[ERROR] Failed to open external link: {ex.Message}");
            }
        }
    }

    private void CoreWebView2_DownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        if (IsModFile(e.DownloadOperation.Uri))
        {
            e.Cancel = true;
            e.Handled = true;
            LogActivity($"[DND] Intercepted Download: {e.DownloadOperation.Uri}");
            HandleModImportUri(e.DownloadOperation.Uri);
        }
    }

    private void CoreWebView2_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            HandleWebResourceRequested(e);
        }
        catch (Exception ex)
        {
            try { LogError($"[WEBVIEW] Resource request failed: {ex}"); } catch { }
        }
    }

    private void HandleWebResourceRequested(CoreWebView2WebResourceRequestedEventArgs e)
    {
        string uri = e.Request.Uri;

        if (uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (IsModFile(uri))
            {
                e.Response = webView!.CoreWebView2.Environment.CreateWebResourceResponse(null, 204, "No Content", "");
                if (lastSection == "mods") HandleModImportUri(uri);
                return;
            }
        }

        if (webView?.CoreWebView2 != null)
            ServeAppResource(webView.CoreWebView2, e, kickoffStartup: true);
    }

    private static readonly Dictionary<string, string> EmbeddedResourceMap = BuildEmbeddedResourceMap();

    private static Dictionary<string, string> BuildEmbeddedResourceMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in typeof(Form1).Assembly.GetManifestResourceNames())
            map[name] = name;
        return map;
    }

    internal static bool TryReadEmbeddedLocaleJson(string lang, out string json, out string? resolvedName)
    {
        json = "";
        resolvedName = null;
        if (string.IsNullOrWhiteSpace(lang)) return false;

        string primary = $"F76ManagerApp.www.locales.{lang}.json";
        if (!EmbeddedResourceMap.TryGetValue(primary, out resolvedName) && lang.Contains('-'))
        {
            string alt = $"F76ManagerApp.www.locales.{lang.Replace('-', '_')}.json";
            EmbeddedResourceMap.TryGetValue(alt, out resolvedName);
        }

        if (resolvedName == null) return false;
        using var stream = typeof(Form1).Assembly.GetManifestResourceStream(resolvedName);
        if (stream == null) return false;
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        json = reader.ReadToEnd();
        return !string.IsNullOrWhiteSpace(json);
    }

    internal void ServeAppResource(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e, bool kickoffStartup)
    {
        string uri = e.Request.Uri;
        if (!uri.StartsWith("https://f76manager.app/", StringComparison.OrdinalIgnoreCase))
            return;

        string path = uri.Substring("https://f76manager.app/".Length);
        if (string.IsNullOrEmpty(path)) path = "index.html";

        int queryIndex = path.IndexOf('?');
        if (queryIndex >= 0) path = path.Substring(0, queryIndex);
        if (string.IsNullOrEmpty(path)) path = "index.html";

        bool shouldLog =
            path.Equals("index.html", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("logs-popout.html", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("bundle-preview-popout.html", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("theme-creator.html", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("js/app.bundle.js", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("js/logs-popout.bundle.js", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("js/bundle-preview-popout.bundle.js", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("js/theme-creator.bundle.js", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("css/style.bundle.css", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("css/style.css", StringComparison.OrdinalIgnoreCase);

        if (path.Equals("js/user-themes-boot.js", StringComparison.OrdinalIgnoreCase))
        {
            var deferral = e.GetDeferral();
            _ = ServeUserThemesBootAsync(core, e, deferral);
            return;
        }

        if (path.StartsWith("preview-audio/", StringComparison.OrdinalIgnoreCase))
        {
            string token = path.Substring("preview-audio/".Length);
            if (_audioPreviewCache.TryGet(token, out byte[] audioBytes, out string audioMime))
            {
                var audioMs = new MemoryStream(audioBytes);
                e.Response = core.Environment.CreateWebResourceResponse(
                    audioMs, 200, "OK",
                    $"Content-Type: {audioMime}\r\nCache-Control: no-store\r\nAccept-Ranges: bytes");
                return;
            }
            e.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
            return;
        }

        if (path.StartsWith("user-theme-logo/", StringComparison.OrdinalIgnoreCase))
        {
            var logoPath = _themePackageLoader.ResolveLogoPhysicalPath(path);
            if (logoPath != null && File.Exists(logoPath)
                && TryOpenFileAsMemoryStream(logoPath, out var logoMs) && logoMs != null)
            {
                e.Response = core.Environment.CreateWebResourceResponse(
                    logoMs, 200, "OK", VirtualHostResponseHeaders(GetContentType(logoPath), immutable: false));
                return;
            }
            e.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
            return;
        }

        if (path.StartsWith("user-theme-banner/", StringComparison.OrdinalIgnoreCase))
        {
            var bannerPath = _themePackageLoader.ResolveBannerPhysicalPath(path);
            if (bannerPath != null && File.Exists(bannerPath)
                && TryOpenFileAsMemoryStream(bannerPath, out var bannerMs) && bannerMs != null)
            {
                e.Response = core.Environment.CreateWebResourceResponse(
                    bannerMs, 200, "OK", VirtualHostResponseHeaders(GetContentType(bannerPath), immutable: false));
                return;
            }
            e.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
            return;
        }

        string resourceName = path.Equals("favicon.ico", StringComparison.OrdinalIgnoreCase)
            ? "F76ManagerApp.www.assets.Icon.png"
            : "F76ManagerApp.www." + path.Replace('/', '.').Replace('\\', '.');

        EmbeddedResourceMap.TryGetValue(resourceName, out string? match);

        bool preferPhysicalEnv = string.Equals(
            Environment.GetEnvironmentVariable("F76MGR_USE_PHYSICAL_WWW"),
            "1",
            StringComparison.OrdinalIgnoreCase
        );

        string? physicalPath = null;
        bool physicalExists = false;
#if DEBUG
        physicalPath = ResolvePhysicalWwwPath(path, out physicalExists);
        bool preferPhysical = preferPhysicalEnv || physicalExists;
#else
        bool preferPhysical = preferPhysicalEnv;
        if (preferPhysical || match == null)
            physicalPath = ResolvePhysicalWwwPath(path, out physicalExists);
#endif

        if (shouldLog)
        {
            LogActivity($"[WEBVIEW_RESOURCE] {path} preferPhysical={preferPhysical} embeddedMatch={(match != null)}");
        }

        if (kickoffStartup && path.Equals("index.html", StringComparison.OrdinalIgnoreCase))
        {
            StartupTrace.Mark("WebView2: index.html requested");
            KickoffPostShellStartup();
        }
        else if (shouldLog)
        {
            StartupTrace.Mark($"WebView2: resource requested {path}");
        }

        bool isHtml = path.EndsWith(".html", StringComparison.OrdinalIgnoreCase);
        var assembly = typeof(Form1).Assembly;

        if (!preferPhysical && match != null)
        {
            using var stream = assembly.GetManifestResourceStream(match);
            if (stream != null)
            {
                if (isHtml)
                {
                    using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
                    var htmlBytes = System.Text.Encoding.UTF8.GetBytes(ProcessHtmlForWebView(reader.ReadToEnd()));
                    e.Response = core.Environment.CreateWebResourceResponse(
                        new MemoryStream(htmlBytes), 200, "OK", VirtualHostResponseHeaders("text/html", immutable: false));
                    return;
                }

                var ms = new MemoryStream(stream.CanSeek ? (int)stream.Length : 0);
                stream.CopyTo(ms);
                ms.Position = 0;
                string contentType = resourceName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : GetContentType(path);
                e.Response = core.Environment.CreateWebResourceResponse(ms, 200, "OK", VirtualHostResponseHeaders(contentType, immutable: true));
                return;
            }
        }

        if ((preferPhysical || match == null) && physicalExists && physicalPath != null)
        {
            if (isHtml)
            {
                try
                {
                    string rawHtml = File.ReadAllText(physicalPath, System.Text.Encoding.UTF8);
                    var htmlBytes = System.Text.Encoding.UTF8.GetBytes(ProcessHtmlForWebView(rawHtml));
                    e.Response = core.Environment.CreateWebResourceResponse(
                        new MemoryStream(htmlBytes), 200, "OK", VirtualHostResponseHeaders("text/html", immutable: false));
                    if (shouldLog) LogActivity($"[WEBVIEW_RESOURCE] Served physical: {path}");
                    return;
                }
                catch { }
            }
            else if (TryOpenFileAsMemoryStream(physicalPath, out var physicalMs) && physicalMs != null)
            {
                string contentType = GetContentType(physicalPath);
                e.Response = core.Environment.CreateWebResourceResponse(physicalMs, 200, "OK", VirtualHostResponseHeaders(contentType, immutable: false));
                if (shouldLog) LogActivity($"[WEBVIEW_RESOURCE] Served physical: {path}");
                return;
            }
        }

        if (match != null)
        {
            using var stream = assembly.GetManifestResourceStream(match);
            if (stream != null)
            {
                if (isHtml)
                {
                    using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
                    var htmlBytes = System.Text.Encoding.UTF8.GetBytes(ProcessHtmlForWebView(reader.ReadToEnd()));
                    e.Response = core.Environment.CreateWebResourceResponse(
                        new MemoryStream(htmlBytes), 200, "OK", VirtualHostResponseHeaders("text/html", immutable: false));
                    if (shouldLog) LogActivity($"[WEBVIEW_RESOURCE] Served embedded: {path}");
                    return;
                }

                var ms = new MemoryStream(stream.CanSeek ? (int)stream.Length : 0);
                stream.CopyTo(ms);
                ms.Position = 0;
                string contentType = resourceName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : GetContentType(path);
                e.Response = core.Environment.CreateWebResourceResponse(ms, 200, "OK", VirtualHostResponseHeaders(contentType, immutable: true));
                if (shouldLog) LogActivity($"[WEBVIEW_RESOURCE] Served embedded: {path}");
                return;
            }
        }

        if (!path.EndsWith("favicon.ico", StringComparison.OrdinalIgnoreCase))
        {
            LogActivity($"[RESOURCE_FAIL] 404 Not Found: {uri}");
        }
        e.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
    }

    private static string ResolvePhysicalWwwPath(string path, out bool exists)
    {
        string rel = path.Replace('/', Path.DirectorySeparatorChar);
        string physicalPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "www", rel);
        if (File.Exists(physicalPath))
        {
            exists = true;
            return physicalPath;
        }
        string altPath = Path.Combine(AppPaths.SettingsFolder, "..", "www", rel);
        exists = File.Exists(altPath);
        return exists ? altPath : physicalPath;
    }

    private string ProcessHtmlForWebView(string html)
    {
        if (html.Contains("?v=X.X.X", StringComparison.Ordinal))
            html = html.Replace("?v=X.X.X", $"?v={CurrentVersion}", StringComparison.Ordinal);

        if (_themesReady)
        {
            const string bootTag = "<script src=\"js/user-themes-boot.js\"></script>";
            if (html.Contains(bootTag, StringComparison.Ordinal))
            {
                if (!_settingsApplied)
                    TryPeekUiThemeFromSettings();
                string safeScript = BuildUserThemesBootScript().Replace("</script", "<\\/script", StringComparison.OrdinalIgnoreCase);
                html = html.Replace(bootTag, $"<script>{safeScript}</script>", StringComparison.Ordinal);
            }
        }

        return html;
    }

    private string GetContentType(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".html" => "text/html",
            ".css" => "text/css",
            ".js" => "application/javascript",
            ".json" => "application/json",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".svg" => "image/svg+xml",
            ".woff2" => "font/woff2",
            ".mp3" => "audio/mpeg",
            ".wav" => "audio/wav",
            ".ogg" => "audio/ogg",
            ".flac" => "audio/flac",
            _ => "application/octet-stream"
        };
    }

    private static string VirtualHostResponseHeaders(string contentType, bool immutable = false)
    {
        if (immutable && contentType is "text/css" or "application/javascript" or "font/woff2"
            or "image/png" or "image/jpeg" or "image/webp" or "image/gif" or "image/svg+xml")
        {
            return $"Content-Type: {contentType}\r\nCache-Control: public, max-age=31536000, immutable";
        }

        return contentType switch
        {
            "text/css" or "application/javascript" or "text/html" or "image/png" or "image/jpeg" or "image/webp" or "image/gif" =>
                $"Content-Type: {contentType}\r\nCache-Control: no-store\r\nPragma: no-cache",
            _ => $"Content-Type: {contentType}",
        };
    }

    private static bool TryOpenFileAsMemoryStream(string path, out MemoryStream? ms)
    {
        ms = null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            ms = new MemoryStream();
            fs.CopyTo(ms);
            ms.Position = 0;
            return true;
        }
        catch
        {
            ms?.Dispose();
            ms = null;
            return false;
        }
    }

    private async Task ServeUserThemesBootAsync(
        CoreWebView2 core,
        CoreWebView2WebResourceRequestedEventArgs e,
        CoreWebView2Deferral deferral)
    {
        try
        {
            try { await _themesLoadTask.ConfigureAwait(true); }
            catch {  }
            _themesReady = true;

            if (!_settingsApplied)
                TryPeekUiThemeFromSettings();

            var js = System.Text.Encoding.UTF8.GetBytes(BuildUserThemesBootScript());
            var bootMs = new MemoryStream(js);
            e.Response = core.Environment.CreateWebResourceResponse(
                bootMs, 200, "OK", VirtualHostResponseHeaders("application/javascript"));
        }
        catch (Exception ex)
        {
            try { LogError($"[THEMES] Boot script failed: {ex.Message}"); } catch { }
            try
            {
                var fallback = System.Text.Encoding.UTF8.GetBytes(
                    "window.__F76_BOOT_UI_THEME=\"fallout\";window.__F76_USER_THEME_IDS=[];window.__F76_USER_THEME_CSS={};window.__F76_BOOT_UI_ANIMATIONS=true;");
                e.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(fallback), 200, "OK", VirtualHostResponseHeaders("application/javascript"));
            }
            catch { }
        }
        finally
        {
            try { deferral.Complete(); } catch { }
        }
    }
}
