using System;
using System.IO;
using F76ManagerApp.Managers;
using Xunit;

[Collection("Game paths")]
public class ReplacedShadersTests : IDisposable
{
    private const string Archive = "SeventySix - Shaders.ba2";
    private const string Tag = "f76manager:stealth-shader";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76M_ReplacedShaders_" + Guid.NewGuid().ToString("N"));
    private readonly string _oldGame = AppPaths.GamePath;
    private readonly string _oldDocs = AppPaths.DocumentsPath;
    private readonly string _oldLocal = AppPaths.LocalAppDataPath;
    private readonly string _file = "ESP_Old_" + Guid.NewGuid().ToString("N")[..8] + ".ba2";
    private readonly ModManager _mods;

    private string Key => "Bundles/" + _file;
    private string Creation => Path.Combine(AppPaths.LiveBundlesPath, _file);
    private static string Live => Path.Combine(AppPaths.DataPath, Archive);
    private static string Backup => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Backups", "Vanilla", AppPaths.PlatformFolderName, Archive);

    public ReplacedShadersTests()
    {
        AppPaths.SetPlatform(false);
        AppPaths.GamePath = Path.Combine(_root, "Game");
        AppPaths.DocumentsPath = Path.Combine(_root, "Docs");
        AppPaths.LocalAppDataPath = Path.Combine(_root, "Local");
        Directory.CreateDirectory(AppPaths.DataPath);
        Directory.CreateDirectory(AppPaths.DocumentsPath);
        Directory.CreateDirectory(AppPaths.LiveBundlesPath);
        Directory.CreateDirectory(Path.GetDirectoryName(Backup)!);
        _mods = new ModManager(new GameConfigManager(_ => { }, (_, _) => { }), _ => { }, (_, _) => { });
        File.WriteAllText(Creation, "changed shaders");
        File.WriteAllText(Backup, "original shaders");
        _mods.UpdateModMetadata(Key, new ModManager.ModMetadata { Name = "Old", IsBundle = true, Files = new() { Key }, Details = Tag });
    }

    public void Dispose()
    {
        try { _mods.DeleteMod(Key); } catch { }
        foreach (var f in new[] { Creation, Backup }) if (File.Exists(f)) File.Delete(f);
        AppPaths.GamePath = _oldGame;
        AppPaths.DocumentsPath = _oldDocs;
        AppPaths.LocalAppDataPath = _oldLocal;
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public void Shaders_an_older_version_replaced_are_put_back_once()
    {
        File.WriteAllText(Live, "changed shaders");
        _mods.SyncArchiveListToCustomIni();
        Assert.Equal("original shaders", File.ReadAllText(Live));
        Assert.DoesNotContain(Tag, _mods.LoadMetadataPublic()[Key].Details);

        // Whatever is put there on purpose afterwards stays.
        File.WriteAllText(Live, "changed shaders");
        _mods.SyncArchiveListToCustomIni();
        Assert.Equal("changed shaders", File.ReadAllText(Live));
    }

    [Fact]
    public void Shaders_from_somewhere_else_are_left_alone()
    {
        File.WriteAllText(Live, "shaders of a newer game version");
        _mods.SyncArchiveListToCustomIni();
        Assert.Equal("shaders of a newer game version", File.ReadAllText(Live));
    }
}
