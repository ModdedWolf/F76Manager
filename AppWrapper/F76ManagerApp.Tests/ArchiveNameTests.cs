using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using F76ManagerApp.Managers;
using Xunit;

// Runs on its own: it points the shared game paths at a temporary folder.
[CollectionDefinition("Game paths", DisableParallelization = true)]
public class GamePathsCollection { }

[Collection("Game paths")]
public class ArchiveNameTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76M_ArchiveNames_" + Guid.NewGuid().ToString("N"));
    private readonly string _oldGame = AppPaths.GamePath;
    private readonly string _oldDocs = AppPaths.DocumentsPath;
    private readonly string _oldLocal = AppPaths.LocalAppDataPath;
    private readonly string _metadataFile = AppPaths.LiveModsMetadataFile;
    private readonly byte[]? _oldMetadata;
    private readonly List<string> _createdElsewhere = new();
    private readonly List<(string Level, string Text)> _status = new();
    private readonly ModManager _mods;

    public ArchiveNameTests()
    {
        AppPaths.SetPlatform(false);
        AppPaths.GamePath = Path.Combine(_root, "Game");
        AppPaths.DocumentsPath = Path.Combine(_root, "Docs");
        AppPaths.LocalAppDataPath = Path.Combine(_root, "Local");
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(AppPaths.DocumentsPath);
        _oldMetadata = File.Exists(_metadataFile) ? File.ReadAllBytes(_metadataFile) : null;
        if (_oldMetadata != null) File.Delete(_metadataFile);
        _mods = new ModManager(new GameConfigManager(_ => { }, (_, _) => { }), _ => { }, (l, t) => _status.Add((l, t)));
    }

    public void Dispose()
    {
        foreach (var file in _createdElsewhere) File.Delete(file);
        if (_oldMetadata != null) File.WriteAllBytes(_metadataFile, _oldMetadata);
        else if (File.Exists(_metadataFile)) File.Delete(_metadataFile);
        AppPaths.GamePath = _oldGame;
        AppPaths.DocumentsPath = _oldDocs;
        AppPaths.LocalAppDataPath = _oldLocal;
        try { Directory.Delete(_root, true); } catch { }
    }

    private static string Data => Path.Combine(AppPaths.GamePath, "Data");

    private string Put(string name, string content = "BTDX")
    {
        string path = Path.Combine(Data, name);
        File.WriteAllText(path, content);
        return path;
    }

    private string PutIn(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "BTDX");
        _createdElsewhere.Add(path);
        _createdElsewhere.Add(Path.Combine(folder, ArchiveNaming.ToSafeFileName(name)));
        return path;
    }

    private string[] DataFiles() => Directory.GetFiles(Data, "*.ba2").Select(f => Path.GetFileName(f)!).OrderBy(f => f, StringComparer.Ordinal).ToArray();

    private ModManager.ModListItem Single() => Assert.Single(_mods.GetModsList(), m => m.type == "ba2" && !m.isBundle);

    private static string ArchiveLine() =>
        File.ReadAllLines(AppPaths.CustomIniPath).Single(l => l.StartsWith("sResourceArchive2List", StringComparison.OrdinalIgnoreCase));

    [Theory]
    [InlineData("label")]
    [InlineData("Better Inventory - Textures")]
    [InlineData("Bob's Mod (v1.2) [HD]")]
    public void Names_the_game_can_load_are_left_alone(string name) =>
        Assert.Equal(name, ArchiveNaming.ToSafeBaseName(name));

    [Theory]
    [InlineData("标签")]
    [InlineData("Метка")]
    [InlineData("ラベル")]
    [InlineData("레이블")]
    [InlineData("Rüstung")]
    [InlineData("Zażółć gęślą")]
    [InlineData("／：？＊")]
    [InlineData("模组, v2")]
    public void Other_names_become_plain_and_stay_the_same_each_time(string name)
    {
        string safe = ArchiveNaming.ToSafeBaseName(name);

        Assert.Matches(@"^[A-Za-z0-9][A-Za-z0-9 _.()\-]*$", safe);
        Assert.Equal(safe, ArchiveNaming.ToSafeBaseName(name));
        Assert.Equal(safe + " - Textures", ArchiveNaming.ToSafeBaseName(name + " - Textures"));
    }

    [Fact]
    public void Different_names_do_not_collide()
    {
        var names = new[] { "标签", "标牌", "Rüstung", "Rustung", "武器 HD", "护甲 HD" };
        Assert.Equal(names.Length, names.Select(n => ArchiveNaming.ToSafeBaseName(n)).Distinct().Count());
    }

    [Theory]
    [InlineData("标签")]
    [InlineData("标签.ba2")]
    [InlineData("Rüstung.ba2")]
    public void Renaming_to_another_language_keeps_the_mod_loading(string typed)
    {
        Put("label.ba2");
        _mods.GetModsList();

        _mods.RenameMod("label.ba2", typed, "my notes");

        Assert.Equal(new[] { "label.ba2" }, DataFiles());
        var mod = Single();
        Assert.Equal(typed.Replace(".ba2", ""), mod.name);
        Assert.Equal("my notes", mod.details);
        Assert.Equal("enabled", mod.status);
        _mods.SyncArchiveListToCustomIni();
        Assert.Equal("sResourceArchive2List=label.ba2", ArchiveLine().Replace(" ", ""));
        Assert.DoesNotContain(_status, s => s.Level == "error");
    }

    [Fact]
    public void Renaming_back_to_the_file_name_works()
    {
        Put("label.ba2");
        _mods.GetModsList();
        _mods.RenameMod("label.ba2", "标签.ba2");

        _mods.RenameMod("label.ba2", "label.ba2");

        Assert.Equal("label", Single().name);
        Assert.DoesNotContain(_status, s => s.Level == "error");
    }

    [Fact]
    public void Plain_rename_still_renames_the_file_and_never_drops_the_extension()
    {
        Put("label.ba2");
        _mods.GetModsList();

        _mods.RenameMod("label.ba2", "Better Labels v1.5");

        Assert.Equal(new[] { "Better Labels v1.5.ba2" }, DataFiles());
        Assert.Equal("Better Labels v1.5.ba2", _mods.LastRenameTo);
    }

    [Fact]
    public void Disabled_mod_can_be_renamed_and_turned_back_on()
    {
        Put("label_off_test.ba2");
        _mods.GetModsList();
        Assert.True(_mods.ToggleModEnabled("label_off_test.ba2", false, out _));
        _createdElsewhere.Add(Path.Combine(AppPaths.DisabledModsPath, "label_off_test.ba2"));
        string key = _mods.GetModsList().Single(m => m.originalName.EndsWith("label_off_test.ba2")).originalName;

        _mods.RenameMod(key, "标签");
        Assert.True(_mods.ToggleModEnabled(key, true, out _));

        var mod = Single();
        Assert.Equal("标签", mod.name);
        Assert.Equal("enabled", mod.status);
        Assert.Equal(new[] { "label_off_test.ba2" }, DataFiles());
    }

    [Fact]
    public void Mods_already_renamed_by_an_older_version_are_repaired()
    {
        Put("标签.ba2", "main");
        Put("标签 - Textures.ba2", "textures");
        _mods.GetModsList();

        var renamed = _mods.RepairUnsafeArchiveNames();

        string safe = ArchiveNaming.ToSafeBaseName("标签");
        Assert.Equal("main", File.ReadAllText(Path.Combine(Data, safe + ".ba2")));
        Assert.Equal("textures", File.ReadAllText(Path.Combine(Data, safe + " - Textures.ba2")));
        Assert.Equal(2, DataFiles().Length);
        Assert.Contains(("标签.ba2", safe + ".ba2"), renamed);
        Assert.Equal(new[] { "标签", "标签 - Textures" }, _mods.GetModsList().Where(m => m.type == "ba2" && !m.isBundle).Select(m => m.name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.All(_mods.GetModsList().Where(m => m.type == "ba2" && !m.isBundle), m => Assert.Equal("enabled", m.status));
        Assert.True(ArchiveNaming.IsSafe(ArchiveLine()));
        Assert.Contains(safe + ".ba2", ArchiveLine());
        Assert.Empty(_mods.RepairUnsafeArchiveNames());
    }

    [Fact]
    public void Repair_covers_files_the_manager_has_never_seen_and_keeps_both_copies()
    {
        string safe = ArchiveNaming.ToSafeBaseName("标签");
        Put(safe + ".ba2", "old");
        Put("标签.ba2", "new");

        _mods.RepairUnsafeArchiveNames();

        Assert.Equal("old", File.ReadAllText(Path.Combine(Data, safe + ".ba2")));
        Assert.Equal("new", File.ReadAllText(Path.Combine(Data, safe + "_2.ba2")));
        Assert.Contains(_mods.GetModsList(), m => m.originalName == safe + "_2.ba2" && m.name == "标签");
    }

    [Fact]
    public void Repair_skips_a_file_in_use_and_finishes_next_time()
    {
        string path = Put("标签.ba2");
        _mods.GetModsList();
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Empty(_mods.RepairUnsafeArchiveNames());
        Assert.Equal(new[] { "标签.ba2" }, DataFiles());

        Assert.Single(_mods.RepairUnsafeArchiveNames());
        Assert.Equal("标签", Single().name);
    }

    [Fact]
    public void Repair_renames_creations_and_disabled_mods()
    {
        string unique = "标签" + Guid.NewGuid().ToString("N").Substring(0, 8);
        PutIn(AppPaths.LiveBundlesPath, unique + ".ba2");
        PutIn(AppPaths.DisabledModsPath, unique + "关.ba2");
        _mods.GetModsList();

        var renamed = _mods.RepairUnsafeArchiveNames();

        Assert.Contains(($"Bundles/{unique}.ba2", $"Bundles/{ArchiveNaming.ToSafeFileName(unique + ".ba2")}"), renamed);
        var creation = _mods.GetModsList().Single(m => m.name == unique);
        Assert.True(creation.isBundle);
        Assert.True(ArchiveNaming.IsSafe(creation.originalName));
        var disabled = _mods.GetModsList().Single(m => m.name == unique + "关");
        Assert.Equal("disabled", disabled.status);
        Assert.StartsWith("Disabled/", disabled.originalName);
        Assert.True(ArchiveNaming.IsSafe(disabled.originalName));
    }

    [Fact]
    public void Importing_a_mod_with_another_language_in_its_name_works()
    {
        string source = Path.Combine(_root, "Downloads", "标签.ba2");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        File.WriteAllText(source, "BTDX");

        _mods.ImportFiles(new List<string> { source });
        _mods.ImportFiles(new List<string> { source });

        string safe = ArchiveNaming.ToSafeFileName("标签.ba2");
        Assert.Equal(new[] { safe }, DataFiles());
        Assert.Equal("标签", Single().name);
        _mods.SyncArchiveListToCustomIni();
        Assert.Contains(safe, ArchiveLine());
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void Loose_mod_with_another_language_in_its_name_is_packed_under_a_plain_name()
    {
        string folder = Path.Combine(_root, "Downloads", "标签包");
        Directory.CreateDirectory(Path.Combine(folder, "meshes"));
        File.WriteAllBytes(Path.Combine(folder, "meshes", "a.nif"), Encoding.ASCII.GetBytes(new string('x', 200)));

        _mods.ImportFiles(new List<string> { folder });

        Assert.Equal(new[] { ArchiveNaming.ToSafeFileName("标签包.ba2") }, DataFiles());
        var mod = Assert.Single(_mods.GetModsList(), m => m.originalName.StartsWith("Loose/", StringComparison.Ordinal));
        Assert.Equal("标签包", mod.name);

        _mods.RenameMod(mod.originalName, "Loose/别名");

        Assert.Equal(new[] { ArchiveNaming.ToSafeFileName("别名.ba2") }, DataFiles());
        Assert.Equal("Loose/别名", _mods.LastRenameTo);
        Assert.Equal("别名", Assert.Single(_mods.GetModsList(), m => m.originalName.StartsWith("Loose/", StringComparison.Ordinal)).name);
    }

    [Fact]
    public void Creation_with_another_language_in_its_name_is_saved_and_renamed_safely()
    {
        string unique = "标签" + Guid.NewGuid().ToString("N").Substring(0, 8);
        string folder = Path.Combine(_root, "Source");
        Directory.CreateDirectory(Path.Combine(folder, "meshes"));
        File.WriteAllText(Path.Combine(folder, "meshes", "a.nif"), new string('x', 200));
        using var done = new System.Threading.ManualResetEventSlim();
        var errors = new List<string>();
        var bundles = new BundleManager(_ => { }, (_, _) => { }, _mods.UpdateModMetadata, _mods.ToggleMods,
            e => { errors.Add(e); done.Set(); }, _mods.ResolveArchiveOnDisk, _mods.ToActiveDataModKey, () => AppPaths.LiveBundlesPath);

        bundles.CreateBundle(unique, new List<string>(), new List<string> { folder }, "Default", "Auto", () => done.Set());
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)));
        Assert.Empty(errors);

        string safe = ArchiveNaming.ToSafeFileName(unique + ".ba2");
        _createdElsewhere.Add(Path.Combine(AppPaths.LiveBundlesPath, safe));
        string plain = "label_" + unique.Substring(2);
        _createdElsewhere.Add(Path.Combine(AppPaths.LiveBundlesPath, plain + ".ba2"));
        Assert.Equal($"Bundles/{safe}", _mods.GetModsList().Single(m => m.name == unique).originalName);

        _mods.RenameMod($"Bundles/{safe}", $"Bundles/{plain}");
        Assert.Equal($"Bundles/{plain}.ba2", _mods.GetModsList().Single(m => m.name == plain).originalName);

        _mods.RenameMod($"Bundles/{plain}.ba2", unique);
        var creation = _mods.GetModsList().Single(m => m.name == unique);
        Assert.Equal($"Bundles/{plain}.ba2", creation.originalName);
        Assert.True(creation.isBundle);
    }

    [Fact]
    public void Rebuilt_creation_of_the_same_size_replaces_the_copy_in_the_game_folder()
    {
        string name = "Rebuild_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".ba2";
        string source = PutIn(AppPaths.LiveBundlesPath, name);
        string copy = Path.Combine(Data, name);
        File.WriteAllText(source, "BTDX walls off");
        _mods.GetModsList();
        _mods.UpdateModMetadata("Bundles/" + name, new ModManager.ModMetadata { IsEnabled = true, IsBundle = true });
        _mods.RedeployDirect();
        Assert.Equal("BTDX walls off", File.ReadAllText(copy));

        File.WriteAllText(source, "BTDX walls on!");
        File.SetLastWriteTimeUtc(source, File.GetLastWriteTimeUtc(copy).AddMinutes(8));
        _mods.RedeployDirect();
        Assert.Equal("BTDX walls on!", File.ReadAllText(copy));

        // Nothing changed, so the copy is left alone.
        using (File.Open(copy, FileMode.Open, FileAccess.Read, FileShare.Read)) _mods.RedeployDirect();
        Assert.Equal("BTDX walls on!", File.ReadAllText(copy));
    }

    [Fact]
    public void Esp_archives_get_plain_names()
    {
        Assert.Equal("ESP_Outline.ba2", F76ManagerApp.Managers.Esp.EspBuilder.MakeEspFileName("Outline"));
        string name = F76ManagerApp.Managers.Esp.EspBuilder.MakeEspFileName("轮廓");
        Assert.StartsWith("ESP_", name);
        Assert.True(ArchiveNaming.IsSafe(name));
    }
}
