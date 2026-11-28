using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using F76ManagerApp.Managers;
using F76ManagerApp.Managers.Esp;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Offline structure dump: vanilla vs All Enemies reference vs our Outline/Rim.
/// File names only from the reference — never copy its bytes into the repo.
/// </summary>
public class EspCloakStructDiffTests
{
    private readonly ITestOutputHelper _o;
    public EspCloakStructDiffTests(ITestOutputHelper o) => _o = o;

    private static readonly string RefBa2 =
        @"D:\Users\modded\Desktop\ESP\All Enemies Outline ESP 3542 1.3.3 2026-08-10T10-22Z ZWYgk9YxH\Cr_Mrk_AiO.ba2";

    private static readonly string[] Meshes =
    {
        "meshes/actors/robot/parts/headassaultron.nif",
        "meshes/actors/robot/parts/torsoassaultron.nif",
        "meshes/actors/deathclaw/deathclaw.nif",
        "meshes/actors/trogg/characterassets/trogg.nif"
    };

    [Fact]
    public void Dump_actor_structure_vs_reference()
    {
        if (!Directory.Exists(@"D:\Steam\steamapps\common\Fallout76")) return;
        AppPaths.GamePath = @"D:\Steam\steamapps\common\Fallout76";
        Assert.True(File.Exists(RefBa2), RefBa2);

        string work = Path.Combine(Path.GetTempPath(), "f76esp_struct_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var sb = new StringBuilder();
        sb.AppendLine("# Actor ESP structure diff");
        sb.AppendLine();

        try
        {
            foreach (var mesh in Meshes)
            {
                sb.AppendLine($"## {mesh}");
                Assert.True(EspMeshResolver.TryReadMesh(mesh, out var vanilla, out _), mesh);
                sb.AppendLine("### vanilla");
                sb.AppendLine(Describe(vanilla));

                byte[]? reference = null;
                try
                {
                    reference = BA2Utility.ReadEntryBytes(RefBa2, mesh);
                }
                catch (Exception ex)
                {
                    sb.AppendLine($"### reference: MISSING ({ex.Message})");
                }
                if (reference != null)
                {
                    sb.AppendLine("### reference (All Enemies)");
                    sb.AppendLine(Describe(reference));
                }

                foreach (var mode in new[] { "outline", "rim" })
                {
                    var look = new EspLook
                    {
                        Mode = mode,
                        Marker = "arrow",
                        MarkerHeight = 1.5f,
                        MarkerSpin = true,
                        R = 0.1f, G = 1f, B = 0.3f,
                        Alpha = 0.7f, Strength = 1.2f,
                        ThroughWalls = true
                    };
                    var outcome = EspBuilder.ProcessMesh(mesh, vanilla, look, work,
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    sb.AppendLine($"### ours {mode} (ok={outcome.Ok} marker={outcome.MarkerAttached} skip={outcome.SkipReason})");
                    if (outcome.Bytes != null)
                        sb.AppendLine(Describe(outcome.Bytes));
                }
                sb.AppendLine();
            }

            // Flags: things we add that the reference never does.
            sb.AppendLine("## Flags");
            foreach (var mesh in Meshes)
            {
                if (!EspMeshResolver.TryReadMesh(mesh, out var vanilla, out _)) continue;
                byte[]? reference = null;
                try { reference = BA2Utility.ReadEntryBytes(RefBa2, mesh); } catch { }

                var outline = EspBuilder.ProcessMesh(mesh, vanilla, new EspLook
                {
                    Mode = "outline", Marker = "arrow", MarkerHeight = 1.5f, MarkerSpin = true,
                    R = 1, G = 1, B = 1, Alpha = 1, Strength = 1, ThroughWalls = true
                }, work, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

                int refOutline = reference == null ? 0 : EspNifWriter.CountNamedGeometry(reference, "esp_outline");
                int refRim = reference == null ? 0 : Math.Max(
                    EspNifWriter.CountNamedGeometry(reference, "esp_rim"),
                    EspNifWriter.CountNamedGeometry(reference, "Mrk"));
                int ourOutline = outline.Bytes == null ? 0 : EspNifWriter.CountNamedGeometry(outline.Bytes, "esp_outline");
                bool ourMarker = outline.Bytes != null &&
                    EspNifWriter.TryReadEspMarkerNode(outline.Bytes, out _, out _, out _, out int _, out bool _);
                bool refMarker = reference != null &&
                    EspNifWriter.TryReadEspMarkerNode(reference, out _, out _, out _, out int _, out bool _);

                if (ourOutline > 0 && refOutline == 0 && refRim > 0)
                    sb.AppendLine($"- `{mesh}`: we add esp_outline strips; reference uses rim-style copies only");
                if (ourMarker && !refMarker)
                    sb.AppendLine($"- `{mesh}`: we add esp_marker; reference has no esp_marker node");
            }

            string outPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "esp-audit", "cloak-struct-diff.md");
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.WriteAllText(outPath, sb.ToString());
            _o.WriteLine(sb.ToString());
            _o.WriteLine($"Wrote {outPath}");
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    private static string Describe(byte[] nif)
    {
        var links = EspNifWriter.ListShaderLinks(nif);
        int outline = EspNifWriter.CountNamedGeometry(nif, "esp_outline");
        int rim = EspNifWriter.CountNamedGeometry(nif, "esp_rim");
        int mrk = EspNifWriter.CountNamedGeometry(nif, "Mrk");
        bool marker = EspNifWriter.TryReadEspMarkerNode(nif, out float tx, out float ty, out float tz, out int node, out bool spin);
        var mats = links.Select(l => l.Material).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.OrdinalIgnoreCase).Take(8);
        return $"- shaders={links.Count} outline={outline} rim={rim} Mrk={mrk} marker={(marker ? $"node{node}@({tx:0},{ty:0},{tz:0}) spin={spin}" : "none")}\n- mats: {string.Join(", ", mats)}";
    }
}
