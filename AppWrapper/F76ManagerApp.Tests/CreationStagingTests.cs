using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using F76ManagerApp.Managers;
using Xunit;

[Collection("Game paths")]
public class CreationStagingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76M_CreationStage_" + Guid.NewGuid().ToString("N"));
    private readonly string _oldGame = AppPaths.GamePath;
    private readonly string _oldDocs = AppPaths.DocumentsPath;
    private readonly string _oldLocal = AppPaths.LocalAppDataPath;
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly List<string> _createdFiles = new();
    private readonly List<string> _createdKeys = new();
    private readonly List<string> _status = new();
    private readonly ModManager _mods;

    public CreationStagingTests()
    {
        AppPaths.SetPlatform(false);
        AppPaths.GamePath = Path.Combine(_root, "Game");
        AppPaths.DocumentsPath = Path.Combine(_root, "Docs");
        AppPaths.LocalAppDataPath = Path.Combine(_root, "Local");
        Directory.CreateDirectory(AppPaths.DataPath);
        Directory.CreateDirectory(AppPaths.DocumentsPath);
        Directory.CreateDirectory(AppPaths.LiveBundlesPath);
        _mods = new ModManager(new GameConfigManager(_ => { }, (_, _) => { }), _ => { }, (l, t) => _status.Add($"{l}: {t}"));
    }

    public void Dispose()
    {
        foreach (string key in _createdKeys)
            try { _mods.DeleteMod(key); } catch { }
        foreach (string path in _createdFiles)
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        AppPaths.GamePath = _oldGame;
        AppPaths.DocumentsPath = _oldDocs;
        AppPaths.LocalAppDataPath = _oldLocal;
        try { Directory.Delete(_root, true); } catch { }
    }

    private static byte[] FakeBa2(string seed)
    {
        var bytes = new byte[64];
        bytes[0] = (byte)'B'; bytes[1] = (byte)'T'; bytes[2] = (byte)'D'; bytes[3] = (byte)'X';
        var payload = System.Text.Encoding.ASCII.GetBytes(seed);
        Array.Copy(payload, 0, bytes, 8, Math.Min(payload.Length, bytes.Length - 8));
        return bytes;
    }

    [Fact]
    public void Rename_enabled_creation_stages_new_name_in_data_and_removes_old_copy()
    {
        string oldFile = $"DeathclawWalk_{_tag}.ba2";
        string newFile = $"Deathclaw_{_tag}.ba2";
        string oldKey = $"Bundles/{oldFile}";
        string newKey = $"Bundles/{newFile}";
        string oldBundle = Path.Combine(AppPaths.LiveBundlesPath, oldFile);
        string newBundle = Path.Combine(AppPaths.LiveBundlesPath, newFile);
        _createdFiles.AddRange(new[] { oldBundle, newBundle });
        _createdKeys.AddRange(new[] { oldKey, newKey });

        byte[] content = FakeBa2("walk-griddy");
        File.WriteAllBytes(oldBundle, content);
        _mods.UpdateModMetadata(oldKey, new ModManager.ModMetadata
        {
            Name = Path.GetFileNameWithoutExtension(oldFile),
            IsBundle = true,
            IsEnabled = false,
            Files = new List<string> { oldKey }
        });

        Assert.True(_mods.ToggleModEnabled(oldKey, true, out var toggleErr), toggleErr);
        string oldData = Path.Combine(AppPaths.DataPath, oldFile);
        Assert.True(File.Exists(oldData), "Enabling a creation should stage it into Data.");

        _mods.RenameMod(oldKey, Path.GetFileNameWithoutExtension(newFile));

        string newData = Path.Combine(AppPaths.DataPath, newFile);
        Assert.False(File.Exists(oldData), "Renaming a creation should remove the old staged copy from Data.");
        Assert.True(File.Exists(newData), "Renaming an enabled creation should stage the new filename into Data.");
        Assert.Equal(content, File.ReadAllBytes(newData));

        string ini = File.ReadAllText(AppPaths.CustomIniPath);
        Assert.Contains(newFile, ini, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(oldFile, ini, StringComparison.OrdinalIgnoreCase);
        Assert.True(_mods.GetDeploySyncStatus().InSync);
    }

    [Fact]
    public void Import_matching_shared_creation_keeps_bundles_prefix_and_stages_on_deploy()
    {
        string fileName = $"ImportCreation_{_tag}.ba2";
        string bundleKey = $"Bundles/{fileName}";
        string bundlePath = Path.Combine(AppPaths.LiveBundlesPath, fileName);
        string importSrc = Path.Combine(_root, fileName);
        _createdFiles.Add(bundlePath);
        _createdKeys.Add(bundleKey);

        File.WriteAllBytes(bundlePath, FakeBa2("old-version"));
        byte[] updated = FakeBa2("new-version");
        File.WriteAllBytes(importSrc, updated);

        _mods.ImportFiles(new List<string> { importSrc });

        var item = _mods.GetModsList().Single(m => string.Equals(m.originalName, bundleKey, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(bundleKey, item.files, StringComparer.OrdinalIgnoreCase);

        _mods.UpdateModOrder(new List<string> { bundleKey });

        string dataCopy = Path.Combine(AppPaths.DataPath, fileName);
        Assert.True(File.Exists(dataCopy), "Deploying an imported creation must stage it into Data.");
        Assert.Equal(updated, File.ReadAllBytes(dataCopy));
    }

    [Fact]
    public void Deploy_and_sync_heal_legacy_creation_with_bare_filename_in_files()
    {
        string fileName = $"BareFilesCreation_{_tag}.ba2";
        string bundleKey = $"Bundles/{fileName}";
        string bundlePath = Path.Combine(AppPaths.LiveBundlesPath, fileName);
        _createdFiles.Add(bundlePath);
        _createdKeys.Add(bundleKey);

        byte[] content = FakeBa2("bare-files-entry");
        File.WriteAllBytes(bundlePath, content);
        _mods.UpdateModMetadata(bundleKey, new ModManager.ModMetadata
        {
            Name = Path.GetFileNameWithoutExtension(fileName),
            IsBundle = true,
            IsEnabled = true,
            Files = new List<string> { fileName } // bare filename without "Bundles/" prefix
        });

        _mods.SyncArchiveListToCustomIni();

        string dataCopy = Path.Combine(AppPaths.DataPath, fileName);
        Assert.True(File.Exists(dataCopy), "Sync should stage enabled creation even if metadata Files omitted 'Bundles/'.");
        Assert.Equal(content, File.ReadAllBytes(dataCopy));

        File.Delete(dataCopy);
        Assert.False(_mods.GetDeploySyncStatus().InSync);

        _mods.UpdateModOrder(new List<string> { bundleKey });
        Assert.True(File.Exists(dataCopy), "Deploy should stage enabled creation even if metadata Files omitted 'Bundles/'.");
        Assert.True(_mods.GetDeploySyncStatus().InSync);
    }
}
