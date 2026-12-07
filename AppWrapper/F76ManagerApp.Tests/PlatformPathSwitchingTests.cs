using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using F76ManagerApp.Managers;
using Xunit;

public class PlatformPathSwitchingTests
{
    [Fact]
    public void TryDetectPlatformFromGamePath_identifies_path_markers()
    {
        Assert.Equal(GamePlatform.Steam, PlatformManager.TryDetectPlatformFromGamePath(@"D:\Steam\steamapps\common\Fallout76"));
        Assert.Equal(GamePlatform.Steam, PlatformManager.TryDetectPlatformFromGamePath(@"E:\Games\steamapps\common\Fallout76\Data\Strings"));
        Assert.Equal(GamePlatform.Xbox, PlatformManager.TryDetectPlatformFromGamePath(@"D:\XboxGames\Fallout 76\Content"));
        Assert.Equal(GamePlatform.Xbox, PlatformManager.TryDetectPlatformFromGamePath(@"C:\XboxGames\Fallout 76\Content\Data\Strings"));
        Assert.Equal(GamePlatform.Xbox, PlatformManager.TryDetectPlatformFromGamePath(@"C:\Program Files\ModifiableWindowsApps\Fallout 76"));
        Assert.Null(PlatformManager.TryDetectPlatformFromGamePath(@"Z:\CustomFolder\F76"));
    }

    [Fact]
    public void TryDetectPlatformFromGamePath_detects_executables_from_root_data_and_strings()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "f76m-plat-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            string customSteam = Path.Combine(tempRoot, "CustomA");
            string customSteamStrings = Path.Combine(customSteam, "Data", "Strings");
            Directory.CreateDirectory(customSteamStrings);
            File.WriteAllBytes(Path.Combine(customSteam, "Fallout76.exe"), Array.Empty<byte>());

            string customXbox = Path.Combine(tempRoot, "CustomB");
            string customXboxStrings = Path.Combine(customXbox, "Data", "Strings");
            Directory.CreateDirectory(customXboxStrings);
            File.WriteAllBytes(Path.Combine(customXbox, "Project76_GamePass.exe"), Array.Empty<byte>());

            Assert.Equal(GamePlatform.Steam, PlatformManager.TryDetectPlatformFromGamePath(customSteam));
            Assert.Equal(GamePlatform.Steam, PlatformManager.TryDetectPlatformFromGamePath(Path.Combine(customSteam, "Data")));
            Assert.Equal(GamePlatform.Steam, PlatformManager.TryDetectPlatformFromGamePath(customSteamStrings));

            Assert.Equal(GamePlatform.Xbox, PlatformManager.TryDetectPlatformFromGamePath(customXbox));
            Assert.Equal(GamePlatform.Xbox, PlatformManager.TryDetectPlatformFromGamePath(Path.Combine(customXbox, "Data")));
            Assert.Equal(GamePlatform.Xbox, PlatformManager.TryDetectPlatformFromGamePath(customXboxStrings));
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    [Fact]
    public void Switching_to_steam_replaces_empty_xbox_pts_or_stale_paths_with_steam_install_dir()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"D:\Steam\steamapps\common\Fallout76"
        };

        string ResolveSteam(string? saved) => PlatformManager.ResolveGamePathForPlatform(
            GamePlatform.Steam,
            targetPts: false,
            savedPath: saved,
            directoryExists: existing.Contains,
            detectSteamInstalled: () => @"D:\Steam\steamapps\common\Fallout76",
            defaultSteamPath: () => @"D:\Steam\steamapps\common\Fallout76",
            detectXboxInstalled: () => @"E:\XboxGames\Fallout 76\Content",
            defaultXboxPath: () => @"E:\XboxGames\Fallout 76\Content",
            detectPtsPath: () => @"D:\Steam\steamapps\common\Fallout 76 Playtest");

        Assert.Equal(@"D:\Steam\steamapps\common\Fallout76", ResolveSteam(""));
        Assert.Equal(@"D:\Steam\steamapps\common\Fallout76", ResolveSteam(@"C:\XboxGames\Fallout 76\Content"));
        Assert.Equal(@"D:\Steam\steamapps\common\Fallout76", ResolveSteam(@"D:\Steam\steamapps\common\Fallout 76 Playtest"));
        Assert.Equal(@"D:\Steam\steamapps\common\Fallout76", ResolveSteam(@"C:\Program Files (x86)\Steam\steamapps\common\Fallout76"));
    }

    [Fact]
    public void Switching_to_xbox_replaces_empty_steam_or_stale_default_c_drive_path_with_detected_xbox_dir()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"E:\XboxGames\Fallout 76\Content"
        };

        string ResolveXbox(string? saved) => PlatformManager.ResolveGamePathForPlatform(
            GamePlatform.Xbox,
            targetPts: false,
            savedPath: saved,
            directoryExists: existing.Contains,
            detectSteamInstalled: () => @"D:\Steam\steamapps\common\Fallout76",
            defaultSteamPath: () => @"D:\Steam\steamapps\common\Fallout76",
            detectXboxInstalled: () => @"E:\XboxGames\Fallout 76\Content",
            defaultXboxPath: () => @"E:\XboxGames\Fallout 76\Content",
            detectPtsPath: () => "");

        Assert.Equal(@"E:\XboxGames\Fallout 76\Content", ResolveXbox(""));
        Assert.Equal(@"E:\XboxGames\Fallout 76\Content", ResolveXbox(@"D:\Steam\steamapps\common\Fallout76"));
        // Stale C:\XboxGames default from older settings should heal to the detected E:\ install.
        Assert.Equal(@"E:\XboxGames\Fallout 76\Content", ResolveXbox(@"C:\XboxGames\Fallout 76\Content"));
    }

    [Fact]
    public void Switching_preserves_existing_custom_install_directory_for_target_platform()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"F:\MyCustomSteamF76",
            @"G:\MyCustomXboxF76"
        };

        string resolvedSteam = PlatformManager.ResolveGamePathForPlatform(
            GamePlatform.Steam,
            targetPts: false,
            savedPath: @"F:\MyCustomSteamF76",
            directoryExists: existing.Contains,
            detectSteamInstalled: () => @"D:\Steam\steamapps\common\Fallout76",
            defaultSteamPath: () => @"D:\Steam\steamapps\common\Fallout76",
            detectXboxInstalled: () => @"E:\XboxGames\Fallout 76\Content",
            defaultXboxPath: () => @"E:\XboxGames\Fallout 76\Content",
            detectPtsPath: () => "",
            detectPlatform: _ => null);

        string resolvedXbox = PlatformManager.ResolveGamePathForPlatform(
            GamePlatform.Xbox,
            targetPts: false,
            savedPath: @"G:\MyCustomXboxF76",
            directoryExists: existing.Contains,
            detectSteamInstalled: () => @"D:\Steam\steamapps\common\Fallout76",
            defaultSteamPath: () => @"D:\Steam\steamapps\common\Fallout76",
            detectXboxInstalled: () => @"E:\XboxGames\Fallout 76\Content",
            defaultXboxPath: () => @"E:\XboxGames\Fallout 76\Content",
            detectPtsPath: () => "",
            detectPlatform: _ => null);

        Assert.Equal(@"F:\MyCustomSteamF76", resolvedSteam);
        Assert.Equal(@"G:\MyCustomXboxF76", resolvedXbox);
    }

    [Fact]
    public void ResolveStringsPathForPlatform_replaces_other_platform_and_stale_strings_paths()
    {
        Assert.Equal(
            @"D:\Steam\steamapps\common\Fallout76\Data\Strings",
            PlatformManager.ResolveStringsPathForPlatform(
                GamePlatform.Steam,
                targetPts: false,
                savedStringsPath: @"C:\XboxGames\Fallout 76\Content\Data\Strings",
                resolvedGamePath: @"D:\Steam\steamapps\common\Fallout76",
                directoryExists: _ => false));

        Assert.Equal(
            @"E:\XboxGames\Fallout 76\Content\Data\Strings",
            PlatformManager.ResolveStringsPathForPlatform(
                GamePlatform.Xbox,
                targetPts: false,
                savedStringsPath: @"D:\Steam\steamapps\common\Fallout76\Data\Strings",
                resolvedGamePath: @"E:\XboxGames\Fallout 76\Content",
                directoryExists: _ => false));

        Assert.Equal(
            @"D:\Steam\steamapps\common\Fallout76\Data\Strings",
            PlatformManager.ResolveStringsPathForPlatform(
                GamePlatform.Steam,
                targetPts: false,
                savedStringsPath: @"D:\Steam\steamapps\common\Fallout 76 Playtest\Data\Strings",
                resolvedGamePath: @"D:\Steam\steamapps\common\Fallout76",
                directoryExists: _ => true));
    }

    [Fact]
    public void ParseGamingRootFolder_reads_rgbx_utf16_folder_name()
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.ASCII.GetBytes("RGBX"));
        bytes.AddRange(new byte[] { 0x01, 0x00, 0x00, 0x00 });
        bytes.AddRange(Encoding.Unicode.GetBytes("MyXboxGames\0\0"));

        Assert.Equal("MyXboxGames", PlatformManager.ParseGamingRootFolder(bytes.ToArray()));
        Assert.Null(PlatformManager.ParseGamingRootFolder(new byte[] { 1, 2, 3, 4 }));
    }
}
