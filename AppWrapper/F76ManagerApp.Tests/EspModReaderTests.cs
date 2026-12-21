using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using F76ManagerApp.Managers;
using F76ManagerApp.Managers.Esp;
using Xunit;

/// <summary>Edit in ESP on mods made with other tools.</summary>
public class EspModReaderTests : IDisposable
{
    private const string BodyMaterial = "materials/setdressing/test.bgsm";
    private const string GlowMaterial = "materials/othertool/red.bgem";
    private const string ArrowMaterial = "materials/othertool/blue.bgem";
    private const string Mesh = "meshes/test/mask_go.nif";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76M_EspModReader_" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, byte[]> _materials = new(StringComparer.OrdinalIgnoreCase)
    {
        [GlowMaterial] = Bgem(0.5f, 0f, 0f),
        [ArrowMaterial] = Bgem(0f, 0f, 1f)
    };

    public EspModReaderTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        EspBuilder.MeshBytesForTests = null;
        EspBuilder.MaterialBytesForTests = null;
        try { Directory.Delete(_root, true); } catch { }
    }

    private static byte[] Bgem(float r, float g, float b) =>
        EspMaterialWriter.CreateMarkerBgem(new EspMaterialWriter.GlowOptions { R = r, G = g, B = b, ThroughWalls = true });

    private static byte[] Vanilla(string material = BodyMaterial) =>
        EspMarkerFactory.CreateLightingFixture(material.Replace('/', '\\'), "BSTriShape", skinRef: -1);

    private static byte[] Modded(bool spin = false)
    {
        var edited = EspNifWriter.ApplyItemGlow(
            Vanilla(), new Dictionary<string, string> { [BodyMaterial] = GlowMaterial }, "letter",
            markerMaterial: ArrowMaterial, markerText: "A", markerSpin: spin);
        Assert.Null(edited.Error);
        return edited.Bytes;
    }

    private byte[]? Material(string path) =>
        _materials.TryGetValue(path.Replace('\\', '/'), out var bytes) ? bytes : null;

    private static void AssertColor(float r, float g, float b, float ar, float ag, float ab)
    {
        Assert.Equal(r, ar, 2);
        Assert.Equal(g, ag, 2);
        Assert.Equal(b, ab, 2);
    }

    [Fact]
    public void Glow_and_marker_keep_their_own_colors()
    {
        var read = EspModReader.Read(Modded(), Vanilla(), Material);

        Assert.NotNull(read.Look);
        Assert.Equal("fill", read.Look!.Mode);
        AssertColor(0.5f, 0f, 0f, read.Look.R, read.Look.G, read.Look.B);
        Assert.Equal(EspModReader.Original, read.Look.Marker);
        Assert.False(read.Look.MarkerSpin);
        var shape = Assert.Single(Assert.Single(read.Markers!.Groups).Shapes);
        AssertColor(0f, 0f, 1f, shape.R, shape.G, shape.B);
        Assert.False(read.LostParts);
    }

    [Fact]
    public void Untouched_mesh_has_no_look()
    {
        var read = EspModReader.Read(Vanilla(), Vanilla(), Material);
        Assert.Null(read.Look);
        Assert.Null(read.Markers);
    }

    [Fact]
    public void Wrong_shader_sizes_in_the_header_still_open()
    {
        byte[] nif = Modded();
        Assert.True(EspNifWriter.TryOpen(nif, out var good));
        byte[] sizes = good.Blocks.SelectMany(b => BitConverter.GetBytes(b.Length)).ToArray();
        int at = nif.AsSpan().IndexOf(sizes);
        Assert.True(at > 0);
        for (int i = 0; i < good.Blocks.Count; i++)
        {
            if (good.TypeOf(i) is "BSLightingShaderProperty" or "BSEffectShaderProperty")
                BitConverter.TryWriteBytes(nif.AsSpan(at + i * 4, 4), 4000);
        }

        Assert.True(EspNifWriter.TryOpen(nif, out var opened));
        Assert.Equal(good.Blocks.Select(b => b.Length), opened.Blocks.Select(b => b.Length));
        Assert.Equal(EspModReader.Original, EspModReader.Read(nif, Vanilla(), Material).Look!.Marker);
    }

    [Fact]
    public void Colors_stored_in_the_mesh_can_be_read_and_changed()
    {
        const uint zTest = 1740048692, twoSided = 759557230;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(-1); w.Write(0); w.Write(-1); // name, extra data, controller
        w.Write(1u); w.Write(0u); w.Write(twoSided);
        w.Write(0f); w.Write(0f); w.Write(1f); w.Write(1f); // uv
        w.Write(0); w.Write(0); // no texture, clamp
        for (int i = 0; i < 5; i++) w.Write(1f); // falloff, refraction
        w.Write(44f); w.Write(22f); w.Write(0f); w.Write(0.75f); w.Write(1f); // color, scale
        w.Write(100f);
        byte[] block = ms.ToArray();

        Assert.True(EspNifWriter.TryReadInlineEffect(block, out var effect));
        Assert.False(effect.DepthTest);
        Assert.Equal(44f, effect.R);
        Assert.Equal(0.75f, effect.Alpha);

        byte[] changed = EspNifWriter.RetintInlineEffect(block, (0f, 0f, 1f), throughWalls: false);
        Assert.True(EspNifWriter.TryReadInlineEffect(changed, out effect));
        Assert.True(effect.DepthTest);
        AssertColor(0f, 0f, 44f, effect.R, effect.G, effect.B);
        Assert.Equal(block.Length + 4, changed.Length);
        Assert.Contains(zTest, Enumerable.Range(0, 2).Select(i => BitConverter.ToUInt32(changed, 20 + i * 4)));

        byte[] same = EspNifWriter.RetintInlineEffect(block, null, null);
        Assert.Equal(block, same);
    }

    [Fact]
    public void Imported_mod_builds_back_with_its_glow_and_marker()
    {
        string ba2 = PackMod(Modded(spin: true));
        var catalog = Catalog();

        var pick = Assert.Single(EspModReader.ReadArchive(
            ba2, BA2Utility.ListEntries(ba2).Entries.Select(e => e.Path).ToList(), catalog,
            _ => Vanilla(), _ => null));

        Assert.Equal("MASK", pick.EntryId);
        Assert.Equal(new[] { "go" }, pick.PartIds); // the other part is not in the BA2
        Assert.False(string.IsNullOrEmpty(pick.Look!.MarkerSource));
        Assert.True(pick.Look.OriginalMarker);
        Assert.True(pick.Look.MarkerSpin);

        // A group that turns the other way keeps doing so.
        var import = EspImportedMarkers.Load(pick.Look.MarkerSource)!;
        import.ForMesh(Mesh)!.Groups[0].SpinSeconds = -2.5f;
        pick.Look.MarkerSource = import.Save();

        var kept = Rebuild(catalog, pick, pick.Look);
        AssertColor(0.5f, 0f, 0f, kept.Look!.R, kept.Look.G, kept.Look.B);
        var before = import.ForMesh(Mesh)!.Groups[0];
        var after = Assert.Single(kept.Markers!.Groups);
        Assert.True(after.Spin);
        Assert.Equal(-2.5f, after.SpinSeconds, 2);
        for (int i = 0; i < before.Pose.Length; i++) Assert.Equal(before.Pose[i], after.Pose[i], 2);
        AssertColor(0f, 0f, 1f, after.Shapes[0].R, after.Shapes[0].G, after.Shapes[0].B);

        var look = pick.Look;
        (look.MarkerR, look.MarkerG, look.MarkerB) = (0f, 1f, 0f);
        look.MarkerGap += 10f;
        look.MarkerOffsetX = 5f;
        look.Mode = "none";
        var changed = Rebuild(catalog, pick, look);
        Assert.Equal("none", changed.Look!.Mode);
        after = Assert.Single(changed.Markers!.Groups);
        AssertColor(0f, 1f, 0f, after.Shapes[0].R, after.Shapes[0].G, after.Shapes[0].B);
        Assert.Equal(before.Pose[0] + 5f, after.Pose[0], 2);
        Assert.Equal(before.Pose[2] + 10f, after.Pose[2], 2);
    }

    private string PackMod(byte[] nif)
    {
        string src = Path.Combine(_root, "src");
        foreach (var (path, bytes) in _materials.Append(new(Mesh, nif)))
        {
            string file = Path.Combine(src, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
        }
        string ba2 = Path.Combine(_root, "OtherTool.ba2");
        BA2Utility.Pack(src, ba2);
        return ba2;
    }

    private static EspCatalog Catalog()
    {
        var entry = new EspEntry
        {
            Id = "MASK", EditorId = "MASK", Name = "Mask", Category = "armor",
            Parts =
            {
                new EspPart { Id = "go", Label = "Model", Mesh = Mesh },
                new EspPart { Id = "m", Label = "Male", Mesh = "meshes/test/mask_m.nif" }
            }
        };
        return new EspCatalog
        {
            Entries = { entry },
            MeshUsers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [Mesh] = new List<string> { entry.Id }
            }
        };
    }

    private EspModReader.MeshResult Rebuild(EspCatalog catalog, EspImportedPick pick, EspLook look)
    {
        EspBuilder.MeshBytesForTests = _ => Vanilla();
        EspBuilder.MaterialBytesForTests = _ => _materials[GlowMaterial];
        var built = EspBuilder.Build(catalog, new EspBuildRequest
        {
            Name = "ESP_ModReader_" + Guid.NewGuid().ToString("N"),
            Items = { new EspSelectionItem { EntryId = pick.EntryId, PartIds = pick.PartIds, Look = look } }
        });
        try
        {
            Assert.True(built.Ok, built.Error);
            var entries = BA2Utility.ListEntries(built.Ba2Path!).Entries.ToDictionary(e => e.Path.Replace('\\', '/'), e => e.Path, StringComparer.OrdinalIgnoreCase);
            byte[]? Get(string path) =>
                entries.TryGetValue(path.Replace('\\', '/'), out var real) &&
                BA2Utility.TryReadEntryBytes(built.Ba2Path!, real, out var bytes, allowUnlimited: true) ? bytes : null;
            byte[] nif = Get(Mesh)!;
            Assert.True(EspNifWriter.TryValidate(nif, out var err), err);
            Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(nif, out err), err);
            return EspModReader.Read(nif, Vanilla(), p => Get(p));
        }
        finally
        {
            if (built.Ba2Path != null) File.Delete(built.Ba2Path);
        }
    }
}
