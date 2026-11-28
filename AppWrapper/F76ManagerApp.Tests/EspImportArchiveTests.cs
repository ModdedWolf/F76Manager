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
    public void Classify_prefers_meshes_and_detects_exact_shader_entry()
    {
        Assert.Equal(EspBuilder.ImportKindMeshes,
            EspBuilder.ClassifyImportArchive(new[] { EspBuilder.StealthShaderEntry, "meshes/a/b.nif" }));
        Assert.Equal(EspBuilder.ImportKindStealthShader,
            EspBuilder.ClassifyImportArchive(new[] { @"ShadersFX\Shaders012.fxp" }));
        Assert.Equal(EspBuilder.ImportKindUnsupported,
            EspBuilder.ClassifyImportArchive(new[] { "shadersfx/shaders011.fxp", "interface/hud.swf" }));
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

    [Fact]
    public void Shader_archive_is_classified_as_stealth_shader_without_item_selection()
    {
        string ba2 = PackArchive("shader", EspBuilder.StealthShaderEntry);

        var result = EspBuilder.ImportBa2Selection(ba2, new EspCatalog());

        Assert.True(result.Ok, result.Error);
        Assert.Equal(EspBuilder.ImportKindStealthShader, result.ArchiveKind);
        Assert.Empty(result.Warnings);
        Assert.Empty(result.MissingMeshes);
    }

    [Fact]
    public void Archive_without_meshes_or_shader_is_rejected_with_clear_error()
    {
        string ba2 = PackArchive("other", "interface/hud.swf");

        var result = EspBuilder.ImportBa2Selection(ba2, new EspCatalog());

        Assert.False(result.Ok);
        Assert.Equal(EspBuilder.ImportKindUnsupported, result.ArchiveKind);
        Assert.Contains("no item meshes", result.Error);
    }
}
