using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace F76ManagerApp.Managers
{
    public enum GamePlatform
    {
        Steam,
        Xbox
    }

    public class PlatformManager
    {
        public const int SteamLiveAppId = 1151340;
        public const int SteamPtsAppId = 1836200;
        public const string DefaultPtsInstallDir = "Fallout 76 Playtest";
        public const string DefaultSteamFallbackPath = @"C:\Program Files (x86)\Steam\steamapps\common\Fallout76";
        public const string DefaultXboxFallbackPath = @"C:\XboxGames\Fallout 76\Content";

        public GamePlatform CurrentPlatform { get; private set; } = GamePlatform.Steam;
        public bool IsPts { get; private set; } = false;
        private Action<string>? _logger;

        public PlatformManager(Action<string>? logger = null)
        {
            _logger = logger;
        }

        public void SetPlatform(GamePlatform platform)
        {
            CurrentPlatform = platform;
            if (platform != GamePlatform.Steam)
                IsPts = false;
        }

        public void SetPts(bool isPts)
        {
            if (CurrentPlatform != GamePlatform.Steam)
            {
                IsPts = false;
                return;
            }
            IsPts = isPts;
        }

        public static GamePlatform? TryDetectPlatformFromGamePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;

            string trimmed = path.Trim();

            if (trimmed.Contains("XboxGames", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains("ModifiableWindowsApps", StringComparison.OrdinalIgnoreCase))
            {
                return GamePlatform.Xbox;
            }

            if (trimmed.Contains("steamapps", StringComparison.OrdinalIgnoreCase))
            {
                return GamePlatform.Steam;
            }

            try
            {
                string dir = trimmed;
                if (File.Exists(trimmed) && !Directory.Exists(trimmed))
                    dir = Path.GetDirectoryName(trimmed) ?? trimmed;

                foreach (string probe in EnumerateGameRootProbes(dir))
                {
                    if (!Directory.Exists(probe)) continue;
                    if (File.Exists(Path.Combine(probe, "Project76_GamePass.exe")))
                        return GamePlatform.Xbox;
                    if (File.Exists(Path.Combine(probe, "Fallout76.exe")))
                        return GamePlatform.Steam;
                }
            }
            catch
            {
            }

            if (trimmed.Contains("Steam", StringComparison.OrdinalIgnoreCase))
                return GamePlatform.Steam;

            return null;
        }

        private static IEnumerable<string> EnumerateGameRootProbes(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) yield break;
            string current = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            yield return current;

            string leaf = Path.GetFileName(current);
            if (leaf.Equals("Strings", StringComparison.OrdinalIgnoreCase))
            {
                string? dataDir = Path.GetDirectoryName(current);
                if (!string.IsNullOrWhiteSpace(dataDir))
                {
                    yield return dataDir;
                    string? rootDir = Path.GetDirectoryName(dataDir);
                    if (!string.IsNullOrWhiteSpace(rootDir))
                        yield return rootDir;
                }
            }
            else if (leaf.Equals("Data", StringComparison.OrdinalIgnoreCase))
            {
                string? rootDir = Path.GetDirectoryName(current);
                if (!string.IsNullOrWhiteSpace(rootDir))
                    yield return rootDir;
            }
        }

        public static GamePlatform DetectPlatformFromGamePath(string? path, GamePlatform fallback)
        {
            return TryDetectPlatformFromGamePath(path) ?? fallback;
        }

        public static bool LooksLikePtsGamePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            return path.Contains("Playtest", StringComparison.OrdinalIgnoreCase)
                || path.Contains("Public Test", StringComparison.OrdinalIgnoreCase)
                || path.Contains("PTS", StringComparison.OrdinalIgnoreCase);
        }

        public static string GetDefaultStringsPathFromGamePath(string? gp)
        {
            if (string.IsNullOrWhiteSpace(gp)) return "";
            string trimmed = gp.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string dataPath = Path.GetFileName(trimmed).Equals("Data", StringComparison.OrdinalIgnoreCase)
                ? trimmed
                : Path.Combine(trimmed, "Data");
            return Path.Combine(dataPath, "Strings");
        }

        public static bool IsPathUnderFolder(string? filePath, string? folder)
        {
            if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(folder))
                return false;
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

        public string ResolveGamePathForPlatform(GamePlatform targetPlatform, bool targetPts, string? savedPath)
        {
            return ResolveGamePathForPlatform(
                targetPlatform,
                targetPts,
                savedPath,
                Directory.Exists,
                TryDetectInstalledSteamGamePath,
                GetDefaultSteamGamePath,
                TryDetectInstalledXboxGamePath,
                GetDefaultXboxGamePath,
                GetDefaultPtsGamePath);
        }

        public static string ResolveGamePathForPlatform(
            GamePlatform targetPlatform,
            bool targetPts,
            string? savedPath,
            Func<string, bool> directoryExists,
            Func<string> detectSteamInstalled,
            Func<string> defaultSteamPath,
            Func<string> detectXboxInstalled,
            Func<string> defaultXboxPath,
            Func<string> detectPtsPath,
            Func<string?, GamePlatform?>? detectPlatform = null)
        {
            string candidate = (savedPath ?? "").Trim();
            var platformDetector = detectPlatform ?? TryDetectPlatformFromGamePath;

            if (targetPlatform == GamePlatform.Steam && targetPts)
            {
                if (!string.IsNullOrEmpty(candidate) &&
                    platformDetector(candidate) != GamePlatform.Xbox &&
                    directoryExists(candidate))
                {
                    return candidate;
                }

                string detectedPts = detectPtsPath() ?? "";
                if (!string.IsNullOrEmpty(detectedPts))
                    return detectedPts;

                if (!string.IsNullOrEmpty(candidate) && platformDetector(candidate) != GamePlatform.Xbox)
                    return candidate;

                return "";
            }

            if (targetPlatform == GamePlatform.Steam)
            {
                bool invalidForSteamLive =
                    string.IsNullOrEmpty(candidate) ||
                    platformDetector(candidate) == GamePlatform.Xbox ||
                    LooksLikePtsGamePath(candidate);

                if (invalidForSteamLive)
                    return defaultSteamPath() ?? "";

                if (directoryExists(candidate))
                    return candidate;

                string detectedSteam = detectSteamInstalled() ?? "";
                return !string.IsNullOrEmpty(detectedSteam) ? detectedSteam : candidate;
            }

            bool invalidForXbox =
                string.IsNullOrEmpty(candidate) ||
                platformDetector(candidate) == GamePlatform.Steam;

            if (invalidForXbox)
                return defaultXboxPath() ?? "";

            if (directoryExists(candidate))
                return candidate;

            string detectedXbox = detectXboxInstalled() ?? "";
            return !string.IsNullOrEmpty(detectedXbox) ? detectedXbox : candidate;
        }

        public static string ResolveStringsPathForPlatform(
            GamePlatform targetPlatform,
            bool targetPts,
            string? savedStringsPath,
            string? resolvedGamePath,
            Func<string, bool>? directoryExists = null,
            Func<string?, GamePlatform?>? detectPlatform = null,
            string? liveGamePath = null)
        {
            string candidate = (savedStringsPath ?? "").Trim();
            string gp = (resolvedGamePath ?? "").Trim();
            string fallback = GetDefaultStringsPathFromGamePath(gp);

            if (string.IsNullOrEmpty(candidate))
                return fallback;

            var platformDetector = detectPlatform ?? TryDetectPlatformFromGamePath;
            var detected = platformDetector(candidate);

            if (targetPlatform == GamePlatform.Steam && detected == GamePlatform.Xbox)
                return fallback;
            if (targetPlatform == GamePlatform.Xbox && detected == GamePlatform.Steam)
                return fallback;

            if (targetPlatform == GamePlatform.Steam && !targetPts && LooksLikePtsGamePath(candidate))
                return fallback;

            // Live's strings folder is never reused for PTS. Any other folder the player picked is kept.
            if (targetPlatform == GamePlatform.Steam && targetPts &&
                !LooksLikePtsGamePath(candidate) &&
                !string.IsNullOrEmpty(gp) &&
                !IsPathUnderFolder(candidate, gp) &&
                (string.IsNullOrWhiteSpace(liveGamePath) || IsPathUnderFolder(candidate, liveGamePath)))
            {
                return fallback;
            }

            var exists = directoryExists ?? Directory.Exists;
            if (!string.IsNullOrEmpty(gp) && !IsPathUnderFolder(candidate, gp) && !exists(candidate))
                return fallback;

            return candidate;
        }

        public bool IsXbox() => CurrentPlatform == GamePlatform.Xbox;
        public string GetPlatformName() => GetPlatformLabel();
        public string GetGameExeName() => GetExecutableName();

        public string GetIniPrefix()
        {
            return CurrentPlatform == GamePlatform.Xbox ? "Project76" : "Fallout76";
        }

        public string GetDefaultDocumentsPath()
        {
            string baseDocs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games");
            return Path.Combine(baseDocs, "Fallout 76");
        }

        public string GetDefaultLocalAppDataPath()
        {
            string baseLocal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(baseLocal, "Fallout76");
        }

        public string GetPlatformLabel()
        {
            return CurrentPlatform == GamePlatform.Steam ? "Steam" : "Xbox";
        }

        public string GetGameLabel()
        {
            if (CurrentPlatform == GamePlatform.Xbox) return "Xbox";
            return IsPts ? "Steam PTS" : "Steam";
        }

        public string GetExecutableName()
        {
            return CurrentPlatform == GamePlatform.Xbox ? "Project76_GamePass.exe" : "Fallout76.exe";
        }

        public string GetDefaultGamePath(Action<string>? promptCallback = null)
        {
            if (CurrentPlatform == GamePlatform.Steam)
            {
                return IsPts ? GetDefaultPtsGamePath() : GetDefaultSteamGamePath();
            }

            string detectedXbox = TryDetectInstalledXboxGamePath();
            if (!string.IsNullOrEmpty(detectedXbox))
                return detectedXbox;

            promptCallback?.Invoke("Please select Fallout 76 install folder.");
            return DefaultXboxFallbackPath;
        }

        public string GetDefaultSteamGamePath()
        {
            string detected = TryDetectInstalledSteamGamePath();
            if (!string.IsNullOrEmpty(detected))
                return detected;

            string? steamRoot = TryGetSteamInstallPath();
            if (!string.IsNullOrEmpty(steamRoot))
                return Path.Combine(steamRoot, "steamapps", "common", "Fallout76");

            return DefaultSteamFallbackPath;
        }

        public string TryDetectInstalledSteamGamePath()
        {
            string? fallbackExistingDir = null;
            try
            {
                foreach (string libraryPath in EnumerateSteamLibraryPaths())
                {
                    string? manifestInstallDir = ReadSteamAppInstallDir(libraryPath, SteamLiveAppId);
                    var dirNames = new List<string>();
                    if (!string.IsNullOrWhiteSpace(manifestInstallDir))
                        dirNames.Add(manifestInstallDir);
                    if (!dirNames.Exists(d => d.Equals("Fallout76", StringComparison.OrdinalIgnoreCase)))
                        dirNames.Add("Fallout76");

                    foreach (string dirName in dirNames)
                    {
                        string gamePath = Path.Combine(libraryPath, "steamapps", "common", dirName);
                        if (!Directory.Exists(gamePath)) continue;
                        if (File.Exists(Path.Combine(gamePath, "Fallout76.exe")))
                            return gamePath;
                        fallbackExistingDir ??= gamePath;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Steam path detection failed: {ex.Message}");
            }

            string driveFallback = FallbackPathSearch("Steam");
            if (!string.IsNullOrEmpty(driveFallback))
                return driveFallback;

            return fallbackExistingDir ?? "";
        }

        public string GetDefaultXboxGamePath()
        {
            string detected = TryDetectInstalledXboxGamePath();
            return !string.IsNullOrEmpty(detected) ? detected : DefaultXboxFallbackPath;
        }

        public string TryDetectInstalledXboxGamePath()
        {
            string? fallbackWithData = null;

            bool TryConsiderXboxCandidate(string? rawCandidate, out string matched)
            {
                matched = "";
                string? normalized = NormalizeXboxCandidatePath(rawCandidate);
                if (string.IsNullOrEmpty(normalized)) return false;

                if (TryInspectAccessibleXboxDir(normalized, out bool hasExe, out bool hasData))
                {
                    if (hasExe)
                    {
                        matched = normalized;
                        return true;
                    }
                    if (hasData && fallbackWithData == null)
                    {
                        fallbackWithData = normalized;
                    }
                }
                return false;
            }

            try
            {
                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                    string root = drive.RootDirectory.FullName;

                    string? gamingRootFolder = TryReadGamingRootFolder(root);
                    if (!string.IsNullOrWhiteSpace(gamingRootFolder))
                    {
                        string baseDir = Path.Combine(root, gamingRootFolder);
                        if (TryConsiderXboxCandidate(Path.Combine(baseDir, "Fallout 76", "Content"), out var hit)) return hit;
                        if (TryConsiderXboxCandidate(Path.Combine(baseDir, "Fallout 76"), out hit)) return hit;
                        if (TryConsiderXboxCandidate(Path.Combine(baseDir, "Fallout76", "Content"), out hit)) return hit;
                    }

                    if (TryConsiderXboxCandidate(Path.Combine(root, "XboxGames", "Fallout 76", "Content"), out var stdHit)) return stdHit;
                    if (TryConsiderXboxCandidate(Path.Combine(root, "XboxGames", "Fallout 76"), out stdHit)) return stdHit;
                    if (TryConsiderXboxCandidate(Path.Combine(root, "Program Files", "ModifiableWindowsApps", "Fallout 76"), out stdHit)) return stdHit;
                    if (TryConsiderXboxCandidate(Path.Combine(root, "ModifiableWindowsApps", "Fallout 76"), out stdHit)) return stdHit;
                }
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Xbox drive scan failed: {ex.Message}");
            }

            try
            {
                using var repoRoot = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\GamingServices\PackageRepository\Root");
                if (repoRoot != null)
                {
                    foreach (string groupName in repoRoot.GetSubKeyNames())
                    {
                        using var groupKey = repoRoot.OpenSubKey(groupName);
                        if (groupKey == null) continue;
                        foreach (string pkgKeyName in groupKey.GetSubKeyNames())
                        {
                            using var pkgKey = groupKey.OpenSubKey(pkgKeyName);
                            string? pkgName = pkgKey?.GetValue("Package")?.ToString();
                            if (pkgName == null || !pkgName.Contains("BethesdaSoftworks.Fallout76", StringComparison.OrdinalIgnoreCase))
                                continue;
                            string? rootVal = pkgKey?.GetValue("Root")?.ToString();
                            if (TryConsiderXboxCandidate(rootVal, out var hit))
                                return hit;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Xbox PackageRepository detection failed: {ex.Message}");
            }

            try
            {
                using var appModelPackages = Registry.CurrentUser.OpenSubKey(
                    @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
                if (appModelPackages != null)
                {
                    foreach (string subkeyName in appModelPackages.GetSubKeyNames())
                    {
                        if (!subkeyName.Contains("BethesdaSoftworks.Fallout76", StringComparison.OrdinalIgnoreCase))
                            continue;
                        using var subkey = appModelPackages.OpenSubKey(subkeyName);
                        string? pkgRoot = subkey?.GetValue("PackageRootFolder")?.ToString();
                        if (TryConsiderXboxCandidate(pkgRoot, out var hit))
                            return hit;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Xbox AppModel detection failed: {ex.Message}");
            }

            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\GamingServices\GameConfig");
                if (key != null)
                {
                    foreach (var subkeyName in key.GetSubKeyNames())
                    {
                        using var subkey = key.OpenSubKey(subkeyName);
                        if (subkey?.GetValue("PackageFullName")?.ToString()?.Contains("BethesdaSoftworks.Fallout76", StringComparison.OrdinalIgnoreCase) == true)
                        {
                            string? installPath = subkey.GetValue("InstallPath")?.ToString();
                            if (TryConsiderXboxCandidate(installPath, out var hit))
                                return hit;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Xbox GameConfig detection failed: {ex.Message}");
            }

            return fallbackWithData ?? "";
        }

        public static string? ParseGamingRootFolder(byte[]? bytes)
        {
            if (bytes == null || bytes.Length <= 8) return null;
            try
            {
                string decoded = Encoding.Unicode.GetString(bytes, 8, bytes.Length - 8);
                int nul = decoded.IndexOf('\0');
                if (nul >= 0) decoded = decoded[..nul];
                string trimmed = decoded.Trim().Trim('\\', '/');
                return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
            }
            catch
            {
                return null;
            }
        }

        private static string? TryReadGamingRootFolder(string driveRoot)
        {
            try
            {
                string gamingRootFile = Path.Combine(driveRoot, ".GamingRoot");
                if (!File.Exists(gamingRootFile)) return null;
                return ParseGamingRootFolder(File.ReadAllBytes(gamingRootFile));
            }
            catch
            {
                return null;
            }
        }

        private static string? NormalizeXboxCandidatePath(string? rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) return null;
            string cleaned = rawPath.Trim();
            if (cleaned.StartsWith(@"\\?\", StringComparison.Ordinal))
                cleaned = cleaned[4..];
            cleaned = cleaned.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(cleaned)) return null;

            try
            {
                string contentSubdir = Path.Combine(cleaned, "Content");
                if (!Path.GetFileName(cleaned).Equals("Content", StringComparison.OrdinalIgnoreCase) &&
                    Directory.Exists(contentSubdir))
                {
                    return contentSubdir;
                }
            }
            catch
            {
            }

            return cleaned;
        }

        private static bool TryInspectAccessibleXboxDir(string dir, out bool hasExe, out bool hasData)
        {
            hasExe = false;
            hasData = false;
            try
            {
                if (!Directory.Exists(dir)) return false;
                // WindowsApps folders can exist as restricted junctions; verify we can actually read inside.
                using var enumerator = Directory.EnumerateFileSystemEntries(dir).GetEnumerator();
                _ = enumerator.MoveNext();
                hasExe = File.Exists(Path.Combine(dir, "Project76_GamePass.exe"));
                hasData = Directory.Exists(Path.Combine(dir, "Data"));
                return hasExe || hasData;
            }
            catch
            {
                return false;
            }
        }

        public string GetDefaultPtsGamePath()
        {
            try
            {
                foreach (string libraryPath in EnumerateSteamLibraryPaths())
                {
                    string installDir = ReadSteamAppInstallDir(libraryPath, SteamPtsAppId) ?? DefaultPtsInstallDir;
                    string gamePath = Path.Combine(libraryPath, "steamapps", "common", installDir);
                    if (Directory.Exists(gamePath) && File.Exists(Path.Combine(gamePath, "Fallout76.exe")))
                        return gamePath;
                }
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"PTS path detection failed: {ex.Message}");
            }

            return FallbackPathSearch("PTS");
        }

        public bool IsPtsInstalled()
        {
            string path = GetDefaultPtsGamePath();
            return !string.IsNullOrEmpty(path) && Directory.Exists(path);
        }

        public int? GetPtsManifestState()
        {
            try
            {
                foreach (string libraryPath in EnumerateSteamLibraryPaths())
                {
                    string acfPath = Path.Combine(libraryPath, "steamapps", $"appmanifest_{SteamPtsAppId}.acf");
                    if (!File.Exists(acfPath)) continue;
                    string content = File.ReadAllText(acfPath);
                    var match = Regex.Match(content, @"\""StateFlags\""\s+\""(\d+)\""", RegexOptions.IgnoreCase);
                    if (match.Success && int.TryParse(match.Groups[1].Value, out int flags))
                        return flags;
                }
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"PTS manifest state read failed: {ex.Message}");
            }
            return null;
        }

        public static string? TryGetSteamInstallPath()
        {
            try
            {
                string? steamPath = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
                if (!string.IsNullOrEmpty(steamPath) && Directory.Exists(steamPath))
                    return steamPath;

                steamPath = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath", null) as string;
                if (!string.IsNullOrEmpty(steamPath) && Directory.Exists(steamPath))
                    return steamPath;

                steamPath = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                if (!string.IsNullOrEmpty(steamPath))
                {
                    steamPath = steamPath.Replace('/', '\\');
                    if (Directory.Exists(steamPath))
                        return steamPath;
                }
            }
            catch
            {
            }
            return null;
        }

        private IEnumerable<string> EnumerateSteamLibraryPaths()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? steamRoot = TryGetSteamInstallPath();
            if (string.IsNullOrEmpty(steamRoot))
                yield break;

            if (seen.Add(steamRoot))
                yield return steamRoot;

            string vdfPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdfPath))
                yield break;

            string vdfContent = File.ReadAllText(vdfPath);
            var matches = Regex.Matches(vdfContent, @"\""path\""\s+\""(.+?)\""", RegexOptions.IgnoreCase);
            foreach (Match match in matches)
            {
                string libraryPath = match.Groups[1].Value.Replace(@"\\", @"\");
                if (string.IsNullOrWhiteSpace(libraryPath)) continue;
                if (!Directory.Exists(libraryPath)) continue;
                if (seen.Add(libraryPath))
                    yield return libraryPath;
            }
        }

        private static string? ReadSteamAppInstallDir(string libraryPath, int appId)
        {
            try
            {
                string acfPath = Path.Combine(libraryPath, "steamapps", $"appmanifest_{appId}.acf");
                if (!File.Exists(acfPath)) return null;
                string content = File.ReadAllText(acfPath);
                var match = Regex.Match(content, @"\""installdir\""\s+\""(.+?)\""", RegexOptions.IgnoreCase);
                if (match.Success)
                    return match.Groups[1].Value;
            }
            catch
            {
            }
            return null;
        }

        private string FallbackPathSearch(string platform)
        {
            string? firstExistingDir = null;

            if (platform == "Steam")
            {
                string[] relativeCandidates =
                {
                    @"Program Files (x86)\Steam\steamapps\common\Fallout76",
                    @"Program Files\Steam\steamapps\common\Fallout76",
                    @"Steam\steamapps\common\Fallout76",
                    @"SteamLibrary\steamapps\common\Fallout76",
                    @"Games\Steam\steamapps\common\Fallout76",
                    @"Games\SteamLibrary\steamapps\common\Fallout76",
                };

                try
                {
                    foreach (DriveInfo drive in DriveInfo.GetDrives())
                    {
                        if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                        string root = drive.RootDirectory.FullName;
                        foreach (string rel in relativeCandidates)
                        {
                            string candidate = Path.Combine(root, rel);
                            if (!Directory.Exists(candidate)) continue;
                            if (File.Exists(Path.Combine(candidate, "Fallout76.exe")))
                                return candidate;
                            firstExistingDir ??= candidate;
                        }
                    }
                }
                catch
                {
                }
                return firstExistingDir ?? "";
            }

            if (platform == "PTS")
            {
                string[] relativeCandidates =
                {
                    @"Program Files (x86)\Steam\steamapps\common\Fallout 76 Playtest",
                    @"Program Files\Steam\steamapps\common\Fallout 76 Playtest",
                    @"Steam\steamapps\common\Fallout 76 Playtest",
                    @"SteamLibrary\steamapps\common\Fallout 76 Playtest",
                };

                try
                {
                    foreach (DriveInfo drive in DriveInfo.GetDrives())
                    {
                        if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                        string root = drive.RootDirectory.FullName;
                        foreach (string rel in relativeCandidates)
                        {
                            string candidate = Path.Combine(root, rel);
                            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "Fallout76.exe")))
                                return candidate;
                        }
                    }
                }
                catch
                {
                }
                return "";
            }

            try
            {
                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                    string candidate = Path.Combine(drive.RootDirectory.FullName, "XboxGames", "Fallout 76", "Content");
                    if (Directory.Exists(candidate)) return candidate;
                }
            }
            catch
            {
            }
            return "";
        }
    }
}
