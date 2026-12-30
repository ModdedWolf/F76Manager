using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace F76ManagerApp.Managers;

public static class NxmProxy
{
    public const string OwnGame = "fallout76";
    private const string CommandKey = @"Software\Classes\nxm\shell\open\command";

    private static readonly TimeSpan ReturnWindow = TimeSpan.FromSeconds(5);

    private static string DataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "F76Manager");
    private static string LastForwardFile => Path.Combine(DataFolder, "nxm-last-forward.txt");

    public static bool IsOtherGameLink(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme.Equals("nxm", StringComparison.OrdinalIgnoreCase)
        && uri.Host.Length > 0
        && !uri.Host.Equals(OwnGame, StringComparison.OrdinalIgnoreCase);

    public static bool TryForward(string url)
    {
        try
        {
            var config = NxmProxyConfig.Load();
            string? location = config.Enabled ? config.CommandFor(new Uri(url).Host) : null;
            if (!IsUsable(location) || BuildStartInfo(location!, url) is not { } start) return false;

            Directory.CreateDirectory(DataFolder);
            if (JustForwarded(LastForwardFile, url, DateTime.UtcNow)) return false;

            using var process = Process.Start(start);
            Log($"[NEXUS] Link for another game passed to {Path.GetFileName(start.FileName)}.");
            return true;
        }
        catch (Exception ex)
        {
            Log($"[NEXUS] Could not pass a link for another game on: {ex.Message}");
            return false;
        }
    }

    public static void KeepCurrentHandler()
    {
        var config = NxmProxyConfig.Load();
        string location = Simplify(ReadCommand(Registry.CurrentUser) ?? "");
        if (!IsUsable(location) || IsVortexProxy(location) || config.Apps.Any(a => IsUsable(a.Location))) return;
        config.EverythingElse = config.AddApp(NameFor(location), location).Id;
        config.Save();
    }

    public static NxmProxyConfig DetectSetup()
    {
        var config = new NxmProxyConfig();
        try
        {
            string vortexProxy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nxmproxy", "config.toml");
            if (File.Exists(vortexProxy)) config = NxmProxyConfig.FromVortexProxy(File.ReadAllText(vortexProxy));

            var known = config.Apps.Select(a => ExeOf(a.Location)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string found in InstalledManagers())
            {
                string location = Simplify(found);
                if (IsUsable(location) && !IsVortexProxy(location) && known.Add(ExeOf(location)))
                    config.AddApp(NameFor(location), location);
            }
            if (config.EverythingElse.Length == 0) config.EverythingElse = config.Apps.FirstOrDefault()?.Id ?? "";
        }
        catch (Exception ex)
        {
            Log($"[NEXUS] Could not look for other mod managers: {ex.Message}");
        }
        return config;
    }

    private static IEnumerable<string> InstalledManagers()
    {
        yield return ReadCommand(Registry.CurrentUser) ?? "";
        yield return ReadCommand(Registry.LocalMachine) ?? "";
        foreach (string exe in FindVortex()) yield return exe;
        foreach (string exe in FindModOrganizer()) yield return exe;
    }

    private static bool IsVortexProxy(string location) =>
        Path.GetFileName(ExeOf(location)).Equals("nxmproxy.exe", StringComparison.OrdinalIgnoreCase);

    public static string NameFor(string location)
    {
        string exe = ExeOf(location);
        string name = Path.GetFileNameWithoutExtension(exe);
        if (name.Equals("nxmhandler", StringComparison.OrdinalIgnoreCase)
            || name.Equals("ModOrganizer", StringComparison.OrdinalIgnoreCase)) return "Mod Organizer 2";
        try
        {
            string? product = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).ProductName?.Trim() : null;
            return string.IsNullOrEmpty(product) ? name : product;
        }
        catch (IOException)
        {
            return name;
        }
    }

    public static string Simplify(string command)
    {
        var parts = SplitCommand(command);
        if (parts.Length == 0) return command.Trim();
        var extra = parts.Skip(1).Where(p => p != "%1").ToArray();
        bool vortex = Path.GetFileName(parts[0]).Equals("Vortex.exe", StringComparison.OrdinalIgnoreCase);
        return extra.Length == 0 || (vortex && extra is ["-d"] or ["--download"]) ? parts[0] : command.Trim();
    }

    private static string ExeOf(string location) => SplitCommand(location).FirstOrDefault() ?? "";

    public static string CommandForExe(string exe)
    {
        string name = Path.GetFileName(exe);
        if (name.Equals("Vortex.exe", StringComparison.OrdinalIgnoreCase))
            return $"\"{exe}\" \"-d\" \"%1\"";
        if (name.Equals("ModOrganizer.exe", StringComparison.OrdinalIgnoreCase))
        {
            string helper = Path.Combine(Path.GetDirectoryName(exe) ?? "", "nxmhandler.exe");
            if (File.Exists(helper)) exe = helper;
        }
        return $"\"{exe}\" \"%1\"";
    }

    public static ProcessStartInfo? BuildStartInfo(string location, string url)
    {
        string[] parts = SplitCommand(location);
        if (parts.Length == 1) parts = SplitCommand(CommandForExe(parts[0]));
        if (parts.Length == 0) return null;

        var start = new ProcessStartInfo(parts[0])
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(parts[0]) ?? ""
        };
        bool placed = false;
        foreach (string part in parts.Skip(1))
        {
            bool hasLink = part.Contains("%1") || part.Contains("%L", StringComparison.OrdinalIgnoreCase);
            placed |= hasLink;
            start.ArgumentList.Add(hasLink
                ? part.Replace("%1", url).Replace("%L", url, StringComparison.OrdinalIgnoreCase)
                : part);
        }
        if (!placed) start.ArgumentList.Add(url);
        return start;
    }

    public static bool IsUsable(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        string[] parts = SplitCommand(command);
        return parts.Length > 0 && Path.IsPathFullyQualified(parts[0]) && File.Exists(parts[0]) && !IsThisApp(parts[0]);
    }

    public static bool IsThisApp(string exe)
    {
        if (exe.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return true;
        string name = new(Path.GetFileNameWithoutExtension(exe).Where(char.IsLetterOrDigit).ToArray());
        return name.StartsWith("F76Manager", StringComparison.OrdinalIgnoreCase);
    }

    public static bool JustForwarded(string file, string url, DateTime now)
    {
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
        if (File.Exists(file))
        {
            string[] last = File.ReadAllText(file).Split('|');
            if (last.Length == 2 && last[0] == hash && long.TryParse(last[1], out long ticks)
                && (now - new DateTime(ticks, DateTimeKind.Utc)).Duration() < ReturnWindow)
                return true;
        }
        File.WriteAllText(file, $"{hash}|{now.Ticks}");
        return false;
    }

    private static string? ReadCommand(RegistryKey root)
    {
        using var key = root.OpenSubKey(CommandKey);
        return key?.GetValue("") as string;
    }

    private static IEnumerable<string> FindVortex()
    {
        const string uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var list = root.OpenSubKey(uninstall);
            if (list == null) continue;
            foreach (string name in list.GetSubKeyNames())
            {
                using var app = list.OpenSubKey(name);
                if (app?.GetValue("DisplayName") is not string title
                    || !title.StartsWith("Vortex", StringComparison.OrdinalIgnoreCase)) continue;
                if (app.GetValue("DisplayIcon") is string icon)
                {
                    string exe = icon.Split(',')[0].Trim().Trim('"');
                    if (Path.GetFileName(exe).Equals("Vortex.exe", StringComparison.OrdinalIgnoreCase))
                        yield return exe;
                }
            }
        }
    }

    private static IEnumerable<string> FindModOrganizer()
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ModOrganizer");
        foreach (string file in new[] { "downloadhandler.ini", "nxmhandler.ini" })
        {
            string ini = Path.Combine(folder, file);
            if (!File.Exists(ini)) continue;
            foreach (string exe in ModOrganizerPaths(File.ReadAllText(ini))) yield return exe;
        }
    }

    public static IEnumerable<string> ModOrganizerPaths(string ini) =>
        Regex.Matches(ini, @"executable=""?([^""\r\n]*ModOrganizer\.exe)", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value.Replace(@"\\", @"\").Replace('/', '\\'));

    private static string[] SplitCommand(string command)
    {
        var match = Regex.Match(Environment.ExpandEnvironmentVariables(command.Trim()),
            @"^(?:""([^""]+)""|(.+?\.exe)(?=\s|$)|(\S+))\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!match.Success) return Array.Empty<string>();
        string exe = match.Groups[1].Value + match.Groups[2].Value + match.Groups[3].Value;
        string rest = match.Groups[4].Value;
        if (rest.Length == 0) return new[] { exe };

        IntPtr args = CommandLineToArgvW("app " + rest, out int count);
        if (args == IntPtr.Zero) return new[] { exe };
        try
        {
            return Enumerable.Range(1, count - 1)
                .Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(args, i * IntPtr.Size)) ?? "")
                .Prepend(exe).ToArray();
        }
        finally
        {
            LocalFree(args);
        }
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogFolder);
            File.AppendAllText(Path.Combine(AppPaths.LogFolder, "activity.log"), $"[{DateTime.Now:T}] {message}\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
