using System;
using System.IO;
using System.Linq;
using F76ManagerApp.Managers;
using Xunit;

[Collection("Game paths")]
public class CreationFolderRefreshTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76M_CreationRefresh_" + Guid.NewGuid().ToString("N"));
    private readonly string _oldGame = AppPaths.GamePath;
    private readonly string _oldDocs = AppPaths.DocumentsPath;
    private readonly string _oldLocal = AppPaths.LocalAppDataPath;
    private readonly byte[]? _oldMetadata;
    private readonly string _file = $"DroppedIn_{Guid.NewGuid():N}.ba2";
    private readonly ModManager _mods;

    public CreationFolderRefreshTests()
    {
        AppPaths.SetPlatform(false);
        AppPaths.GamePath = Path.Combine(_root, "Game");
        AppPaths.DocumentsPath = Path.Combine(_root, "Docs");
        AppPaths.LocalAppDataPath = Path.Combine(_root, "Local");
        Directory.CreateDirectory(AppPaths.DataPath);
        Directory.CreateDirectory(AppPaths.DocumentsPath);
        Directory.CreateDirectory(AppPaths.LiveBundlesPath);
        _oldMetadata = File.Exists(AppPaths.LiveModsMetadataFile) ? File.ReadAllBytes(AppPaths.LiveModsMetadataFile) : null;
        _mods = new ModManager(new GameConfigManager(_ => { }, (_, _) => { }), _ => { }, (_, _) => { });
    }

    private string Dropped => Path.Combine(AppPaths.LiveBundlesPath, _file);

    public void Dispose()
    {
        File.Delete(Dropped);
        if (_oldMetadata != null) File.WriteAllBytes(AppPaths.LiveModsMetadataFile, _oldMetadata);
        else File.Delete(AppPaths.LiveModsMetadataFile);
        AppPaths.GamePath = _oldGame;
        AppPaths.DocumentsPath = _oldDocs;
        AppPaths.LocalAppDataPath = _oldLocal;
        try { Directory.Delete(_root, true); } catch { }
    }

    private bool Listed() => _mods.GetModsList().Any(m => m.originalName == $"Bundles/{_file}" && m.isBundle);

    [Fact]
    public void A_file_dropped_into_the_folder_is_noticed_and_listed_switched_off()
    {
        Assert.Null(_mods.ListedCreationFiles);
        Assert.False(Listed());
        Assert.Equal(_mods.ListedCreationFiles, ModManager.CurrentCreationFiles());

        File.WriteAllText(Dropped, "BTDX");
        Assert.False(Listed()); // the cached list is still the old one
        Assert.NotEqual(_mods.ListedCreationFiles, ModManager.CurrentCreationFiles());

        _mods.InvalidateModsListCache();
        var item = Assert.Single(_mods.GetModsList(), m => m.originalName == $"Bundles/{_file}");
        Assert.True(item.isBundle);
        Assert.Equal("disabled", item.status);
        Assert.Equal(_mods.ListedCreationFiles, ModManager.CurrentCreationFiles());
    }

    [Fact]
    public void A_file_removed_from_the_folder_is_noticed_and_dropped_from_the_list()
    {
        File.WriteAllText(Dropped, "BTDX");
        Assert.True(Listed());

        File.Delete(Dropped);
        Assert.NotEqual(_mods.ListedCreationFiles, ModManager.CurrentCreationFiles());
        _mods.InvalidateModsListCache();
        Assert.False(Listed());
        Assert.Equal(_mods.ListedCreationFiles, ModManager.CurrentCreationFiles());
    }
}
