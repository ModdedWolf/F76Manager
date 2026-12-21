using System;
using System.Collections.Generic;
using System.IO;
using F76ManagerApp.Managers;
using F76ManagerApp.Managers.Esp;
using Xunit;

public class EspImportArchiveTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76M_EspImportTests_" + Guid.NewGuid().ToString("N"));

    public EspImportArchiveTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private string PackArchive(string name, params string[] entries)
    {
        string src = Path.Combine(_root, name + "_src");
        foreach (var entry in entries)
        {
            string file = Path.Combine(src, entry.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        }
        string ba2 = Path.Combine(_root, name + ".ba2");
        BA2Utility.Pack(src, ba2);
        return ba2;
    }

    [Fact]
    public void Only_archives_with_meshes_can_be_imported()
    {
        Assert.Equal(EspBuilder.ImportKindMeshes,
            EspBuilder.ClassifyImportArchive(new[] { "shadersfx/shaders012.fxp", "meshes/a/b.nif" }));
        Assert.Equal(EspBuilder.ImportKindUnsupported,
            EspBuilder.ClassifyImportArchive(new[] { @"ShadersFX\Shaders012.fxp", "interface/hud.swf" }));
        Assert.Equal(EspBuilder.ImportKindUnsupported, EspBuilder.ClassifyImportArchive(Array.Empty<string>()));
    }

    [Fact]
    public void Mesh_archive_selects_matching_catalog_entries()
    {
        string ba2 = PackArchive("mesh", "meshes/test/bobblehead.nif", "meshes/test/unknown.nif");
        var catalog = new EspCatalog
        {
            MeshUsers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["meshes/test/bobblehead.nif"] = new List<string> { "BOBBLE_1" }
            }
        };

        var result = EspBuilder.ImportBa2Selection(ba2, catalog);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(EspBuilder.ImportKindMeshes, result.ArchiveKind);
        Assert.Contains("BOBBLE_1", result.Warnings);
        Assert.Contains("meshes/test/unknown.nif", result.MissingMeshes);
    }

    [Theory]
    [InlineData("interface/hud.swf")]
    [InlineData("shadersfx/shaders012.fxp")]
    public void Archive_without_meshes_is_rejected_with_clear_error(string entry)
    {
        string ba2 = PackArchive("other", entry);

        var result = EspBuilder.ImportBa2Selection(ba2, new EspCatalog());

        Assert.False(result.Ok);
        Assert.Equal(EspBuilder.ImportKindUnsupported, result.ArchiveKind);
        Assert.Contains("no item meshes", result.Error);
    }
}
