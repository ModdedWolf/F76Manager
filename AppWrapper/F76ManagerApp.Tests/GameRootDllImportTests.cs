using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using F76ManagerApp.Managers;
using Xunit;

public class GameRootDllImportTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76M_GameRootDllTests_" + Guid.NewGuid().ToString("N"));

    public GameRootDllImportTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private string MakeTree(string name, params string[] entries)
    {
        string dir = Path.Combine(_root, name);
        foreach (var entry in entries)
        {
            string file = Path.Combine(dir, entry.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "x");
        }
        return dir;
    }

    private static List<(string AbsolutePath, string RelativePath)> Tree(params string[] rels) =>
        rels.Select(r => (AbsolutePath: "C:\\fake\\" + r.Replace('/', '\\'), RelativePath: r)).ToList();

    [Theory]
    [InlineData("XSFE.dll")]
    [InlineData("dxgi.dll")]
    public void Archive_with_a_single_dll_keeps_the_dll(string fileName)
    {
        string dir = MakeTree("single_" + Path.GetFileNameWithoutExtension(fileName), fileName);

        var files = ModManager.CollectNormalizedExtractedFiles(dir);

        Assert.Single(files);
        Assert.Equal(fileName, files[0].RelativePath);
    }

    [Fact]
    public void Wrapper_folder_is_still_stripped()
    {
        string dir = MakeTree("wrapped", "XSFE/XSFE.dll", "XSFE/XSFE.ini");

        var rels = ModManager.CollectNormalizedExtractedFiles(dir).Select(t => t.RelativePath).OrderBy(r => r).ToList();

        Assert.Equal(new[] { "XSFE.dll", "XSFE.ini" }, rels);
    }

    [Fact]
    public void Split_dll_only()
    {
        var split = ModManager.SplitGameRootFiles(Tree("XSFE.dll"));

        Assert.True(split.HasGameRootMod);
        Assert.Equal("XSFE.dll", split.PrimaryName);
        Assert.Empty(split.Companions);
        Assert.Empty(split.Rest);
    }

    [Fact]
    public void Split_dll_with_ini_keeps_ini_as_companion()
    {
        var split = ModManager.SplitGameRootFiles(Tree("XSFE.dll", "XSFE.ini"));

        Assert.Equal("XSFE.dll", split.PrimaryName);
        Assert.Equal(new[] { "XSFE.ini" }, split.Companions.Select(c => c.FileName));
        Assert.Empty(split.Rest);
    }

    [Fact]
    public void Split_pure_dll_archive_takes_every_root_config_and_skips_text()
    {
        var split = ModManager.SplitGameRootFiles(Tree("XSFE.dll", "settings.toml", "notes.txt"));

        Assert.Equal(new[] { "settings.toml" }, split.Companions.Select(c => c.FileName));
        Assert.Equal(new[] { "notes.txt" }, split.Skipped);
        Assert.Empty(split.Rest);
    }

    [Fact]
    public void Split_mixed_archive_only_takes_configs_named_after_a_dll()
    {
        var split = ModManager.SplitGameRootFiles(Tree("XSFE.dll", "XSFE.ini", "Other.ini", "MyMod.ba2"));

        Assert.Equal("XSFE.dll", split.PrimaryName);
        Assert.Equal(new[] { "XSFE.ini" }, split.Companions.Select(c => c.FileName));
        Assert.Equal(new[] { "MyMod.ba2", "Other.ini" }, split.Rest.Select(r => r.RelativePath).OrderBy(r => r));
    }

    [Fact]
    public void Split_keeps_injectors_as_separate_rows()
    {
        var split = ModManager.SplitGameRootFiles(Tree("dxgi.dll", "foo.dll"));

        Assert.Equal("foo.dll", split.PrimaryName);
        Assert.Equal(new[] { "dxgi.dll" }, split.ExtraInjectors.Select(c => c.FileName));
        Assert.Empty(split.Companions);
    }

    [Fact]
    public void Split_ignores_archives_without_root_dlls()
    {
        var split = ModManager.SplitGameRootFiles(Tree("MyMod.ba2", "MyMod.ini", "XSCAL/Plugins/x.dll"));

        Assert.False(split.HasGameRootMod);
        Assert.Equal(3, split.Rest.Count);
    }

    [Theory]
    [InlineData("GameRoot/XSFE.ini", false)]
    [InlineData("Disabled/GameRoot/XSFE.ini", false)]
    [InlineData("XSFE.ini", true)]
    public void Game_folder_configs_are_not_data_configs(string path, bool expected)
    {
        Assert.Equal(expected, ConfigFileMerger.IsRootLooseConfigPath(path));
    }

    [Theory]
    [InlineData("GameRoot/XSFE.dll", true)]
    [InlineData("Disabled/GameRoot/XSFE.dll", true)]
    [InlineData("GameRoot/dxgi.dll", true)]
    [InlineData("GameRoot/XSFE.ini", false)]
    [InlineData("XSFE.dll", false)]
    public void Game_root_mod_row_keys(string path, bool expected)
    {
        Assert.Equal(expected, ModManager.IsGameRootModListPath(path));
    }
}

[CollectionDefinition("AppPathsGlobalState", DisableParallelization = true)]
public class AppPathsGlobalStateCollection { }

/// <summary>
/// End-to-end import → list → toggle → delete of a game-folder DLL mod against a temporary game folder.
/// AppPaths is global state, so this runs on its own.
/// </summary>
[Collection("AppPathsGlobalState")]
public class GameRootDllModLifecycleTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76M_GameRootLifecycle_" + Guid.NewGuid().ToString("N"));
    private readonly string _gameDir;
    private readonly string _dataDir;
    private readonly string _savedGamePath;
    private readonly string _savedStringsPath;
    private readonly byte[]? _savedMetadata;
    private readonly string _metadataFile;
    private readonly List<string> _statusKeys = new();

    public GameRootDllModLifecycleTests()
    {
        _gameDir = Path.Combine(_root, "Fallout76");
        _dataDir = Path.Combine(_gameDir, "Data");
        Directory.CreateDirectory(Path.Combine(_dataDir, "Strings"));
        File.WriteAllBytes(Path.Combine(_gameDir, "Fallout76.exe"), Array.Empty<byte>());

        _savedGamePath = AppPaths.GamePath;
        _savedStringsPath = AppPaths.StringsPath;
        AppPaths.GamePath = _gameDir;
        AppPaths.StringsPath = Path.Combine(_dataDir, "Strings");
        AppPaths.SetPlatform(false, false);

        _metadataFile = AppPaths.ModsMetadataFile;
        _savedMetadata = File.Exists(_metadataFile) ? File.ReadAllBytes(_metadataFile) : null;
        if (File.Exists(_metadataFile)) File.Delete(_metadataFile);
    }

    public void Dispose()
    {
        AppPaths.GamePath = _savedGamePath;
        AppPaths.StringsPath = _savedStringsPath;
        try
        {
            if (_savedMetadata != null) File.WriteAllBytes(_metadataFile, _savedMetadata);
            else if (File.Exists(_metadataFile)) File.Delete(_metadataFile);
        }
        catch { }
        try { Directory.Delete(_root, true); } catch { }
    }

    private ModManager NewManager() => new ModManager(
        new GameConfigManager(),
        _ => { },
        (_, _) => { },
        (_, _, key, _) => { if (key != null) _statusKeys.Add(key); });

    private string MakeZip(string name, params (string Entry, string Content)[] entries)
    {
        string src = Path.Combine(_root, name + "_src");
        foreach (var (entry, content) in entries)
        {
            string file = Path.Combine(src, entry.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }
        string zip = Path.Combine(_root, name + ".zip");
        ZipFile.CreateFromDirectory(src, zip);
        return zip;
    }

    [Fact]
    public void Dll_and_ini_archive_installs_to_game_folder_and_toggles_and_deletes_as_one_mod()
    {
        string mod = "TestDllMod_" + Guid.NewGuid().ToString("N").Substring(0, 8);
        string dll = mod + ".dll";
        string ini = mod + ".ini";
        string zip = MakeZip(mod, (dll, "binary"), (ini, "[General]\nEnabled=1\n"));
        string disabledDir = Path.Combine(AppPaths.DisabledModsPath, "GameRoot");

        try
        {
            var mm = NewManager();
            var keys = mm.ImportFiles(new List<string> { zip });

            Assert.Contains($"GameRoot/{dll}", keys);
            Assert.True(File.Exists(Path.Combine(_gameDir, dll)));
            Assert.True(File.Exists(Path.Combine(_gameDir, ini)));
            Assert.False(File.Exists(Path.Combine(_dataDir, ini)));

            var row = Assert.Single(mm.GetModsList(), m => m.originalName.Contains(mod, StringComparison.OrdinalIgnoreCase));
            Assert.Equal($"GameRoot/{dll}", row.originalName);
            Assert.Equal("dll", row.type);

            Assert.True(mm.ToggleModEnabled($"GameRoot/{dll}", false, out var disableError), disableError);
            Assert.False(File.Exists(Path.Combine(_gameDir, dll)));
            Assert.False(File.Exists(Path.Combine(_gameDir, ini)));
            Assert.True(File.Exists(Path.Combine(disabledDir, dll)));
            Assert.True(File.Exists(Path.Combine(disabledDir, ini)));

            row = Assert.Single(mm.GetModsList(), m => m.originalName.Contains(mod, StringComparison.OrdinalIgnoreCase));
            Assert.Equal($"Disabled/GameRoot/{dll}", row.originalName);

            Assert.True(mm.ToggleModEnabled($"Disabled/GameRoot/{dll}", true, out var enableError), enableError);
            Assert.True(File.Exists(Path.Combine(_gameDir, dll)));
            Assert.True(File.Exists(Path.Combine(_gameDir, ini)));

            // A same-named Data config must survive deleting the DLL mod.
            File.WriteAllText(Path.Combine(_dataDir, ini), "[Data]\n");
            mm.DeleteMod($"GameRoot/{dll}");

            Assert.False(File.Exists(Path.Combine(_gameDir, dll)));
            Assert.False(File.Exists(Path.Combine(_gameDir, ini)));
            Assert.True(File.Exists(Path.Combine(_dataDir, ini)));
            Assert.DoesNotContain(mm.GetModsList(), m => m.originalName.Contains(mod + ".dll", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            foreach (var f in new[] { dll, ini })
            {
                try { File.Delete(Path.Combine(disabledDir, f)); } catch { }
            }
        }
    }

    [Fact]
    public void Dll_already_in_game_folder_and_not_managed_is_not_replaced()
    {
        string mod = "TestGameFile_" + Guid.NewGuid().ToString("N").Substring(0, 8);
        string dll = mod + ".dll";
        File.WriteAllText(Path.Combine(_gameDir, dll), "original");
        string zip = MakeZip(mod, (dll, "replacement"));

        var mm = NewManager();
        var keys = mm.ImportFiles(new List<string> { zip });

        Assert.DoesNotContain($"GameRoot/{dll}", keys);
        Assert.Equal("original", File.ReadAllText(Path.Combine(_gameDir, dll)));
        Assert.Contains("dll_conflicts_game_file", _statusKeys);
    }
}
