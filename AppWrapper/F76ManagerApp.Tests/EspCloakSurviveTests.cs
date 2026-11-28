using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using F76ManagerApp.Managers;
using F76ManagerApp.Managers.Esp;
using Xunit;
using Xunit.Abstractions;

/// <summary>
/// Cloaking-enemy coverage, actor Outline safety (Rim-style copies), marker-host
/// rules, and bisect packs for in-game crash testing.
/// </summary>
public class EspCloakSurviveTests
{
    private readonly ITestOutputHelper _out;
    public EspCloakSurviveTests(ITestOutputHelper o) => _out = o;

    private static readonly string[] AssaultronCoreParts =
    {
        "meshes/actors/robot/parts/headassaultron.nif",
        "meshes/actors/robot/parts/armleftassaultron.nif",
        "meshes/actors/robot/parts/armrightassaultron.nif",
        "meshes/actors/robot/parts/frontarmorassaultron.nif",
        "meshes/actors/robot/parts/reararmorassaultron.nif",
        "meshes/actors/robot/parts/handleftassaultronblade.nif",
        "meshes/actors/robot/parts/handleftassaultronclaw.nif",
        "meshes/actors/robot/parts/handrightassaultronblade.nif",
        "meshes/actors/robot/parts/handrightassaultronclaw.nif",
        "meshes/actors/robot/parts/legleftarmorassaultronlow.nif",
        "meshes/actors/robot/parts/legleftarmorassaultronupper.nif",
        "meshes/actors/robot/parts/legrightarmorassaultronlow.nif",
        "meshes/actors/robot/parts/legrightarmorassaultronupper.nif"
    };

    [Fact]
    public void Assaultron_resolves_assaultron_part_meshes_only()
    {
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;
        var catalog = EspCatalogBuilder.LoadOrBuild(force: true);

        var assaultron = catalog.Entries.FirstOrDefault(e =>
            e.RecordType == "NPC_" &&
            e.EditorId.Equals("EncAssaultron01Template", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(assaultron);
        Assert.NotEmpty(assaultron!.Parts);

        var got = assaultron.Parts
            .Select(p => EspMeshResolver.NormalizeMesh(p.Mesh))
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var expected = AssaultronCoreParts
            .Select(EspMeshResolver.NormalizeMesh)
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Assert.Equal(expected, got);
        Assert.DoesNotContain(got, m => m.Contains("/dlc01/", StringComparison.OrdinalIgnoreCase));
        _out.WriteLine($"Assaultron parts: {got.Count}");
    }

    [Fact]
    public void Actor_outline_uses_rim_copies_and_marker_hosts_only()
    {
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;

        string work = Path.Combine(Path.GetTempPath(), "f76esp_cloak_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            // Head = marker host; arm = not.
            foreach (var (mesh, expectMarker) in new[]
            {
                ("meshes/actors/robot/parts/headassaultron.nif", true),
                ("meshes/actors/robot/parts/armleftassaultron.nif", false),
                ("meshes/actors/deathclaw/deathclawchameleon.nif", true),
                ("meshes/actors/trogg/characterassets/trogg.nif", true)
            })
            {
                Assert.True(EspMeshResolver.TryReadMesh(mesh, out var nif, out _), mesh);
                var look = new EspLook
                {
                    Mode = "outline",
                    Marker = "arrow",
                    MarkerHeight = 1.5f,
                    MarkerGap = 32f,
                    MarkerSpin = true,
                    R = 0.1f, G = 1f, B = 0.3f,
                    Alpha = 0.7f, Strength = 1.2f,
                    ThroughWalls = true
                };
                var outcome = EspBuilder.ProcessMesh(mesh, nif, look, work,
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                    skeletonMesh: "meshes/actors/robot/characterassets/skeleton.nif",
                    siblingMeshes: AssaultronCoreParts);
                Assert.True(outcome.Ok, $"{mesh}: {outcome.SkipReason}");
                Assert.Equal(0, EspNifWriter.CountNamedGeometry(outcome.Bytes!, "esp_outline"));
                Assert.True(EspNifWriter.CountNamedGeometry(outcome.Bytes!, "esp_rim") > 0, mesh);
                Assert.Equal(expectMarker, outcome.MarkerAttached);
                bool hasMarker = EspNifWriter.TryReadEspMarkerNode(
                    outcome.Bytes!, out _, out _, out _, out _, out bool spin);
                Assert.Equal(expectMarker, hasMarker);
                if (expectMarker) Assert.False(spin);
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    [Fact]
    public void Assaultron_head_attach_frame_makes_arrow_upright_above_gap()
    {
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;

        const string head = "meshes/actors/robot/parts/headassaultron.nif";
        const string torso = "meshes/actors/robot/parts/torsoassaultron.nif";
        const string skel = "meshes/actors/robot/characterassets/skeleton.nif";
        Assert.True(EspMeshResolver.TryReadMesh(head, out var headNif, out _));
        Assert.True(EspMeshResolver.TryReadMesh(torso, out var torsoNif, out _));

        bool MeshLoad(string path, out byte[] bytes) =>
            EspMeshResolver.TryReadMesh(path, out bytes, out _);

        Assert.True(EspAttachFrame.TryResolve(
            head, headNif, skel, new[] { torso, head }, MeshLoad, out var headFrame, out var warn), warn);
        Assert.False(headFrame.IsIdentity);
        // Head chains through torso Chest — attach Z should sit well above the pelvis.
        Assert.True(headFrame.Tz > 40f, $"head attach Z {headFrame.Tz}");

        Assert.True(EspAttachFrame.TryResolve(
            torso, torsoNif, skel, new[] { torso, head }, MeshLoad, out var torsoFrame, out var twarn), twarn);

        Assert.True(EspNifWriter.TryMeasureMeshBounds(headNif, out float hcx, out float hcy, out float hminZ, out float hmaxZ, out float hext));
        Assert.True(EspNifWriter.TryMeasureSkinnedArrowAnchor(headNif, out _, out _, out _, out float headTop));
        float hHalf = Math.Max(hext * 0.5f, 1f);
        float headMeshH = Math.Max(Math.Abs(Math.Max(hmaxZ, headTop) - hminZ), 1f);
        float headActorTop = Math.Max(
            EspAttachFrame.MaxCornerZ(headFrame,
                hcx - hHalf, hcy - hHalf, hminZ, hcx + hHalf, hcy + hHalf, Math.Max(hmaxZ, headTop)),
            headFrame.Tz + headMeshH);

        Assert.True(EspNifWriter.TryMeasureMeshBounds(torsoNif, out float tcx, out float tcy, out float tminZ, out float tmaxZ, out float textent));
        Assert.True(EspNifWriter.TryMeasureSkinnedArrowAnchor(torsoNif, out _, out _, out _, out float torsoTop));
        float tHalf = Math.Max(textent * 0.5f, 1f);
        float torsoMeshH = Math.Max(Math.Abs(Math.Max(tmaxZ, torsoTop) - tminZ), 1f);
        float torsoActorTop = Math.Max(
            EspAttachFrame.MaxCornerZ(torsoFrame,
                tcx - tHalf, tcy - tHalf, tminZ, tcx + tHalf, tcy + tHalf, Math.Max(tmaxZ, torsoTop)),
            torsoFrame.Tz + torsoMeshH);
        float assembledTop = Math.Max(headActorTop, torsoActorTop);
        Assert.True(assembledTop > 80f, $"assembled top {assembledTop}");

        string work = Path.Combine(Path.GetTempPath(), "f76esp_arrow_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var look = new EspLook
            {
                Mode = "outline",
                Marker = "arrow",
                MarkerHeight = 1.5f,
                MarkerGap = 48f,
                MarkerSpin = true,
                R = 0.1f, G = 1f, B = 1f, Alpha = 0.8f, Strength = 1.2f, ThroughWalls = true
            };
            var outcome = EspBuilder.ProcessMesh(
                head, headNif, look, work, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                skeletonMesh: skel, siblingMeshes: new[] { head, torso });
            Assert.True(outcome.Ok && outcome.MarkerAttached, outcome.SkipReason);
            Assert.True(EspNifWriter.TryReadEspMarkerNode(
                outcome.Bytes!, out float tx, out float ty, out float tz, out float[] rot, out _, out bool spin));
            Assert.False(spin);

            var nodeLocal = new EspAttachFrame.Xform
            {
                R0 = rot[0], R1 = rot[1], R2 = rot[2],
                R3 = rot[3], R4 = rot[4], R5 = rot[5],
                R6 = rot[6], R7 = rot[7], R8 = rot[8],
                Tx = tx, Ty = ty, Tz = tz, Scale = 1f
            };
            var actor = EspAttachFrame.Mul(headFrame, nodeLocal);
            float up = EspAttachFrame.UpDotWorldZ(actor);
            Assert.True(up >= 0.996f, $"arrow upDot={up}");

            Assert.True(actor.Tz + 0.5f >= assembledTop + look.MarkerGap,
                $"tip {actor.Tz} vs top {assembledTop} + gap {look.MarkerGap}");

            // Offset round-trip
            look.MarkerOffsetZ = 20f;
            look.MarkerRotYaw = 15f;
            var outcome2 = EspBuilder.ProcessMesh(
                head, headNif, look, work, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                skeletonMesh: skel, siblingMeshes: new[] { head, torso });
            Assert.True(EspNifWriter.TryReadEspMarkerNode(
                outcome2.Bytes!, out float tx2, out float ty2, out float tz2, out float[] rot2, out _, out _));
            var node2 = new EspAttachFrame.Xform
            {
                R0 = rot2[0], R1 = rot2[1], R2 = rot2[2],
                R3 = rot2[3], R4 = rot2[4], R5 = rot2[5],
                R6 = rot2[6], R7 = rot2[7], R8 = rot2[8],
                Tx = tx2, Ty = ty2, Tz = tz2, Scale = 1f
            };
            var actor2 = EspAttachFrame.Mul(headFrame, node2);
            Assert.InRange(actor2.Tz - actor.Tz, 18f, 22f);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    [Fact]
    public void MarkerGap_changes_arrow_tip_height()
    {
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;
        const string mesh = "meshes/actors/deathclaw/deathclawchameleon.nif";
        Assert.True(EspMeshResolver.TryReadMesh(mesh, out var nif, out _));
        string work = Path.Combine(Path.GetTempPath(), "f76esp_gap_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            float Tip(float gap)
            {
                var look = new EspLook
                {
                    Mode = "rim", Marker = "arrow", MarkerGap = gap, MarkerHeight = 1.5f,
                    R = 1, G = 0, B = 0, Alpha = 0.7f, Strength = 1, ThroughWalls = true
                };
                var o = EspBuilder.ProcessMesh(mesh, nif, look, work,
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                Assert.True(o.Ok && o.MarkerAttached);
                Assert.True(EspNifWriter.TryReadEspMarkerNode(o.Bytes!, out _, out _, out float tz, out _, out _));
                return tz;
            }
            float a = Tip(16f);
            float b = Tip(64f);
            Assert.InRange(b - a, 40f, 56f);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    [Fact]
    public void Preview_base_marker_plus_offset_matches_built_node()
    {
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;

        const string head = "meshes/actors/robot/parts/headassaultron.nif";
        const string torso = "meshes/actors/robot/parts/torsoassaultron.nif";
        const string skel = "meshes/actors/robot/characterassets/skeleton.nif";
        Assert.True(EspMeshResolver.TryReadMesh(head, out var headNif, out _));

        bool MeshLoad(string path, out byte[] bytes) =>
            EspMeshResolver.TryReadMesh(path, out bytes, out _);
        Assert.True(EspAttachFrame.TryResolve(
            head, headNif, skel, new[] { torso, head }, MeshLoad, out var headFrame, out var warn), warn);

        // Zero-offset base (what ESP_PREVIEW_MESH puts in markers.arrow).
        var baseLook = new EspLook
        {
            Mode = "outline", Marker = "arrow", MarkerHeight = 1.5f,
            MarkerGap = EspMarkerFactory.DefaultMarkerGap,
            MarkerOffsetX = 0, MarkerOffsetY = 0, MarkerOffsetZ = 0,
            MarkerRotPitch = 0, MarkerRotRoll = 0, MarkerRotYaw = 0,
            R = 0.1f, G = 1f, B = 1f, Alpha = 0.8f, Strength = 1.2f, ThroughWalls = true
        };
        Assert.True(EspNifWriter.TryComputeMarkerPlacement(
            headNif, "arrow", baseLook, headFrame,
            assembledTopZ: null, assembledAnchorX: null, assembledAnchorY: null,
            out _, out _, out _, out _,
            out float baseTx, out float baseTy, out float baseTz, out _));

        var editLook = new EspLook
        {
            Mode = baseLook.Mode, Marker = "arrow", MarkerHeight = 1.5f,
            MarkerGap = EspMarkerFactory.DefaultMarkerGap,
            MarkerOffsetX = 12f, MarkerOffsetY = -5f, MarkerOffsetZ = 20f,
            MarkerRotPitch = 0f, MarkerRotRoll = 0f, MarkerRotYaw = 25f,
            R = baseLook.R, G = baseLook.G, B = baseLook.B,
            Alpha = baseLook.Alpha, Strength = baseLook.Strength, ThroughWalls = true
        };
        Assert.True(EspNifWriter.TryComputeMarkerPlacement(
            headNif, "arrow", editLook, headFrame,
            assembledTopZ: null, assembledAnchorX: null, assembledAnchorY: null,
            out float nodeTx, out float nodeTy, out float nodeTz, out float[] nodeRot,
            out float editTx, out float editTy, out float editTz, out _));

        // Viewer: tip = markers.arrow base + look offset; rotation = Euler in actor space.
        Assert.InRange(editTx - (baseTx + editLook.MarkerOffsetX), -0.25f, 0.25f);
        Assert.InRange(editTy - (baseTy + editLook.MarkerOffsetY), -0.25f, 0.25f);
        Assert.InRange(editTz - (baseTz + editLook.MarkerOffsetZ), -0.25f, 0.25f);
        var euler = EspAttachFrame.FromEulerDegrees(
            editLook.MarkerRotPitch, editLook.MarkerRotRoll, editLook.MarkerRotYaw);
        var editActor = EspAttachFrame.Mul(headFrame, new EspAttachFrame.Xform
        {
            R0 = nodeRot[0], R1 = nodeRot[1], R2 = nodeRot[2],
            R3 = nodeRot[3], R4 = nodeRot[4], R5 = nodeRot[5],
            R6 = nodeRot[6], R7 = nodeRot[7], R8 = nodeRot[8],
            Tx = nodeTx, Ty = nodeTy, Tz = nodeTz, Scale = 1f
        });
        Assert.InRange(editActor.R0 - euler.R0, -0.05f, 0.05f);
        Assert.InRange(editActor.R4 - euler.R4, -0.05f, 0.05f);
        Assert.InRange(editActor.R8 - euler.R8, -0.05f, 0.05f);

        string work = Path.Combine(Path.GetTempPath(), "f76esp_preview_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            // Build uses the same placement routine; actor rotation must match Euler.
            var outcome = EspBuilder.ProcessMesh(
                head, headNif, editLook, work, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                skeletonMesh: skel, siblingMeshes: new[] { head, torso });
            Assert.True(outcome.Ok && outcome.MarkerAttached, outcome.SkipReason);
            Assert.True(EspNifWriter.TryReadEspMarkerNode(
                outcome.Bytes!, out float tx, out float ty, out float tz, out float[] rot, out _, out _));

            var nodeLocal = new EspAttachFrame.Xform
            {
                R0 = rot[0], R1 = rot[1], R2 = rot[2],
                R3 = rot[3], R4 = rot[4], R5 = rot[5],
                R6 = rot[6], R7 = rot[7], R8 = rot[8],
                Tx = tx, Ty = ty, Tz = tz, Scale = 1f
            };
            var actor = EspAttachFrame.Mul(headFrame, nodeLocal);
            Assert.InRange(actor.R0 - euler.R0, -0.05f, 0.05f);
            Assert.InRange(actor.R4 - euler.R4, -0.05f, 0.05f);
            Assert.InRange(actor.R8 - euler.R8, -0.05f, 0.05f);
            Assert.True(EspAttachFrame.UpDotWorldZ(actor) >= 0.9f);

            // Same build without the Z offset — tip should drop by ~MarkerOffsetZ.
            var noZ = new EspLook
            {
                Mode = editLook.Mode, Marker = "arrow", MarkerHeight = 1.5f,
                MarkerGap = editLook.MarkerGap,
                MarkerOffsetX = editLook.MarkerOffsetX,
                MarkerOffsetY = editLook.MarkerOffsetY,
                MarkerOffsetZ = 0f,
                MarkerRotPitch = editLook.MarkerRotPitch,
                MarkerRotRoll = editLook.MarkerRotRoll,
                MarkerRotYaw = editLook.MarkerRotYaw,
                R = editLook.R, G = editLook.G, B = editLook.B,
                Alpha = editLook.Alpha, Strength = editLook.Strength, ThroughWalls = true
            };
            var outcome0 = EspBuilder.ProcessMesh(
                head, headNif, noZ, work, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                skeletonMesh: skel, siblingMeshes: new[] { head, torso });
            Assert.True(EspNifWriter.TryReadEspMarkerNode(
                outcome0.Bytes!, out float tx0, out float ty0, out float tz0, out float[] rot0, out _, out _));
            var actor0 = EspAttachFrame.Mul(headFrame, new EspAttachFrame.Xform
            {
                R0 = rot0[0], R1 = rot0[1], R2 = rot0[2],
                R3 = rot0[3], R4 = rot0[4], R5 = rot0[5],
                R6 = rot0[6], R7 = rot0[7], R8 = rot0[8],
                Tx = tx0, Ty = ty0, Tz = tz0, Scale = 1f
            });
            Assert.InRange(actor.Tz - actor0.Tz, 18f, 22f);
            Assert.InRange(actor.Tx - actor0.Tx, -0.5f, 0.5f);
            Assert.InRange(actor.Ty - actor0.Ty, -0.5f, 0.5f);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    [Fact]
    public void Build_cloak_bisect_packs()
    {
        if (Environment.GetEnvironmentVariable("F76_ESP_CLOAK_BUILD") != "1")
            return;
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;
        var catalog = EspCatalogBuilder.LoadOrBuild(force: true);

        EspSelectionItem? Pick(string edid)
        {
            var e = catalog.Entries.FirstOrDefault(x =>
                x.EditorId.Equals(edid, StringComparison.OrdinalIgnoreCase));
            if (e == null || e.Parts.Count == 0)
            {
                _out.WriteLine($"skip missing {edid}");
                return null;
            }
            return new EspSelectionItem { EntryId = e.Id };
        }

        var creatures = new List<EspSelectionItem>();
        foreach (var id in new[] { "LvlStealthTrogMelee_XPD", "LvlDeathclaw" })
        {
            var item = Pick(id);
            if (item != null) creatures.Add(item);
        }
        var assaultron = new List<EspSelectionItem>();
        {
            var item = Pick("EncAssaultron01Template");
            if (item != null) assaultron.Add(item);
        }
        Assert.NotEmpty(creatures);
        Assert.NotEmpty(assaultron);

        EspLook Look(string mode, string marker) => new()
        {
            Mode = mode,
            Marker = marker,
            MarkerHeight = 1.5f,
            MarkerSpin = true,
            R = mode == "rim" ? 0.918f : 0.15f,
            G = mode == "rim" ? 0.714f : 1f,
            B = mode == "rim" ? 0f : 0.35f,
            Alpha = mode == "rim" ? 0.5f : 0.85f,
            Strength = mode == "rim" ? 4f : 1.4f,
            ThroughWalls = true
        };

        var packs = new (string Name, List<EspSelectionItem> Items, EspLook Look)[]
        {
            ("CloakA_Creatures_Outline", creatures, Look("outline", "none")),
            ("CloakB_Assaultron_Outline", assaultron, Look("outline", "none")),
            ("CloakC_Assaultron_Rim", assaultron, Look("rim", "none")),
            ("CloakD_Assaultron_Outline_Arrow", assaultron, Look("outline", "arrow"))
        };

        string releaseBundles =
            @"D:\Users\modded\Desktop\Source Code\1.Fallout\F76Manager-Source\Release\Bundles";
        Directory.CreateDirectory(releaseBundles);

        void Emit(string name, List<EspSelectionItem> items, EspLook look)
        {
            var req = new EspBuildRequest
            {
                Name = name,
                Install = true,
                Items = items,
                DefaultLook = look
            };
            var result = EspBuilder.Build(catalog, req, msg => _out.WriteLine(msg));
            Assert.True(result.Ok, $"{name}: {result.Error}");
            Assert.True(result.MeshCount > 0, name);
            Assert.True(File.Exists(result.Ba2Path!), result.Ba2Path);
            string dest = Path.Combine(releaseBundles, Path.GetFileName(result.Ba2Path!));
            File.Copy(result.Ba2Path!, dest, overwrite: true);
            _out.WriteLine($"{name}: meshes={result.MeshCount} → {dest}");
        }

        foreach (var (name, items, look) in packs)
            Emit(name, items, look);

        // Combined safe pack after crash fix: core Assaultron + creatures.
        Emit("CloakTest_Safe", creatures.Concat(assaultron).ToList(), Look("outline", "arrow"));
    }

    private static bool TryGameRoot(out string root)
    {
        root = @"D:\Steam\steamapps\common\Fallout76";
        return Directory.Exists(root) && File.Exists(Path.Combine(root, "Fallout76.exe"));
    }
}
