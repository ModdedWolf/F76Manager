using System;
using System.IO;
using System.Linq;
using F76ManagerApp.Managers.Esp;
using Xunit;

public class StealthShaderPatcherTests
{
    private static readonly string ModBa2 = @"D:\Users\modded\Downloads\VisableStealths.ba2";
    private static readonly string VanillaBa2 =
        @"D:\Users\modded\Desktop\Source Code\1.Fallout\F76Manager-Source\Release\Backups\Vanilla\Steam\SeventySix - Shaders.ba2";

    private static bool LocalFilesAvailable() => File.Exists(ModBa2) && File.Exists(VanillaBa2);

    private static byte[] GroupBody(byte[] fxp, string name)
    {
        var g = StealthShaderPatcher.ParseGroups(fxp)
            .First(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        return fxp.AsSpan(g.BodyOffset, g.BodySize).ToArray();
    }

    [Fact]
    public void Dxbc_checksum_matches_stored_hashes()
    {
        if (!LocalFilesAvailable()) return;
        foreach (var path in new[] { VanillaBa2, ModBa2 })
        {
            var body = GroupBody(StealthShaderPatcher.ReadShaderFxp(path), StealthShaderPatcher.RefractionGroup);
            int search = 0;
            int checkedCount = 0;
            while (true)
            {
                int dxbc = -1;
                for (int i = search; i + 4 <= body.Length; i++)
                {
                    if (body[i] == (byte)'D' && body[i + 1] == (byte)'X' && body[i + 2] == (byte)'B' && body[i + 3] == (byte)'C')
                    {
                        dxbc = i;
                        break;
                    }
                }
                if (dxbc < 0) break;
                int size = BitConverter.ToInt32(body, dxbc + 24);
                if (size >= 32 && dxbc + size <= body.Length)
                {
                    Assert.True(StealthShaderPatcher.VerifyDxbcChecksum(body, dxbc, size),
                        $"Checksum mismatch in {Path.GetFileName(path)} at {dxbc}");
                    checkedCount++;
                    search = dxbc + size;
                }
                else search = dxbc + 4;
            }
            Assert.True(checkedCount >= 1);
        }
    }

    [Fact]
    public void Group_parse_round_trips_both_archives()
    {
        if (!LocalFilesAvailable()) return;
        foreach (var path in new[] { VanillaBa2, ModBa2 })
        {
            var fxp = StealthShaderPatcher.ReadShaderFxp(path);
            var groups = StealthShaderPatcher.ParseGroups(fxp);
            Assert.Equal(94, groups.Count);
            var rebuilt = StealthShaderPatcher.RebuildFxp(fxp, groups);
            Assert.Equal(fxp, rebuilt);
        }
    }

    [Fact]
    public void Outline_color_found_in_mod_not_vanilla()
    {
        if (!LocalFilesAvailable()) return;
        var modBody = GroupBody(StealthShaderPatcher.ReadShaderFxp(ModBa2), StealthShaderPatcher.RefractionGroup);
        Assert.True(StealthShaderPatcher.TryFindOutlineColor(modBody, out var hit, out var err), err);
        Assert.Equal(1f, hit.R, 3);
        Assert.Equal(0f, hit.G, 3);
        Assert.Equal(0f, hit.B, 3);

        var vanBody = GroupBody(StealthShaderPatcher.ReadShaderFxp(VanillaBa2), StealthShaderPatcher.RefractionGroup);
        Assert.False(StealthShaderPatcher.TryFindOutlineColor(vanBody, out _, out _));
    }

    [Fact]
    public void Recolor_paints_full_silhouette_and_keeps_other_groups()
    {
        if (!LocalFilesAvailable()) return;
        string outDir = Path.Combine(Path.GetTempPath(), "F76M_StealthTest_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(outDir);
        string outBa2 = Path.Combine(outDir, StealthShaderPatcher.ArchiveName);
        try
        {
            var built = StealthShaderPatcher.Build(VanillaBa2, ModBa2, 0f, 1f, 0f, 1f, outBa2);
            Assert.True(built.Ok, built.Error);
            Assert.True(File.Exists(built.OutputBa2!));

            var outFxp = StealthShaderPatcher.ReadShaderFxp(built.OutputBa2!);
            var modFxp = StealthShaderPatcher.ReadShaderFxp(ModBa2);
            var outGroups = StealthShaderPatcher.ParseGroups(outFxp);
            var modGroups = StealthShaderPatcher.ParseGroups(modFxp);
            Assert.Equal(modGroups.Count, outGroups.Count);

            foreach (var modGroup in modGroups)
            {
                var outGroup = outGroups.First(g => g.Name == modGroup.Name);
                if (string.Equals(modGroup.Name, StealthShaderPatcher.RefractionGroup, StringComparison.OrdinalIgnoreCase))
                    continue;
                Assert.Equal(modGroup.BodySize, outGroup.BodySize);
                Assert.True(modFxp.AsSpan(modGroup.BodyOffset, modGroup.BodySize)
                    .SequenceEqual(outFxp.AsSpan(outGroup.BodyOffset, outGroup.BodySize)),
                    $"group {modGroup.Name} diverged from the working mod");
            }

            var outBody = GroupBody(outFxp, StealthShaderPatcher.RefractionGroup);
            var modBody = GroupBody(modFxp, StealthShaderPatcher.RefractionGroup);
            Assert.True(StealthShaderPatcher.TryFindOutlineColor(modBody, out var modHit, out var modErr), modErr);
            Assert.True(StealthShaderPatcher.TryFindOutlineColor(outBody, out var outHit, out var outErr), outErr);
            Assert.Equal(0f, outHit.R, 3);
            Assert.Equal(1f, outHit.G, 3);
            Assert.Equal(0f, outHit.B, 3);
            Assert.True(StealthShaderPatcher.VerifyDxbcChecksum(outBody, outHit.DxbcOffset, outHit.DxbcSize));
            Assert.True(StealthShaderPatcher.TryVerifyCloakOnlyPatch(outBody, out var verifyErr), verifyErr);
            Assert.Equal(modHit.DestRegIndex, outHit.DestRegIndex);

            // Body tint keeps its 0.455 weight, now in the picked color.
            Assert.True(StealthShaderPatcher.TryFindBodyTint(outBody, outHit, out int bodyLit));
            Assert.Equal(0f, BitConverter.ToSingle(outBody, bodyLit), 3);
            Assert.Equal(0.455f, BitConverter.ToSingle(outBody, bodyLit + 4), 3);
            Assert.Equal(0f, BitConverter.ToSingle(outBody, bodyLit + 8), 3);

            // Only the two RGB literals and the DXBC checksum may change. Every instruction
            // (and both conditional selects) stays byte-identical, so non-cloak pixels keep the scene.
            Assert.Equal(modBody.Length, outBody.Length);
            for (int i = 0; i < modBody.Length; i++)
            {
                if (modBody[i] == outBody[i]) continue;
                bool allowed =
                    (i >= outHit.DxbcOffset + 4 && i < outHit.DxbcOffset + 20) ||
                    (i >= outHit.LiteralOffset && i < outHit.LiteralOffset + 12) ||
                    (i >= bodyLit && i < bodyLit + 12);
                Assert.True(allowed, $"unexpected byte change at {i}");
            }
        }
        finally
        {
            try { Directory.Delete(outDir, true); } catch { }
        }
    }

    [Fact]
    public void Old_style_unconditional_patch_fails_verification()
    {
        if (!LocalFilesAvailable()) return;
        var modBody = GroupBody(StealthShaderPatcher.ReadShaderFxp(ModBa2), StealthShaderPatcher.RefractionGroup);
        Assert.True(StealthShaderPatcher.TryVerifyCloakOnlyPatch(modBody, out var err), err);

        // Simulate the old bug: rim movc turned into an unconditional mov.
        Assert.True(StealthShaderPatcher.TryFindOutlineColor(modBody, out var hit, out _));
        var broken = (byte[])modBody.Clone();
        uint tok = BitConverter.ToUInt32(broken, hit.InstrOffset);
        BitConverter.TryWriteBytes(broken.AsSpan(hit.InstrOffset, 4), (tok & ~0x7FFu) | 54u);
        Assert.False(StealthShaderPatcher.TryVerifyCloakOnlyPatch(broken, out _));
    }
}
