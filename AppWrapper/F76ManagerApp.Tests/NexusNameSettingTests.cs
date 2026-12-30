using System;
using System.IO;
using System.Linq;
using F76ManagerApp.Managers;
using Xunit;

[Collection("Game paths")]
public class NexusNameSettingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76M_NexusNames_" + Guid.NewGuid().ToString("N"));
    private readonly string _oldGame = AppPaths.GamePath, _oldDocs = AppPaths.DocumentsPath, _oldLocal = AppPaths.LocalAppDataPath;
    private readonly string _file = AppPaths.LiveModsMetadataFile;
    private readonly byte[]? _oldMetadata;
    private readonly ModManager _mods;

    public NexusNameSettingTests()
    {
        AppPaths.SetPlatform(false);
        AppPaths.GamePath = Path.Combine(_root, "Game");
        AppPaths.DocumentsPath = Path.Combine(_root, "Docs");
        AppPaths.LocalAppDataPath = Path.Combine(_root, "Local");
        Directory.CreateDirectory(Path.Combine(AppPaths.GamePath, "Data"));
        Directory.CreateDirectory(AppPaths.DocumentsPath);
        _oldMetadata = File.Exists(_file) ? File.ReadAllBytes(_file) : null;
        if (_oldMetadata != null) File.Delete(_file);
        _mods = new ModManager(new GameConfigManager(_ => { }, (_, _) => { }), _ => { }, (_, _) => { });
    }

    public void Dispose()
    {
        if (_oldMetadata != null) File.WriteAllBytes(_file, _oldMetadata);
        else if (File.Exists(_file)) File.Delete(_file);
        AppPaths.GamePath = _oldGame;
        AppPaths.DocumentsPath = _oldDocs;
        AppPaths.LocalAppDataPath = _oldLocal;
        File.Delete(Path.Combine(AppPaths.LiveDisabledModsPath, "Glow_Red_v2.ba2"));
        Directory.Delete(_root, true);
    }

    private void Download(string file, string page = "Hand Damascus ESP", long mod = 4643)
    {
        File.WriteAllText(Path.Combine(AppPaths.GamePath, "Data", file), "BTDX");
        _mods.ApplyNexusLinkageToImportedKeys(new[] { file }, mod, 1, "1", null, page);
    }

    private string NameOf(string file) => _mods.LoadMetadataPublic()[file].Name;

    private void Use(bool pageNames)
    {
        _mods.UseNexusPageNames = pageNames;
        _mods.ApplyNexusNameSetting();
    }

    [Fact]
    public void NewDownloadsFollowTheSetting()
    {
        Download("HandDamascus_Gold.ba2");
        Assert.Equal("Hand Damascus ESP", NameOf("HandDamascus_Gold.ba2"));

        _mods.UseNexusPageNames = false;
        Download("HandDamascus_Red.ba2");
        Assert.Equal("HandDamascus_Red", NameOf("HandDamascus_Red.ba2"));
    }

    [Fact]
    public void SwitchingRenamesModsAlreadyInTheListAndBack()
    {
        Download("HandDamascus_Gold.ba2");
        var metadata = _mods.LoadMetadataPublic();
        metadata["HandDamascus_Gold.ba2"].NexusPageName = "";
        _mods.SaveMetadataPublic(metadata);

        Use(false);
        Assert.Equal("HandDamascus_Gold", NameOf("HandDamascus_Gold.ba2"));
        Assert.Contains(_mods.GetModsList(), m => m.name == "HandDamascus_Gold");
        Use(true);
        Assert.Equal("Hand Damascus ESP", NameOf("HandDamascus_Gold.ba2"));
        Assert.True(File.Exists(Path.Combine(AppPaths.GamePath, "Data", "HandDamascus_Gold.ba2")));
    }

    [Fact]
    public void NamesTypedByHandAreKept()
    {
        Download("HandDamascus_Gold.ba2");
        _mods.RenameMod("HandDamascus_Gold.ba2", "My Gold Hands", "");
        Use(false);
        Assert.Equal("My Gold Hands", NameOf("My Gold Hands.ba2"));
        Use(true);
        Assert.Equal("My Gold Hands", NameOf("My Gold Hands.ba2"));
    }

    [Fact]
    public void ModsThatAreNotArchivesKeepTheirPageName()
    {
        _mods.UseNexusPageNames = false;
        _mods.ApplyNexusLinkageToImportedKeys(new[] { "GameRoot/dxgi.dll" }, 4065, 1, "1", null, "ZFE");
        Assert.Equal("ZFE", NameOf("GameRoot/dxgi.dll"));
    }

    [Fact]
    public void AnUpdateShowsTheNewFileName()
    {
        _mods.UseNexusPageNames = false;
        Download("Glow_Red_v1.ba2", "Glow", 77);
        Download("Glow_Red_v2.ba2", "Glow", 77);
        _mods.ReplaceModAfterNexusUpdate("Glow_Red_v1.ba2", new[] { "Glow_Red_v2.ba2" });
        Assert.Equal("Glow_Red_v2", _mods.LoadMetadataPublic().Single(m => m.Key.Contains("v2")).Value.Name);
    }
}
