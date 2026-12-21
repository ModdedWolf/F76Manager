using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using F76ManagerApp.Managers;
using F76ManagerApp.Managers.Esp;
using Xunit;

/// <summary>Hologram look, modelled on the game's own hologram helmet.</summary>
public class EspHologramTests : IDisposable
{
    private const string Material = "materials/setdressing/test.bgsm";
    private const string GameHelmet = "meshes/atx/actors/powerarmor/commissionerchaos/atx_pa_commissionerchaos_helmet.nif";
    private const string Controller = "BSEffectShaderPropertyFloatController";

    private readonly string _work = Path.Combine(Path.GetTempPath(), "F76M_EspHologram_" + Guid.NewGuid().ToString("N"));

    public EspHologramTests() => Directory.CreateDirectory(_work);

    public void Dispose()
    {
        try { Directory.Delete(_work, true); } catch { }
    }

    private static EspLook Look(string marker = "none") => new()
    {
        Mode = "hologram", R = 0.1f, G = 0.6f, B = 0.9f, Alpha = 0.8f, Strength = 1.5f, ThroughWalls = false, Marker = marker
    };

    private EspMeshOutcome Build(string mesh, byte[] nif, EspLook look) =>
        EspBuilder.ProcessMesh(mesh, nif, look, _work, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    private byte[]? Written(string path)
    {
        string disk = Path.Combine(_work, path.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(disk) ? File.ReadAllBytes(disk) : null;
    }

    private static bool HasGame()
    {
        foreach (var root in new[] { @"D:\Steam\steamapps\common\Fallout76", @"C:\Program Files (x86)\Steam\steamapps\common\Fallout76" })
        {
            if (!File.Exists(Path.Combine(root, "Data", "SeventySix - Meshes.ba2"))) continue;
            AppPaths.GamePath = root;
            return true;
        }
        return false;
    }

    /// <summary>Controllers of the first shader that has any, in chain order.</summary>
    private static List<(int Variable, float Stop, byte[] Data)> Animations(byte[] bytes)
    {
        Assert.True(EspNifWriter.TryOpen(bytes, out var nif));
        int shader = Enumerable.Range(0, nif.Blocks.Count).First(i =>
            nif.TypeOf(i) == "BSEffectShaderProperty" && BitConverter.ToInt32(nif.Blocks[i], 8) >= 0);
        var found = new List<(int, float, byte[])>();
        for (int at = BitConverter.ToInt32(nif.Blocks[shader], 8); at >= 0;)
        {
            byte[] c = nif.Blocks[at];
            Assert.Equal(Controller, nif.TypeOf(at));
            Assert.Equal(34, c.Length);
            Assert.Equal(0x48, BitConverter.ToUInt16(c, 4));
            Assert.Equal(shader, BitConverter.ToInt32(c, 22));
            int interpolator = BitConverter.ToInt32(c, 26);
            Assert.Equal("NiFloatInterpolator", nif.TypeOf(interpolator));
            int data = BitConverter.ToInt32(nif.Blocks[interpolator], 4);
            Assert.Equal("NiFloatData", nif.TypeOf(data));
            found.Add((BitConverter.ToInt32(c, 30), BitConverter.ToSingle(c, 18), nif.Blocks[data]));
            at = BitConverter.ToInt32(c, 0);
        }
        return found;
    }

    private static float[] Floats(byte[] data) =>
        Enumerable.Range(0, data.Length / 4 - 2).Select(i => BitConverter.ToSingle(data, 8 + i * 4)).ToArray();

    [Theory]
    [InlineData("none")]
    [InlineData("arrow")]
    public void Hologram_is_built_and_opens_again_as_a_hologram(string marker)
    {
        byte[] vanilla = EspMarkerFactory.CreateLightingFixture(Material.Replace('/', '\\'), "BSTriShape", skinRef: -1);
        var outcome = Build("meshes/test/mask_go.nif", vanilla, Look(marker));

        Assert.True(outcome.Ok, outcome.SkipReason);
        Assert.False(outcome.FellBackTextures);
        Assert.Equal(new[] { 13, 11, 0 }, Animations(outcome.Bytes!).Select(a => a.Variable));

        byte[] bgem = Written(Assert.Single(EspNifWriter.ListMaterialPaths(outcome.Bytes!), p => p.Contains("h_")))!;
        Assert.True(EspMaterialWriter.TryReadBgemPaint(bgem, out var paint));
        Assert.True(EspMaterialWriter.IsHologramDiffuse(paint.Diffuse));
        Assert.True(paint.Falloff);
        Assert.True(paint.DepthTest);
        Assert.Equal(0.8f, paint.Alpha, 3);
        Assert.Equal(1.7f * 1.5f, paint.Scale, 3);

        var read = EspModReader.Read(outcome.Bytes!, vanilla, Written);
        Assert.Equal("hologram", read.Look!.Mode);
        Assert.Equal(1.5f, read.Look.Strength, 3);
        Assert.Equal(0.8f, read.Look.Alpha, 3);
        Assert.Equal(0.6f, read.Look.G, 2);
        Assert.False(read.Look.ThroughWalls);
    }

    [Theory]
    [InlineData("hologram", "none")]
    [InlineData("hologram", "arrow")]
    [InlineData("fill", "arrow")]
    public void Own_mod_is_read_back_even_when_the_game_mesh_is_missing(string mode, string marker)
    {
        byte[] vanilla = EspMarkerFactory.CreateLightingFixture(Material.Replace('/', '\\'), "BSTriShape", skinRef: -1);
        var look = Look(marker);
        look.Mode = mode;
        var outcome = Build("meshes/test/mask_go.nif", vanilla, look);

        var read = EspModReader.Read(outcome.Bytes!, null, Written);
        Assert.Equal(mode, read.Look!.Mode);
        Assert.Equal(marker == "none" ? "none" : EspModReader.Original, read.Look.Marker);
        Assert.Equal(1.5f, read.Look.Strength, 3);
        Assert.Equal(0.6f, read.Look.G, 2);
    }

    [Theory]
    [InlineData(0.1f, 0.1f)]
    [InlineData(0.5f, 0.5f)]
    [InlineData(1f, 1f)]
    [InlineData(2f, 2f)]
    [InlineData(50f, 2f)]
    [InlineData(0f, EspNifWriter.DefaultHologramSpeed)]
    public void Speed_stretches_every_animation_and_is_read_back(float picked, float used)
    {
        byte[] vanilla = EspMarkerFactory.CreateLightingFixture(Material.Replace('/', '\\'), "BSTriShape", skinRef: -1);
        var look = Look();
        look.HologramSpeed = picked;
        var outcome = Build("meshes/test/mask_go.nif", vanilla, look);

        var animations = Animations(outcome.Bytes!);
        Assert.Equal(new[] { 16f, 16f, 4f }, animations.Select(a => MathF.Round(a.Stop * 30f * used, 2)));
        foreach (var (_, stop, data) in animations)
        {
            // The last key has to land on the end of the loop, or the animation hitches.
            int keys = BitConverter.ToInt32(data, 0), size = (data.Length - 8) / keys;
            Assert.Equal(stop, BitConverter.ToSingle(data, 8 + (keys - 1) * size), 4);
        }
        Assert.Equal(used, EspModReader.Read(outcome.Bytes!, vanilla, Written).Look!.HologramSpeed, 3);
    }

    [Fact]
    public void New_looks_show_through_walls_at_the_calmer_speed()
    {
        Assert.True(new EspLook().ThroughWalls);
        Assert.Equal(0.5f, new EspLook().HologramSpeed);
    }

    [Fact]
    public void Scan_lines_keep_their_size_on_small_and_large_items()
    {
        Assert.Equal(EspNifWriter.HologramUvPerUnit, EspNifWriter.HologramDensity(30f), 5);
        Assert.True(EspNifWriter.HologramDensity(5f) > EspNifWriter.HologramDensity(30f));
        Assert.True(EspNifWriter.HologramDensity(120f) < EspNifWriter.HologramDensity(30f));
        Assert.True(EspNifWriter.HologramDensity(5000f) * 5000f <= 2.001f);
        Assert.Equal(EspNifWriter.HologramUvPerUnit, EspNifWriter.HologramDensity(0f), 5);
    }

    [Fact]
    public void Animation_matches_the_hologram_helmet_in_the_game()
    {
        if (!HasGame() || !EspMeshResolver.TryReadMesh(GameHelmet, out var helmet, out _)) return;
        byte[] vanilla = EspMarkerFactory.CreateLightingFixture(Material.Replace('/', '\\'), "BSTriShape", skinRef: -1);
        var look = Look();
        look.Strength = 1f;
        look.HologramSpeed = 1f;

        var game = Animations(helmet);
        var ours = Animations(Build("meshes/test/mask_go.nif", vanilla, look).Bytes!);

        Assert.Equal(game.Select(a => a.Variable), ours.Select(a => a.Variable));
        for (int i = 0; i < game.Count; i++)
        {
            Assert.Equal(game[i].Stop, ours[i].Stop, 4);
            Assert.Equal(game[i].Data.Take(8), ours[i].Data.Take(8));
            var a = Floats(game[i].Data);
            var b = Floats(ours[i].Data);
            Assert.Equal(a.Length, b.Length);
            for (int k = 0; k < a.Length; k++) Assert.Equal(a[k], b[k], 3);
        }
    }

    [Fact]
    public void Game_meshes_get_level_scan_lines()
    {
        if (!HasGame()) return;
        string[] meshes =
        {
            "meshes/setdressing/workbenchfishing/fishingworkbench.nif",
            "meshes/props/nukacola/nukacola.nif",
            "meshes/actors/deathclaw/deathclaw.nif"
        };
        int built = 0;
        foreach (string mesh in meshes)
        {
            if (!EspMeshResolver.TryReadMesh(mesh, out var nif, out _)) continue;
            var outcome = Build(mesh, nif, Look());
            Assert.True(outcome.Ok, $"{mesh}: {outcome.SkipReason}");
            Assert.True(EspNifWriter.TryValidate(outcome.Bytes!, out var err), err);
            Assert.Equal(3, Animations(outcome.Bytes!).Count);

            var parsed = NifMeshReader.Read(outcome.Bytes!, "", null);
            Assert.NotEmpty(parsed.Shapes);
            built++;
        }
        Assert.True(built >= 2, $"only {built} of the test meshes are in the game files");
    }
}
