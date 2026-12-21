using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Forms;
using F76ManagerApp.Managers;
using Xunit;

namespace F76ManagerApp.Tests;

/// <summary>Settings → Installation Paths: the Live and PTS folders each keep their own value.</summary>
[Collection("Game paths")]
public class PtsFolderSettingsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76Branch_" + Guid.NewGuid().ToString("N"));
    private readonly string _oldGame = AppPaths.GamePath, _oldDocs = AppPaths.DocumentsPath, _oldLocal = AppPaths.LocalAppDataPath, _oldStrings = AppPaths.StringsPath;
    private readonly string? _oldSettings = File.Exists(AppPaths.SettingsFile) ? File.ReadAllText(AppPaths.SettingsFile) : null;
    private readonly PlatformManager _platform = new();
    private readonly Form1 _app;
    private readonly string _live, _pts;

    public PtsFolderSettingsTests()
    {
        _live = Install("Live", "Fallout76.exe");
        _pts = Install(Path.Combine("Odd Place", "Second Copy"), "Fallout76.exe");

        // The window itself is not opened; only its settings code runs.
        _app = (Form1)RuntimeHelpers.GetUninitializedObject(typeof(Form1));
        typeof(Form).GetConstructor(Type.EmptyTypes)!.Invoke(_app, null);
        foreach (var field in typeof(Form1).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
            if (field.FieldType == typeof(string)) field.SetValue(_app, "");
        Directory.CreateDirectory(AppPaths.SettingsFolder);
        var config = new GameConfigManager(_ => { }, (_, _) => { });
        Set("_platformManager", _platform);
        Set("_configManager", config);
        Set("_modManager", new ModManager(config, _ => { }, (_, _) => { }));
        Set("settingsFolderPath", AppPaths.SettingsFolder);
        Set("logFolderPath", _root);
        Set("documentsPath", Path.Combine(_root, "Docs"));
        Set("steamDocsPath", Path.Combine(_root, "Docs"));
        Set("localAppDataPath", Path.Combine(_root, "Local"));
        Set("steamLocalPath", Path.Combine(_root, "Local"));
        Directory.CreateDirectory(Path.Combine(_root, "Docs"));
        Directory.CreateDirectory(Path.Combine(_root, "Local"));
        Set("gamePath", _live);
        Set("steamGamePath", _live);
        Set("stringsPath", Strings(_live));
        Set("steamStringsPath", Strings(_live));
    }

    public void Dispose()
    {
        _app.Dispose();
        AppPaths.SetPlatform(false);
        AppPaths.GamePath = _oldGame;
        AppPaths.DocumentsPath = _oldDocs;
        AppPaths.LocalAppDataPath = _oldLocal;
        AppPaths.StringsPath = _oldStrings;
        if (_oldSettings != null) File.WriteAllText(AppPaths.SettingsFile, _oldSettings);
        else File.Delete(AppPaths.SettingsFile);
        try { Directory.Delete(_root, true); } catch { }
    }

    private string Install(string name, string exe)
    {
        string dir = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.Combine(dir, "Data", "Strings"));
        File.WriteAllText(Path.Combine(dir, exe), "");
        return dir;
    }

    private static string Strings(string game) => Path.Combine(game, "Data", "Strings");
    private static FieldInfo Field(string name) => typeof(Form1).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
    private void Set(string field, object value) => Field(field).SetValue(_app, value);
    private string Get(string field) => (string)Field(field).GetValue(_app)!;
    private object? Call(string method, params object?[] args) =>
        typeof(Form1).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_app, args);

    private (string Game, string Strings) Folders(bool pts) => ((string, string))Call("GetSteamBranchFolders", pts)!;
    private void Save(object edits) => Call("HandleSaveManagerSettings", JsonSerializer.SerializeToElement(edits));

    private static string Saved(string key)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(AppPaths.SettingsFile));
        return doc.RootElement.GetProperty(key).GetString()!;
    }

    private void SwitchTo(bool pts)
    {
        Call("PersistCurrentSteamBranchPaths");
        Call("ApplySteamBranchPaths", pts);
    }

    [Fact]
    public void A_pts_folder_in_an_odd_place_is_saved_and_used_after_switching()
    {
        Save(new { ptsGamePath = _pts });

        Assert.Equal((_pts, Strings(_pts)), Folders(pts: true));
        Assert.Equal((_live, Strings(_live)), (Get("gamePath"), Get("stringsPath")));
        Assert.Equal(_pts, Saved("ptsGamePath"));
        Assert.Equal(_live, Saved("gamePath"));
        Assert.False(_platform.IsPts);

        SwitchTo(pts: true);
        Assert.Equal((_pts, Strings(_pts)), (Get("gamePath"), Get("stringsPath")));
        Assert.Equal((_live, Strings(_live)), Folders(pts: false));

        SwitchTo(pts: false);
        Assert.Equal((_live, Strings(_live)), (Get("gamePath"), Get("stringsPath")));
        Assert.Equal((_pts, Strings(_pts)), Folders(pts: true));
    }

    [Fact]
    public void While_pts_is_active_each_field_changes_only_its_own_install()
    {
        Save(new { ptsGamePath = _pts });
        SwitchTo(pts: true);
        string newLive = Install("Live Moved", "Fallout76.exe"), newPts = Install("Third Copy", "Fallout76.exe");

        Save(new { gamePath = newLive });
        Assert.Equal((_pts, Strings(_pts)), (Get("gamePath"), Get("stringsPath")));
        Assert.Equal((newLive, Strings(newLive)), Folders(pts: false));

        Save(new { ptsGamePath = newPts });
        Assert.Equal((newPts, Strings(newPts)), (Get("gamePath"), Get("stringsPath")));
        Assert.Equal((newLive, Strings(newLive)), Folders(pts: false));
        Assert.True(_platform.IsPts);
    }

    [Fact]
    public void Saving_other_settings_leaves_both_folders_alone()
    {
        Save(new { ptsGamePath = _pts });
        Save(new { minimizeToTray = true });

        Assert.Equal((_pts, Strings(_pts)), Folders(pts: true));
        Assert.Equal((_live, Strings(_live)), Folders(pts: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_missing_or_xbox_folder_is_refused_for_pts(bool ptsActive)
    {
        Save(new { ptsGamePath = _pts });
        if (ptsActive) SwitchTo(pts: true);
        string xbox = Install("Xbox Copy", "Project76_GamePass.exe");

        Save(new { ptsGamePath = Path.Combine(_root, "Not There") });
        Assert.Equal(_pts, Folders(pts: true).Game);
        Save(new { ptsGamePath = xbox });

        Assert.Equal((_pts, Strings(_pts)), Folders(pts: true));
        Assert.Equal((_live, Strings(_live)), Folders(pts: false));
        Assert.Equal(GamePlatform.Steam, _platform.CurrentPlatform);
        Assert.Equal(ptsActive, _platform.IsPts);
    }

    [Fact]
    public void Clearing_the_pts_folder_goes_back_to_auto_detection()
    {
        Save(new { ptsGamePath = _pts });
        Save(new { ptsGamePath = "" });

        Assert.Equal("", Saved("ptsGamePath"));
        Assert.Equal(_platform.GetDefaultPtsGamePath(), Folders(pts: true).Game);
    }

    [Fact]
    public void A_separate_pts_strings_folder_is_kept_when_switching_and_when_the_game_folder_moves()
    {
        string custom = Path.Combine(_root, "My Text");
        Directory.CreateDirectory(custom);
        Save(new { ptsGamePath = _pts, ptsStringsPath = custom });
        Assert.Equal((_pts, custom), Folders(pts: true));

        SwitchTo(pts: true);
        Assert.Equal(custom, Get("stringsPath"));
        SwitchTo(pts: false);

        string moved = Install("Third Copy", "Fallout76.exe");
        Save(new { ptsGamePath = moved });
        Assert.Equal((moved, custom), Folders(pts: true));
    }

    [Fact]
    public void The_live_strings_folder_is_never_used_for_pts()
    {
        Set("ptsStringsPath", Strings(_live));
        Save(new { ptsGamePath = _pts });
        Assert.Equal(Strings(_pts), Folders(pts: true).Strings);
    }

    [Fact]
    public void A_pts_folder_can_be_set_while_xbox_is_active()
    {
        string xbox = Install("Xbox Copy", "Project76_GamePass.exe");
        _platform.SetPlatform(GamePlatform.Xbox);
        Set("gamePath", xbox);
        Set("xboxGamePath", xbox);
        Set("stringsPath", Strings(xbox));
        Set("xboxStringsPath", Strings(xbox));

        Save(new { ptsGamePath = _pts });

        Assert.Equal(GamePlatform.Xbox, _platform.CurrentPlatform);
        Assert.Equal(xbox, Get("gamePath"));
        Assert.Equal((_pts, Strings(_pts)), Folders(pts: true));
    }
}
