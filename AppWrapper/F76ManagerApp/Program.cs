// Modded Wolf Was Here!!
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace F76ManagerApp;

static class Program
{
    private static Mutex? _mutex = null;

    internal const string WebViewNoSandboxArg = "--webview-no-sandbox";
    internal const string WebViewNoSandboxBrowserArgs =
        "--no-sandbox --disable-gpu --disable-features=RendererCodeIntegrity";

    internal static bool WebViewNoSandbox { get; private set; }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_RESTORE = 9;

    [STAThread]
    static void Main(string[] args)
    {
        args ??= Array.Empty<string>();
        WebViewNoSandbox = args.Any(a =>
            string.Equals(a, WebViewNoSandboxArg, StringComparison.OrdinalIgnoreCase));

        string? link = args.FirstOrDefault(a => a.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase));
        if (Managers.NxmProxy.IsOtherGameLink(link) && Managers.NxmProxy.TryForward(link!)) return;

        bool forPhone = args.Any(a => string.Equals(a, "--phone", StringComparison.OrdinalIgnoreCase));

        const string appName = "F76ManagerApp-SingleInstance-Mutex";
        bool createdNew;

        _mutex = new Mutex(true, appName, out createdNew);

        if (!createdNew && forPhone)
        {
            Environment.ExitCode = Form1.PhoneExitOtherInstance;
            return;
        }

        if (!createdNew)
        {
            string message = args.Length > 0 && args[0].StartsWith("nxm://", StringComparison.OrdinalIgnoreCase)
                ? args[0]
                : "SHOW";
            foreach (var a in args)
            {
                if (a.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase))
                {
                    message = a;
                    break;
                }
            }

            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (true)
            {
                try
                {
                    using var client = new System.IO.Pipes.NamedPipeClientStream(".", "F76ManagerPipe", System.IO.Pipes.PipeDirection.Out);
                    client.Connect(2000);
                    using var writer = new StreamWriter(client);
                    writer.Write(message);
                    writer.Flush();
                    break;
                }
                catch
                {
                    if (DateTime.UtcNow >= deadline) break;
                    Thread.Sleep(250);
                }
            }

            Process current = Process.GetCurrentProcess();
            foreach (Process process in Process.GetProcessesByName(current.ProcessName))
            {
                if (process.Id != current.Id)
                {
                    IntPtr handle = process.MainWindowHandle;
                    if (handle != IntPtr.Zero)
                    {
                        ShowWindow(handle, SW_RESTORE);
                        SetForegroundWindow(handle);
                    }
                    break;
                }
            }
            return;
        }

        StartupTrace.BeginSession(Form1.CurrentVersion);
        StartupTrace.Mark("Main: single-instance mutex acquired");
        if (WebViewNoSandbox)
            StartupTrace.Mark("Main: WebView no-sandbox relaunch");

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => LogUnhandled("UI", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogUnhandled("AppDomain", e.ExceptionObject as Exception);
        StartupTrace.Mark("Main: ApplicationConfiguration.Initialize done");
        
        Application.ApplicationExit += (s, e) => {
            ReleaseSingleInstanceMutex();
        };

        Form1.RememberExeForPhone();
        if (forPhone)
        {
            var hidden = new Form1();
            hidden.FormClosed += (_, _) => Application.ExitThread();
            hidden.StartForPhone();
            Application.Run();
            return;
        }

        var webViewEnvironment = BeginPrewarmWebViewEnvironment();
        StartupTrace.Mark("Main: WebView2 environment prewarm started");
        var form = new Form1(webViewEnvironment);
        StartupTrace.Mark("Main: Form1 constructed");
        foreach (var a in args)
        {
            if (a.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase))
            {
                form.InitialNxmLink = a;
                break;
            }
        }

        Application.Run(form);
    }

    internal static void ReleaseSingleInstanceMutex()
    {
        try
        {
            if (_mutex != null)
            {
                try { _mutex.ReleaseMutex(); } catch { }
                try { _mutex.Dispose(); } catch { }
                _mutex = null;
            }
        }
        catch { }
    }

    private static Task<CoreWebView2Environment> BeginPrewarmWebViewEnvironment()
    {
        string userData = WebViewNoSandbox
            ? Form1.GetNoSandboxWebViewUserDataFolder()
            : Form1.GetDefaultWebViewUserDataFolder();
        try
        {
            Directory.CreateDirectory(userData);
        }
        catch { }

        CoreWebView2EnvironmentOptions? options = null;
        if (WebViewNoSandbox)
            options = new CoreWebView2EnvironmentOptions(WebViewNoSandboxBrowserArgs);

        return CoreWebView2Environment.CreateAsync(null, userData, options);
    }

    private static void LogUnhandled(string source, Exception? ex)
    {
        try
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
            Directory.CreateDirectory(dir);
            string text = $"[{DateTime.Now:T}] [UNHANDLED:{source}] {ex}\r\n";
            File.AppendAllText(Path.Combine(dir, "error.log"), text);
            File.AppendAllText(Path.Combine(dir, "activity.log"), text);
        }
        catch
        {
        }
    }
}
