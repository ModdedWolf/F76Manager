using System;
using System.IO;
using System.Linq;
using F76ManagerApp.Managers.Esp;
using Xunit;

public class StealthShaderPatcherTests
{
    private static readonly string VanillaBa2 =
        @"D:\Users\modded\Desktop\Source Code\1.Fallout\F76Manager-Source\Release\Backups\Vanilla\Steam\SeventySix - Shaders.ba2";

    private static bool VanillaAvailable() => File.Exists(VanillaBa2);

    private static byte[] GroupBody(byte[] fxp, string name)
    {
        var g = StealthShaderPatcher.ParseGroups(fxp)
            .First(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        return fxp.AsSpan(g.BodyOffset, g.BodySize).ToArray();
    }

    private static byte[] Chunk(byte[] data, int dxbc, string fourcc)
    {
        int count = BitConverter.ToInt32(data, dxbc + 28);
        for (int i = 0; i < count; i++)
        {
            int at = dxbc + BitConverter.ToInt32(data, dxbc + 32 + i * 4);
            if (System.Text.Encoding.ASCII.GetString(data, at, 4) == fourcc)
            {
                int size = BitConverter.ToInt32(data, at + 4);
                return data.AsSpan(at + 8, size).ToArray();
            }
        }
        throw new InvalidOperationException(fourcc + " missing");
    }

    [Fact]
    public void Compiled_shader_is_signed_pixel_shader()
    {
        var ps = StealthShaderPatcher.CompilePixelShader(new StealthShaderOptions { R = 1, G = 0, B = 1 });
        Assert.Equal("DXBC", System.Text.Encoding.ASCII.GetString(ps, 0, 4));
        Assert.Equal(ps.Length, BitConverter.ToInt32(ps, 24));
        Assert.True(StealthShaderPatcher.VerifyDxbcChecksum(ps, 0, ps.Length));
        Assert.True(StealthShaderPatcher.HasCloakBand(WrapAsGroup(ps)));

        int count = BitConverter.ToInt32(ps, 28);
        var names = Enumerable.Range(0, count)
            .Select(i => System.Text.Encoding.ASCII.GetString(ps, BitConverter.ToInt32(ps, 32 + i * 4), 4))
            .ToArray();
        Assert.Equal(new[] { "ISGN", "OSGN", "SHEX" }, names);

        var bodyOnly = StealthShaderPatcher.CompilePixelShader(new StealthShaderOptions { Outline = false });
        Assert.True(bodyOnly.Length < ps.Length, "outline-off shader should be smaller");
    }

    [Fact]
    public void Damascus_pattern_compiles_to_a_different_signed_shader_with_the_same_signature()
    {
        var solid = StealthShaderPatcher.CompilePixelShader(new StealthShaderOptions { R = 1, G = 0, B = 0 });
        var damascus = StealthShaderPatcher.CompilePixelShader(new StealthShaderOptions { R = 1, G = 0, B = 0, Pattern = StealthPatterns.Damascus });
        Assert.True(StealthShaderPatcher.VerifyDxbcChecksum(damascus, 0, damascus.Length));
        Assert.True(StealthShaderPatcher.HasCloakBand(WrapAsGroup(damascus)));
        Assert.False(solid.AsSpan().SequenceEqual(damascus));
        Assert.Equal(Chunk(solid, 0, "ISGN"), Chunk(damascus, 0, "ISGN"));
        Assert.Equal(Chunk(solid, 0, "OSGN"), Chunk(damascus, 0, "OSGN"));

        var unknown = StealthShaderPatcher.CompilePixelShader(new StealthShaderOptions { R = 1, G = 0, B = 0, Pattern = "plaid" });
        Assert.True(solid.AsSpan().SequenceEqual(unknown));
    }

    private static byte[] WrapAsGroup(byte[] ps)
    {
        var buf = new byte[12 + ps.Length];
        BitConverter.TryWriteBytes(buf.AsSpan(0, 4), 1u);
        BitConverter.TryWriteBytes(buf.AsSpan(4, 4), 0x11223344u);
        BitConverter.TryWriteBytes(buf.AsSpan(8, 4), ps.Length);
        Buffer.BlockCopy(ps, 0, buf, 12, ps.Length);
        return buf;
    }

    [Fact]
    public void Vanilla_refraction_group_has_one_framed_pixel_shader_and_no_cloak_band()
    {
        if (!VanillaAvailable()) return;
        var body = GroupBody(StealthShaderPatcher.ReadShaderFxp(VanillaBa2), StealthShaderPatcher.RefractionGroup);
        var ps = StealthShaderPatcher.FindPixelShader(body);
        Assert.Equal(ps.DxbcSize, BitConverter.ToInt32(body, ps.SizeFieldOffset));
        Assert.False(StealthShaderPatcher.HasCloakBand(body));
        Assert.True(StealthShaderPatcher.IsVanillaBaseArchive(VanillaBa2));
        Assert.False(StealthShaderPatcher.IsStealthShaderArchive(VanillaBa2));
    }

    [Fact]
    public void Compiled_shader_matches_vanilla_inputs_and_outputs()
    {
        if (!VanillaAvailable()) return;
        var body = GroupBody(StealthShaderPatcher.ReadShaderFxp(VanillaBa2), StealthShaderPatcher.RefractionGroup);
        var vps = StealthShaderPatcher.FindPixelShader(body);
        var ps = StealthShaderPatcher.CompilePixelShader(new StealthShaderOptions());

        Assert.Equal(Chunk(body, vps.DxbcOffset, "ISGN"), Chunk(ps, 0, "ISGN"));
        Assert.Equal(Chunk(body, vps.DxbcOffset, "OSGN"), Chunk(ps, 0, "OSGN"));
    }

    [Fact]
    public void Build_swaps_only_the_refraction_pixel_shader()
    {
        if (!VanillaAvailable()) return;
        string outDir = Path.Combine(Path.GetTempPath(), "F76M_StealthTest_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(outDir);
        string outBa2 = Path.Combine(outDir, StealthShaderPatcher.ArchiveName);
        try
        {
            var options = new StealthShaderOptions { R = 0, G = 1, B = 0, Intensity = 1.5f, Outline = true, OutlineWidth = 4 };
            var built = StealthShaderPatcher.Build(VanillaBa2, options, outBa2);
            Assert.True(built.Ok, built.Error);

            var vanFxp = StealthShaderPatcher.ReadShaderFxp(VanillaBa2);
            var outFxp = StealthShaderPatcher.ReadShaderFxp(built.OutputBa2!);
            var vanGroups = StealthShaderPatcher.ParseGroups(vanFxp);
            var outGroups = StealthShaderPatcher.ParseGroups(outFxp);
            Assert.Equal(vanGroups.Count, outGroups.Count);

            for (int i = 0; i < vanGroups.Count; i++)
            {
                Assert.Equal(vanGroups[i].Name, outGroups[i].Name);
                Assert.Equal(vanGroups[i].Hash, outGroups[i].Hash);
                if (vanGroups[i].Name == StealthShaderPatcher.RefractionGroup ||
                    vanGroups[i].Name == StealthShaderPatcher.UtilityGroup) continue;
                Assert.True(vanFxp.AsSpan(vanGroups[i].BodyOffset, vanGroups[i].BodySize)
                    .SequenceEqual(outFxp.AsSpan(outGroups[i].BodyOffset, outGroups[i].BodySize)),
                    $"group {vanGroups[i].Name} changed");
            }

            var vanBody = GroupBody(vanFxp, StealthShaderPatcher.RefractionGroup);
            var outBody = GroupBody(outFxp, StealthShaderPatcher.RefractionGroup);
            var vps = StealthShaderPatcher.FindPixelShader(vanBody);
            var ops = StealthShaderPatcher.FindPixelShader(outBody);
            byte[] expected = StealthShaderPatcher.CompilePixelShader(options);

            Assert.True(outBody.AsSpan(ops.DxbcOffset, ops.DxbcSize).SequenceEqual(expected));
            Assert.Equal(expected.Length, BitConverter.ToInt32(outBody, ops.SizeFieldOffset));

            Assert.Equal(vps.DxbcOffset, ops.DxbcOffset);
            var vanHead = vanBody.AsSpan(0, vps.DxbcOffset).ToArray();
            var outHead = outBody.AsSpan(0, ops.DxbcOffset).ToArray();
            BitConverter.TryWriteBytes(vanHead.AsSpan(vps.SizeFieldOffset, 4), 0);
            BitConverter.TryWriteBytes(outHead.AsSpan(ops.SizeFieldOffset, 4), 0);
            Assert.Equal(vanHead, outHead);
            Assert.True(vanBody.AsSpan(vps.DxbcOffset + vps.DxbcSize)
                .SequenceEqual(outBody.AsSpan(ops.DxbcOffset + ops.DxbcSize)));

            Assert.True(StealthShaderPatcher.IsCurrentBuild(built.OutputBa2!, VanillaBa2, options));
            Assert.False(StealthShaderPatcher.IsCurrentBuild(built.OutputBa2!, VanillaBa2,
                new StealthShaderOptions { R = 1, G = 0, B = 0 }));
            Assert.False(StealthShaderPatcher.IsCurrentBuild(built.OutputBa2!, VanillaBa2,
                new StealthShaderOptions { R = 0, G = 1, B = 0, Intensity = 1.5f, Outline = true, OutlineWidth = 4, Pattern = StealthPatterns.Damascus }));
            Assert.False(StealthShaderPatcher.IsVanillaBaseArchive(built.OutputBa2!));
            Assert.True(StealthShaderPatcher.IsStealthShaderArchive(built.OutputBa2!));

            var again = StealthShaderPatcher.Build(built.OutputBa2!, options, Path.Combine(outDir, "again.ba2"));
            Assert.False(again.Ok);
        }
        finally
        {
            try { Directory.Delete(outDir, true); } catch { }
        }
    }

    private static string ModBa2 => @"D:\Users\modded\Downloads\VisableStealths.ba2";

    private static byte[] Shex(byte[] body, StealthShaderPatcher.ShaderBlob b) => Chunk(body, b.DxbcOffset, "SHEX");

    [Fact]
    public void Utility_gets_the_cloak_marker_on_exactly_the_actor_refraction_shaders()
    {
        if (!VanillaAvailable()) return;
        var van = GroupBody(StealthShaderPatcher.ReadShaderFxp(VanillaBa2), StealthShaderPatcher.UtilityGroup);
        Assert.False(StealthShaderPatcher.HasMarker(van));

        var patched = StealthShaderPatcher.PatchUtility(van);
        Assert.True(StealthShaderPatcher.HasMarker(patched));

        var vb = StealthShaderPatcher.FindShaderBlobs(van);
        var pb = StealthShaderPatcher.FindShaderBlobs(patched);
        Assert.Equal(vb.Count, pb.Count);

        int changedVs = 0, changedPs = 0;
        for (int i = 0; i < vb.Count; i++)
        {
            var a = van.AsSpan(vb[i].DxbcOffset, vb[i].DxbcSize).ToArray();
            var b = patched.AsSpan(pb[i].DxbcOffset, pb[i].DxbcSize).ToArray();
            if (a.SequenceEqual(b)) continue;
            Assert.True(StealthShaderPatcher.VerifyDxbcChecksum(patched, pb[i].DxbcOffset, pb[i].DxbcSize), $"bad checksum #{i}");

            if (!vb[i].IsPixelShader)
            {
                changedVs++;
                Assert.Equal(a.Length, b.Length);
                var sa = Shex(van, vb[i]);
                var sp = Shex(patched, pb[i]);
                int diffs = Enumerable.Range(0, sa.Length / 4)
                    .Count(k => BitConverter.ToUInt32(sa, k * 4) != BitConverter.ToUInt32(sp, k * 4));
                Assert.InRange(diffs, 1, 2);
            }
            else
            {
                changedPs++;
                Assert.Equal(Chunk(van, vb[i].DxbcOffset, "ISGN"), Chunk(patched, pb[i].DxbcOffset, "ISGN"));
                Assert.Equal(Chunk(van, vb[i].DxbcOffset, "OSGN"), Chunk(patched, pb[i].DxbcOffset, "OSGN"));
                Assert.Equal(BitConverter.ToInt32(patched, pb[i].SizeFieldOffset), pb[i].DxbcSize);
            }
        }
        Assert.Equal(StealthShaderPatcher.VisableStealthsMarkerCount, changedVs);
        Assert.Equal(1, changedPs);
    }

    [Fact]
    public void Marker_vertex_shaders_match_what_VisableStealths_ships()
    {
        if (!VanillaAvailable() || !File.Exists(ModBa2)) return;
        var van = GroupBody(StealthShaderPatcher.ReadShaderFxp(VanillaBa2), StealthShaderPatcher.UtilityGroup);
        var mod = GroupBody(StealthShaderPatcher.ReadShaderFxp(ModBa2), StealthShaderPatcher.UtilityGroup);
        var patched = StealthShaderPatcher.PatchUtility(van);

        HashSet<string> VsCode(byte[] body) => StealthShaderPatcher.FindShaderBlobs(body)
            .Where(b => !b.IsPixelShader).Select(b => Convert.ToHexString(Shex(body, b))).ToHashSet();
        var vanVs = VsCode(van);
        var modVs = VsCode(mod);
        var ourVs = VsCode(patched);

        var oursNew = ourVs.Except(vanVs).ToHashSet();
        Assert.Equal(StealthShaderPatcher.VisableStealthsMarkerCount, oursNew.Count);
        Assert.Subset(modVs, oursNew);
    }
}
