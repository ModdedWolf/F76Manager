using System.Diagnostics;

using System.Text.Json;

using Microsoft.Web.WebView2.Core;

using Microsoft.Web.WebView2.WinForms;

using F76ManagerApp.Managers;



namespace F76ManagerApp;



public partial class Form1

{

    private Task<CoreWebView2Environment>? _prewarmedWebViewEnvironment;
    private Task? _essentialsBackgroundTask;
    private bool _startupLoadHooked;
    private bool _applicationReady;
    private bool _pendingGetDataRequest;
    private bool _initialGetDataHandled;
    private bool _webViewHandlersAttached;
    private bool _deferredStartupScheduled;
    private bool _essentialsLoadStarted;

    public Form1(Task<CoreWebView2Environment>? prewarmedWebViewEnvironment = null)
    {
        _prewarmedWebViewEnvironment = prewarmedWebViewEnvironment;
        InitializeComponent();
        TryApplySavedWindowBounds();

        _themePackageLoader = new ThemePackageLoader(LogActivity, LogError);
        _themesLoadTask = Task.Run(() =>
        {
            try
            {
                _themePackageLoader.Reload();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[THEMES] Early load failed: {ex.Message}");
            }
            finally
            {
                _themesReady = true;
            }
        });

        _essentialsBackgroundTask = Task.Run(RunBackgroundEssentialsAsync);

        PrepareWebViewShell();

        this.Load += Form1_StartupLoad;
        this.Load += Form1_NxmStartupLoad;
        this.FormClosing += Form1_FormClosing;
        this.Activated += (_, _) => { if (lastSection == "bundle") RefreshCreationsIfFilesChanged(); };
        Application.ApplicationExit += OnApplicationExit;

        MainInstance = this;
        this.FormClosed += (_, _) => { if (ReferenceEquals(MainInstance, this)) MainInstance = null; };

        try
        {
            if (!Directory.Exists(logFolderPath)) Directory.CreateDirectory(logFolderPath);
            EnsureIpcServerStarted();
            StartPhoneServer();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[INIT] Minimal startup failed: {ex.Message}");
        }
    }

    private async void Form1_NxmStartupLoad(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(InitialNxmLink)) return;
        LogActivity("[NEXUS] App launched from an NXM link; waiting for startup to finish.");

        while (!_applicationReady && !IsDisposed)
            await Task.Delay(50).ConfigureAwait(true);

        if (IsDisposed) return;
        await Task.Delay(300).ConfigureAwait(true);
        _ = HandleNxmLinkAsync(InitialNxmLink);
    }

    private async void Form1_StartupLoad(object? sender, EventArgs e)
    {
        if (_startupLoadHooked) return;
        _startupLoadHooked = true;

        try
        {
            StartupTrace.Mark("Form1.Load fired (window handle created)");
            try { ApplyWindowChromeFromTheme(uiTheme); } catch { }

            _ = StartStartupEssentialsOnceAsync();

            await InitializeWebViewFromAttemptList(startIndex: 0).ConfigureAwait(true);
            StartupTrace.Mark("WebView2 initialized + navigation started");
        }
        catch (Exception ex)
        {
            try
            {
                File.WriteAllText(
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FATAL_CRASH.txt"),
                    ex.ToString());
            }
            catch (Exception writeEx)
            {
                Debug.WriteLine($"[CRASH] Failed to write crash log: {writeEx.Message}");
            }

            ShowStartupError(
                $"F76 Manager failed to start:\r\n\r\n{ex.Message}",
                "Startup Error");
        }
    }

    private void MarkApplicationReady()
    {
        if (_applicationReady) return;

        _applicationReady = true;
        StartupTrace.Mark("Application ready (essentials loaded)");

        try
        {
            if (logsPopoutOpen)
            {
                BeginInvoke(new Action(() =>
                {
                    if (webView?.CoreWebView2 != null)
                        TryRestoreLogsPopout();
                    else
                    {
                        BeginInvoke(new Action(TryRestoreLogsPopout));
                    }
                }));
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LOGS] Schedule restore failed: {ex.Message}");
        }

        FlushPendingGetData();
    }

    internal void ScheduleDeferredStartup()
    {
        if (_deferredStartupScheduled) return;
        _deferredStartupScheduled = true;
        BeginInvoke(RunDeferredStartup);
    }

    private async Task StartStartupEssentialsOnceAsync()
    {
        if (_essentialsLoadStarted) return;
        _essentialsLoadStarted = true;

        try
        {
            await InitializeStartupEssentialsAsync().ConfigureAwait(true);
            MarkApplicationReady();
        }
        catch (Exception ex)
        {
            LogError($"[INIT] Startup essentials failed: {ex.Message}");
        }
    }

    private void PrepareWebViewShell()
    {
        if (webView != null) return;

        webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(18, 18, 18),
        };
        Controls.Add(webView);
    }

    private void FlushPendingGetData()
    {
        if (!_pendingGetDataRequest) return;
        _pendingGetDataRequest = false;
        _initialGetDataHandled = true;
        SendDataToWeb(deferHeavyWork: true, deferModScan: false, allowPrewarmed: true);
    }

    private async Task RunBackgroundEssentialsAsync()
    {
        StartupTrace.Mark("Essentials(bg): start");
        _configManager = new GameConfigManager(LogActivity, (t, m) => RunOnUiThreadSafe(() => SendStatusMessage(t, m)));
        _modManager = new ModManager(
            _configManager,
            LogActivity,
            (t, m) => RunOnUiThreadSafe(() => SendStatusMessage(t, m)),
            (t, m, key, args) => RunOnUiThreadSafe(() => SendStatusMessage(t, m, key, args)));
        _conflictManager = new ConflictManager(LogActivity);
        _platformManager = new PlatformManager();
        _bundleManager = new BundleManager(
            LogActivity,
            (t, m) => RunOnUiThreadSafe(() => SendStatusMessage(t, m)),
            _modManager.UpdateModMetadata,
            _modManager.ToggleMods,
            LogError,
            _modManager.ResolveArchiveOnDisk,
            _modManager.ToActiveDataModKey,
            () => AppPaths.LiveBundlesPath);
        _endorsementManager = new EndorsementManager(
            Path.Combine(settingsFolderPath, "endorsement.json"),
            LogActivity,
            () => SendMessageToWeb(JsonSerializer.Serialize(new { type = "SHOW_ENDORSEMENT" }))
        );

        try
        {
            Directory.CreateDirectory(logFolderPath);
            Directory.CreateDirectory(profilesFolderPath);
            Directory.CreateDirectory(settingsFolderPath);
            CleanupBundleIsolateWorkspace();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[INIT] Failed to create startup directories: {ex.Message}");
        }

        StartupTrace.Mark("Essentials(bg): managers constructed");
        await LoadSettingsAsync().ConfigureAwait(false);
        StartupTrace.Mark("Essentials(bg): settings loaded");
        ApplyDefaultPathsIfEmpty();
        StartupTrace.Mark("Essentials(bg): default paths resolved");
        LoadProfiles();
        StartupTrace.Mark("Essentials(bg): profiles loaded");
        SyncAppPaths(quick: true);
        StartupTrace.Mark("Essentials(bg): SyncAppPaths(quick) done");

        if (_platformManager.CurrentPlatform == GamePlatform.Steam && _platformManager.IsPts)
        {
            try
            {
                if (SeedPtsFromLiveIfNeeded())
                {
                    LoadModPresetsForBranch(true);
                    StartupTrace.Mark("Essentials(bg): PTS seeded from Live");
                }
            }
            catch (Exception seedEx)
            {
                LogError($"[INIT] PTS seed on startup failed: {seedEx.Message}");
            }
        }

        EnsurePtsCreationsSeparated();
        await RunVirtualModModeStartupSelfHealAsync().ConfigureAwait(false);
        RepairUnsafeArchiveNames();
        RestoreNexusSession();
        StartupTrace.Mark("Essentials(bg): Nexus session restored");

        try
        {
            await _themesLoadTask.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogError($"[THEMES] Wait for early load failed: {ex.Message}");
        }
        _themesReady = true;

        try
        {
            StartupTrace.Mark("GetModsList warm: start (background)");
            var warmedMods = _modManager.GetModsList();
            StartupTrace.Mark($"GetModsList warm: done ({warmedMods.Count} mods)");
            PrewarmStatsCachesInBackground(warmedMods);
            PrewarmInitialUpdateDataJson();
        }
        catch (Exception ex)
        {
            LogError($"[INIT] Mod list warm failed: {ex.Message}");
        }
    }

    private void PrewarmStatsCachesInBackground(IReadOnlyList<ModManager.ModListItem> mods)
    {
        try
        {
            string dataPath = Path.Combine(gamePath, "Data");
            if (!string.IsNullOrWhiteSpace(gamePath) && Directory.Exists(dataPath) && !_gameDataSizeScanRunning)
            {
                _gameDataSizeScanRunning = true;
                _ = Task.Run(() =>
                {
                    try
                    {
                        _cachedGameDataSizeBytes = GetDirectorySize(dataPath);
                        _cachedGameDataSizePath = dataPath;
                        if (_initialGetDataHandled)
                            RunOnUiThreadSafe(() => SendDataToWeb(deferHeavyWork: true));
                        else
                            _prewarmedInitialDataJson = null;
                    }
                    catch (Exception ex) { LogError($"[DATA] Background data-size prewarm failed: {ex.Message}"); }
                    finally { _gameDataSizeScanRunning = false; }
                });
            }

            if (!_activeModsSizeScanRunning)
            {
                var enabledNames = new List<string>(mods.Count);
                foreach (var m in mods)
                {
                    if (!string.Equals(m.status, "enabled", StringComparison.Ordinal)) continue;
                    if (IsConfigListKey(m.originalName) || IsCoreIniHealthKey(m.originalName)) continue;
                    enabledNames.Add(m.originalName);
                }
                enabledNames.Sort(StringComparer.OrdinalIgnoreCase);
                string signature = string.Join("\n", enabledNames);
                _activeModsSizeScanRunning = true;
                _ = Task.Run(() =>
                {
                    try
                    {
                        long activeModsBytes = 0;
                        foreach (var path in _modManager.GetEnabledModPaths())
                        {
                            try
                            {
                                if (File.Exists(path))
                                    activeModsBytes += new FileInfo(path).Length;
                            }
                            catch { }
                        }
                        _cachedActiveModsSizeDisplay = FormatSize(activeModsBytes);
                        _cachedActiveModsSizeSignature = signature;
                        if (_initialGetDataHandled)
                            RunOnUiThreadSafe(() => SendDataToWeb(deferHeavyWork: true));
                        else
                            _prewarmedInitialDataJson = null;
                    }
                    catch (Exception ex) { LogError($"[DATA] Background active-mod size prewarm failed: {ex.Message}"); }
                    finally { _activeModsSizeScanRunning = false; }
                });
            }
        }
        catch { }
    }

    private async Task InitializeStartupEssentialsAsync()
    {
        if (_essentialsBackgroundTask != null)
            await _essentialsBackgroundTask.ConfigureAwait(true);
        else
            await RunBackgroundEssentialsAsync().ConfigureAwait(true);

        var runtimeTimer = new System.Windows.Forms.Timer { Interval = 10000 };
        runtimeTimer.Tick += (_, _) =>
        {
            try { _endorsementManager.Tick(10); }
            catch (Exception ex) { LogError($"[ENDORSE] Tick failed: {ex}"); }
        };
        runtimeTimer.Start();

        EnsureTweakIniWatcher();

        this.AllowDrop = false;

        try
        {
            ApplyWindowChromeFromTheme(uiTheme);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[INIT] Failed to apply window chrome: {ex.Message}");
        }

        Application.AddMessageFilter(this);
    }



    private async Task RunVirtualModModeStartupSelfHealAsync()
    {
        try
        {
            if (!virtualModMode && !_modManager.HasStagedFiles()) return;

            if (IsGameRunning() || (virtualModMode && _modManager.HasPendingManagedArtifacts()))
            {
                LogActivity("[STARTUP] VMM self-heal skipped (game running or runtime session pending).");
                return;
            }

            if (virtualModMode)
            {
                int moved = await Task.Run(() => _modManager.MoveLiveModsIntoStaging()).ConfigureAwait(false);
                if (moved > 0)
                    LogActivity($"[STARTUP] VMM self-heal moved {moved} leftover live file(s) into staging.");
            }
            else
            {
                int moved = await Task.Run(() => _modManager.MoveStagedModsToLive()).ConfigureAwait(false);
                if (moved > 0)
                {
                    await Task.Run(() => _modManager.RedeployDirect()).ConfigureAwait(false);
                    LogActivity($"[STARTUP] Direct-mode self-heal moved {moved} staged file(s) back to the game and redeployed.");
                }
            }
        }
        catch (Exception ex)
        {
            LogError($"[STARTUP] VMM self-heal failed: {ex.Message}");
        }
    }

    private void InitializeStartupEssentials()

    {

        InitializeStartupEssentialsAsync().GetAwaiter().GetResult();

    }



    private void RunDeferredStartup()

    {

        Task.Run(() =>

        {

            try

            {

                RunOnUiThreadSafe(() =>

                {

                    try { EnableDragDropMessages(this.Handle); }

                    catch (Exception ex) { Debug.WriteLine($"[INIT] Failed to enable drag/drop message filter: {ex.Message}"); }



                    try { InitializeTrayIcon(); }

                    catch (Exception ex) { Debug.WriteLine($"[INIT] Failed to initialize tray icon: {ex.Message}"); }

                });



                try

                {

                    _essentialsBackgroundTask?.Wait();

                    CleanupLogs();

                    EnsurePipboyCrtOnDefaultMigration();

                    EnsurePipboyPrefsIniScrubMigration();

                    EnsureGameIntegrityRepairMigration();

                    EnsureLooseConfigDeployRepairMigration();

                    EnsureAllPrefsIniWritable();

                    SyncAppPaths();

                }

                catch (Exception ex)

                {

                    LogError($"[INIT] Background migrations failed: {ex.Message}");

                }



                try

                {

                    Security.Init(LogActivity, RequestGracefulExit);

                    Security.StartMonitoring();

                    RunOnUiThreadSafe(() => LogActivity("Security monitor started."));

                }

                catch (Exception ex)

                {

                    RunOnUiThreadSafe(() => LogActivity($"[CRITICAL] Failed to start Security monitor: {ex.Message}"));

                }



                Task.Delay(5000).ContinueWith(_ =>

                {

                    try { ReconcileActiveProfileEnabledMods(); }

                    catch (Exception ex) { LogError($"[INIT] Profile reconcile failed: {ex.Message}"); }



                    RunOnUiThreadSafe(() =>

                    {

                        LogActivity("===========================================");

                        LogActivity($"F76 Manager v{CurrentVersion} Initialized");

                        LogActivity($"• Game Path: {gamePath}");

                        LogActivity($"• INI Path:  {documentsPath}");

                        LogActivity($"• Admin Mode: {IsRunningAsAdmin()}");

                        LogActivity($"• UI Language: {applicationLanguage}");

                        LogActivity("===========================================");

                    });

                });



                Task.Delay(10000).ContinueWith(_ =>

                {

                    try { RefreshConflictCount(); }

                    catch (Exception ex) { LogError($"[INIT] Deferred conflict scan failed: {ex.Message}"); }

                });

            }

            catch (Exception ex)

            {

                RunOnUiThreadSafe(() => LogError($"[INIT] Deferred startup worker failed: {ex.Message}"));

            }

        });

    }



    private void TryApplySavedWindowBounds()
    {
        try
        {
            if (File.Exists(settingsPath))
            {
                string json = File.ReadAllText(settingsPath);
                _preloadedSettingsJson = json;
                ApplyBootPeekFromSettingsJson(json);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[INIT] Could not read saved window bounds: {ex.Message}");
        }

        ApplyWindowLayout();
    }

    private const int DefaultWindowWidth = 1280;
    private const int DefaultWindowHeight = 800;
    private const int MinWindowWidth = 760;
    private const int MinWindowHeight = 480;

    private void FitWindowToScreen()
    {
        int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
        float scale = dpi / 96f;

        bool hasSavedPosition = windowTop != -1 && windowLeft != -1;
        Screen screen = hasSavedPosition
            ? Screen.FromPoint(new Point(windowLeft + 40, windowTop + 20))
            : Screen.FromPoint(Cursor.Position);
        Rectangle work = screen.WorkingArea;

        bool legacyDefault = windowDpi <= 0 && windowWidth == DefaultWindowWidth && windowHeight == DefaultWindowHeight;
        bool useSavedSize = _windowSizeFromSettings && !legacyDefault && windowWidth > 0 && windowHeight > 0;

        int width, height;
        bool maximize = windowMaximized;
        if (useSavedSize)
        {
            width = windowWidth;
            height = windowHeight;
            if (windowDpi > 0 && windowDpi != dpi)
            {
                width = (int)Math.Round(width * (float)dpi / windowDpi);
                height = (int)Math.Round(height * (float)dpi / windowDpi);
            }
        }
        else
        {
            width = (int)Math.Round(DefaultWindowWidth * scale);
            height = (int)Math.Round(DefaultWindowHeight * scale);
            if (width > work.Width || height > work.Height) maximize = true;
        }

        var minSize = new Size(
            Math.Min((int)Math.Round(MinWindowWidth * scale), work.Width),
            Math.Min((int)Math.Round(MinWindowHeight * scale), work.Height));
        this.MinimumSize = minSize;

        width = Math.Clamp(width, minSize.Width, work.Width);
        height = Math.Clamp(height, minSize.Height, work.Height);

        var bounds = new Rectangle(windowLeft, windowTop, width, height);
        bool onScreen = hasSavedPosition && useSavedSize
            && Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Point(bounds.Left + Math.Min(100, width / 2), bounds.Top + 10)));
        if (onScreen)
        {
            if (bounds.Right > work.Right) bounds.X = Math.Max(work.Left, work.Right - width);
            if (bounds.Bottom > work.Bottom) bounds.Y = Math.Max(work.Top, work.Bottom - height);
        }
        else
        {
            bounds.X = work.Left + (work.Width - width) / 2;
            bounds.Y = work.Top + (work.Height - height) / 2;
        }

        this.StartPosition = FormStartPosition.Manual;
        this.Bounds = bounds;
        if (maximize) this.WindowState = FormWindowState.Maximized;

        windowWidth = width;
        windowHeight = height;
        windowLeft = bounds.X;
        windowTop = bounds.Y;
        windowMaximized = maximize;
        windowDpi = dpi;
        _windowLayoutApplied = true;
    }

    private void ApplyWindowLayout()
    {
        this.Text = "F76 Manager";
        this.BackColor = Color.FromArgb(18, 18, 18);

        FitWindowToScreen();

        try
        {
            using var iconStream = typeof(Form1).Assembly.GetManifestResourceStream("F76ManagerApp.Icon.ico");
            if (iconStream != null)
            {
                this.Icon = new Icon(iconStream);
            }
            else
            {
                string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Icon.ico");
                if (File.Exists(iconPath)) this.Icon = new Icon(iconPath);
                else
                {
                    var exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                    if (exeIcon != null) this.Icon = exeIcon;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[INIT] Failed to load app icon: {ex.Message}");
        }
    }



    private static void CleanupBundleIsolateWorkspace()
    {
        try
        {
            string isolateRoot = AppPaths.BundleIsolatePath;
            if (!Directory.Exists(isolateRoot)) return;

            foreach (string dir in Directory.GetDirectories(isolateRoot))
            {
                try { Directory.Delete(dir, recursive: true); }
                catch (Exception ex) { Debug.WriteLine($"[INIT] Bundle workspace cleanup failed for '{dir}': {ex.Message}"); }
            }

            foreach (string file in Directory.GetFiles(isolateRoot))
            {
                try { File.Delete(file); }
                catch (Exception ex) { Debug.WriteLine($"[INIT] Bundle workspace file cleanup failed for '{file}': {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[INIT] Bundle workspace cleanup failed: {ex.Message}");
        }
    }

    internal static string GetDefaultWebViewUserDataFolder() =>
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebView2_Cache_v2", "profile_default");

    internal static string GetNoSandboxWebViewUserDataFolder() =>
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebView2_Cache_v2", "profile_no_sandbox");

}


