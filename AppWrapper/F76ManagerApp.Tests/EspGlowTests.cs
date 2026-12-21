using F76ManagerApp.Managers;
using Xunit;
using F76ManagerApp.Managers.Esp;

namespace F76ManagerApp.Tests;

public class EspGlowTests
{
    private static readonly Dictionary<string, string> OneMaterial = new(StringComparer.OrdinalIgnoreCase)
    {
        ["materials/setdressing/test.bgsm"] = @"materials\f76manager\esp\g_test.bgem"
    };

    [Fact]
    public void Solid_converts_lighting_shader_in_place()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var before = EspNifWriter.ListShaderLinks(nif);
        Assert.Single(before);
        Assert.Equal("BSLightingShaderProperty", before[0].ShaderType);
        Assert.Equal(12, before[0].ShaderBlockSize);
        int shaderBlock = before[0].ShaderBlock;
        int shapeBlock = before[0].ShapeBlock;

        var edited = EspNifWriter.ApplyItemGlow(nif, OneMaterial, "none");
        Assert.Null(edited.Error);
        Assert.Equal(1, edited.ShadersConverted);
        Assert.Empty(edited.KeptLightingMaterials);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes, out var err), err);
        Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(edited.Bytes, out err), err);

        var after = EspNifWriter.ListShaderLinks(edited.Bytes);
        Assert.Single(after);
        Assert.Equal(shapeBlock, after[0].ShapeBlock);
        Assert.Equal(shaderBlock, after[0].ShaderBlock);
        Assert.Equal(-1, after[0].SkinRef);
        Assert.Equal("BSEffectShaderProperty", after[0].ShaderType);
        Assert.Equal(-1, after[0].ShaderController);
        Assert.EndsWith("g_test.bgem", after[0].Material, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Solid_converts_subindex_and_skinned_in_place()
    {
        byte[] sub = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSSubIndexTriShape", skinRef: -1);
        byte[] skinned = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: 0);

        var editedSub = EspNifWriter.ApplyItemGlow(sub, OneMaterial, "none");
        Assert.Null(editedSub.Error);
        Assert.Equal(1, editedSub.ShadersConverted);
        Assert.Empty(editedSub.KeptLightingMaterials);
        var afterSub = EspNifWriter.ListShaderLinks(editedSub.Bytes);
        Assert.Single(afterSub);
        Assert.Equal("BSEffectShaderProperty", afterSub[0].ShaderType);
        Assert.Equal(-1, afterSub[0].SkinRef);
        Assert.EndsWith("g_test.bgem", afterSub[0].Material, StringComparison.OrdinalIgnoreCase);

        var beforeSkin = EspNifWriter.ListShaderLinks(skinned);
        var editedSkin = EspNifWriter.ApplyItemGlow(skinned, OneMaterial, "none");
        Assert.Null(editedSkin.Error);
        Assert.Equal(1, editedSkin.ShadersConverted);
        Assert.Empty(editedSkin.KeptLightingMaterials);
        Assert.False(editedSkin.BeamAttached);

        var afterSkin = EspNifWriter.ListShaderLinks(editedSkin.Bytes);
        Assert.Single(afterSkin);
        Assert.Equal(beforeSkin[0].ShaderBlock, afterSkin[0].ShaderBlock);
        Assert.Equal(0, afterSkin[0].SkinRef);
        Assert.Equal("BSEffectShaderProperty", afterSkin[0].ShaderType);
        Assert.Equal(-1, afterSkin[0].ShaderController);
        Assert.EndsWith("g_test.bgem", afterSkin[0].Material, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Solid_clears_shader_controller_on_convert()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1, shaderController: 0);
        var before = EspNifWriter.ListShaderLinks(nif);
        Assert.Single(before);
        Assert.Equal(0, before[0].ShaderController);
        Assert.Equal("BSLightingShaderProperty", before[0].ShaderType);

        var edited = EspNifWriter.ApplyItemGlow(nif, OneMaterial, "none");
        Assert.Null(edited.Error);
        Assert.Equal(1, edited.ShadersConverted);
        Assert.Empty(edited.KeptLightingMaterials);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes, out var err), err);
        Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(edited.Bytes, out err), err);

        var after = EspNifWriter.ListShaderLinks(edited.Bytes);
        Assert.Single(after);
        Assert.Equal(before[0].ShapeBlock, after[0].ShapeBlock);
        Assert.Equal(before[0].ShaderBlock, after[0].ShaderBlock);
        Assert.Equal(-1, after[0].SkinRef);
        Assert.Equal("BSEffectShaderProperty", after[0].ShaderType);
        Assert.Equal(-1, after[0].ShaderController);
        Assert.EndsWith("g_test.bgem", after[0].Material, StringComparison.OrdinalIgnoreCase);

        var afterChildren = EspNifWriter.ListNodeChildren(edited.Bytes, 0);
        Assert.Contains(before[0].ShapeBlock, afterChildren);
        Assert.Single(afterChildren);
    }

    [Fact]
    public void Player_vendor_editor_ids_match_stash_machines_only()
    {
        Assert.True(EspCatalogBuilder.IsPlayerVendorEditorId("ATX_WorkshopPlayerVendingMachine_Tipsy"));
        Assert.True(EspCatalogBuilder.IsPlayerVendorEditorId("SCORE_S19_WorkshopPlayerVendingMachine_MODUSTerminal"));
        Assert.True(EspCatalogBuilder.IsPlayerVendorEditorId("ATX_PlayerVendingStation_RedRocket_Stg1"));
        Assert.False(EspCatalogBuilder.IsPlayerVendorEditorId("SCORE_S1_ATX_CAMP_Collector_ChickenCoop_GoldVendor"));
        Assert.False(EspCatalogBuilder.IsPlayerVendorEditorId("SCORE_S21_Lights_Wall_NeonSigns_02"));
        Assert.False(EspCatalogBuilder.IsPlayerVendorEditorId("SCORE_S22_SarsaparillaMachine"));
        Assert.False(EspCatalogBuilder.IsPlayerVendorEditorId("LGV01_VendingMachine"));

        Assert.True(EspCatalogBuilder.IsCampBuildableEditorId("ATX_Workshop_Slocum_Joe_Vending_Protectron"));
        Assert.True(EspCatalogBuilder.IsCampBuildableEditorId("atx_workshop_nukacola_bartender_vending_protectron"));
        Assert.False(EspCatalogBuilder.IsCampBuildableEditorId("DLC04_NukaColaVendingMachine"));
        Assert.False(EspCatalogBuilder.IsCampBuildableEditorId("AutoDispenserMed"));
        Assert.False(EspCatalogBuilder.IsCampBuildableEditorId("ATX_PlayerVendingStation_RedRocket_Stg1"));
    }

    [Fact]
    public void Bgsm_with_emittance_off_tints_by_inserting_emit_color()
    {
        if (!TryGameRoot(out string root))
            return;

        AppPaths.GamePath = root;
        Assert.True(EspMeshResolver.TryReadMaterial(
            "materials/atx/workshop/atx_vendorbot/atx_vendorbot_torso.bgsm", out var bgsm, out _),
            "Vendor bot torso material was not in the archives.");

        int beforeLen = bgsm.Length;
        Assert.True(EspMaterialWriter.TryPrepareOriginal(
            bgsm, 1f, 0f, 0f, strength: 2f, throughWalls: true,
            out var prepared, out var err), err);
        Assert.True(prepared.Length == beforeLen || prepared.Length == beforeLen + 12,
            $"unexpected length {prepared.Length} from {beforeLen}");
        Assert.Equal(0, prepared[EspMaterialWriter.ZBufferWriteOffset]);
        Assert.Equal(0, prepared[EspMaterialWriter.ZBufferTestOffset]);

        // Re-tint the prepared file; emit is now on so length must stay put.
        Assert.True(EspMaterialWriter.TryPrepareOriginal(
            prepared, 0f, 1f, 0f, strength: 1.5f, throughWalls: false,
            out var again, out err), err);
        Assert.Equal(prepared.Length, again.Length);
    }

    [Theory]
    [InlineData("beam")]
    [InlineData("arrow")]
    [InlineData("icon")]
    [InlineData("letter")]
    public void Marker_request_adds_a_shape_with_normals(string marker)
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var before = EspNifWriter.ListShaderLinks(nif);
        var edited = EspNifWriter.ApplyItemGlow(nif, OneMaterial, marker, outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem");
        Assert.Null(edited.Error);
        Assert.True(edited.BeamAttached);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes, out var err), err);
        Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(edited.Bytes, out err), err);

        var after = EspNifWriter.ListShaderLinks(edited.Bytes);
        // Body converted in place + marker shape.
        Assert.Equal(2, after.Count);
        Assert.Equal(before[0].ShaderBlock, after[0].ShaderBlock);
        Assert.Equal(-1, after[0].SkinRef);
        Assert.Equal("BSEffectShaderProperty", after[0].ShaderType);
        Assert.EndsWith("g_test.bgem", after[0].Material, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("BSEffectShaderProperty", after[1].ShaderType);
        Assert.Equal(-1, after[1].SkinRef);
        Assert.Contains("m_test.bgem", after[1].Material, StringComparison.OrdinalIgnoreCase);
        // Marker hangs under an esp_marker NiNode on the root (spin uses an esp_spin child).
        var rootKids = EspNifWriter.ListNodeChildren(edited.Bytes!, 0);
        Assert.Contains(rootKids, node => NodeOwnsShape(edited.Bytes!, node, after[1].ShapeBlock));
    }

    [Fact]
    public void Outline_keeps_lighting_and_adds_hard_edge_strips()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var before = EspNifWriter.ListShaderLinks(nif);
        Assert.Single(before);
        Assert.Equal("BSLightingShaderProperty", before[0].ShaderType);

        var edited = EspNifWriter.ApplyItemGlow(nif, OneMaterial, "none", outlineRim: true);
        Assert.Null(edited.Error);
        Assert.Equal(1, edited.ShadersConverted);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes, out var err), err);
        Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(edited.Bytes, out err), err);

        var after = EspNifWriter.ListShaderLinks(edited.Bytes);
        Assert.Equal(2, after.Count);
        Assert.Equal(before[0].ShaderBlock, after[0].ShaderBlock);
        Assert.Equal("BSLightingShaderProperty", after[0].ShaderType);
        Assert.Equal("BSEffectShaderProperty", after[1].ShaderType);
        Assert.Equal(-1, after[1].SkinRef);
        Assert.EndsWith("g_test.bgem", after[1].Material, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(EspNifWriter.ListNodeChildren(edited.Bytes, 0), c => c == after[1].ShapeBlock);
        // Box: 12 creases × 2 strips = 24 strips → 96 verts / 48 tris.
        Assert.True(TryReadTriShapeVerticesFromNif(edited.Bytes, after[0].ShapeBlock, out var bodyPos, out int bodyTris));
        Assert.True(TryReadTriShapeVerticesFromNif(edited.Bytes, after[1].ShapeBlock, out var stripPos, out int stripTris));
        Assert.Equal(8, bodyPos.Length / 3);
        Assert.Equal(12, bodyTris);
        Assert.Equal(96, stripPos.Length / 3);
        Assert.Equal(48, stripTris);
    }

    [Fact]
    public void Outline_copies_source_shape_scale_onto_edge_strips()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var before = EspNifWriter.ListShaderLinks(nif);
        Assert.True(TryExtractShapeBlock(nif, before[0].ShapeBlock, out var body));
        Assert.True(EspNifWriter.TrySetShapeScale(body, 0.01f));
        // Rewrite the nif with the scaled body shape.
        Assert.True(TryReplaceShapeBlock(nif, before[0].ShapeBlock, body, out var scaledNif));

        var edited = EspNifWriter.ApplyItemGlow(scaledNif, OneMaterial, "none", outlineRim: true);
        Assert.Null(edited.Error);
        Assert.Equal(1, edited.ShadersConverted);
        var after = EspNifWriter.ListShaderLinks(edited.Bytes);
        Assert.Equal(2, after.Count);
        Assert.True(TryExtractShapeBlock(edited.Bytes!, after[0].ShapeBlock, out var bodyOut));
        Assert.True(TryExtractShapeBlock(edited.Bytes!, after[1].ShapeBlock, out var stripOut));
        Assert.True(EspNifWriter.TryReadShapeScale(bodyOut, out float bodyScale));
        Assert.True(EspNifWriter.TryReadShapeScale(stripOut, out float stripScale));
        Assert.Equal(0.01f, bodyScale, 5);
        Assert.Equal(0.01f, stripScale, 5);
        Assert.True(TryReadTriShapeVerticesFromNif(edited.Bytes!, after[1].ShapeBlock, out var stripPos, out int stripTris));
        Assert.Equal(96, stripPos.Length / 3);
        Assert.Equal(48, stripTris);
    }

    private static float ExtentOf(float[] positions)
    {
        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
        for (int i = 0; i + 2 < positions.Length; i += 3)
        {
            minX = Math.Min(minX, positions[i]); maxX = Math.Max(maxX, positions[i]);
            minY = Math.Min(minY, positions[i + 1]); maxY = Math.Max(maxY, positions[i + 1]);
            minZ = Math.Min(minZ, positions[i + 2]); maxZ = Math.Max(maxZ, positions[i + 2]);
        }
        return Math.Max(maxX - minX, Math.Max(maxY - minY, maxZ - minZ));
    }

    [Fact]
    public void Outline_keeps_skin_on_edge_strips()
    {
        byte[] skinned = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: 0);

        var fill = EspNifWriter.ApplyItemGlow(skinned, OneMaterial, "none", outlineRim: false);
        Assert.Null(fill.Error);
        Assert.Equal(1, fill.ShadersConverted);
        Assert.Empty(fill.KeptLightingMaterials);
        var fillLinks = EspNifWriter.ListShaderLinks(fill.Bytes);
        Assert.Single(fillLinks);
        Assert.Equal("BSEffectShaderProperty", fillLinks[0].ShaderType);
        Assert.Equal(0, fillLinks[0].SkinRef);

        var outline = EspNifWriter.ApplyItemGlow(skinned, OneMaterial, "none", outlineRim: true);
        Assert.Null(outline.Error);
        Assert.Equal(1, outline.ShadersConverted);
        Assert.Empty(outline.KeptLightingMaterials);
        var outlineLinks = EspNifWriter.ListShaderLinks(outline.Bytes);
        Assert.Equal(2, outlineLinks.Count);
        Assert.Equal("BSLightingShaderProperty", outlineLinks[0].ShaderType);
        Assert.Equal(0, outlineLinks[0].SkinRef);
        Assert.Equal("BSEffectShaderProperty", outlineLinks[1].ShaderType);
        // Fixture uses a fake skin index (no BSSkin::Instance), so strips keep ref 0.
        Assert.Equal(0, outlineLinks[1].SkinRef);
        Assert.EndsWith("g_test.bgem", outlineLinks[1].Material, StringComparison.OrdinalIgnoreCase);
        Assert.True(TryReadTriShapeVerticesFromNif(outline.Bytes!, outlineLinks[1].ShapeBlock, out var stripPos, out int stripTris));
        Assert.Equal(96, stripPos.Length / 3);
        Assert.Equal(48, stripTris);
    }

    [Fact]
    public void Icon_marker_uses_fo76_vertex_desc_and_stands_on_z()
    {
        byte[] shape = EspMarkerFactory.BuildMarkerTriShape("icon", 0, 2, 155, baseZ: 0f, tz: 216f);
        Assert.True(EspMarkerFactory.TryReadVertexDesc(shape, 155, out ulong desc, out _));
        int stride = (int)((desc & 0xF) * 4);
        int uvOff = (int)(((desc >> 8) & 0xF) * 4);
        int nrmOff = (int)(((desc >> 16) & 0xF) * 4);
        // PintSize Arrow layout: half-float stride 20, tangent, no FULLPREC.
        Assert.Equal(EspMarkerFactory.Fo76VertexStride, stride);
        Assert.Equal(20, stride);
        Assert.Equal(EspMarkerFactory.Fo76UvOffset, uvOff);
        Assert.Equal(EspMarkerFactory.Fo76NormalOffset, nrmOff);
        Assert.Equal(EspMarkerFactory.Fo76TangentOffset, (int)(((desc >> 20) & 0xF) * 4));
        Assert.Equal(0ul, (desc >> 54) & 1ul);
        Assert.Equal(EspMarkerFactory.BuildVertexDesc(true), desc);
        Assert.Equal(0x0001B00000430205ul, desc);

        Assert.True(TryReadTriShapeVertices(shape, 155, out var positions, out int triCount));
        Assert.Equal(4, positions.Length / 3);
        Assert.Equal(2, triCount);
        // Local verts sit on Z; translation carries the height above the mesh.
        for (int i = 0; i < positions.Length; i += 3)
            Assert.True(positions[i + 2] >= -0.01f, $"vertex Z {positions[i + 2]} should be upright");
    }

    [Fact]
    public void Rim_byte_copies_lit_shape_keeping_desc_and_alpha()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var before = EspNifWriter.ListShaderLinks(nif);
        Assert.True(TryExtractShapeBlock(nif, before[0].ShapeBlock, out var body));
        Assert.True(EspMarkerFactory.TryReadVertexDesc(body, 155, out ulong bodyDesc, out _));
        Assert.True(TryReadShapeAlphaRef(body, 155, out int bodyAlpha));

        var edited = EspNifWriter.ApplyItemGlow(nif, OneMaterial, "none", rimGlow: true);
        Assert.Null(edited.Error);
        Assert.Equal(1, edited.ShadersConverted);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes!, out var err), err);
        Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(edited.Bytes!, out err), err);

        var after = EspNifWriter.ListShaderLinks(edited.Bytes!);
        Assert.Equal(2, after.Count);
        Assert.Equal("BSLightingShaderProperty", after[0].ShaderType);
        Assert.Equal("BSEffectShaderProperty", after[1].ShaderType);
        Assert.True(TryExtractShapeBlock(edited.Bytes!, after[1].ShapeBlock, out var rim));
        Assert.True(EspMarkerFactory.TryReadVertexDesc(rim, 155, out ulong rimDesc, out int descOff));
        Assert.Equal(bodyDesc, rimDesc);
        Assert.True(TryReadShapeAlphaRef(rim, 155, out int rimAlpha));
        Assert.Equal(bodyAlpha, rimAlpha);
        uint tris = BitConverter.ToUInt32(rim, descOff + 8);
        ushort verts = BitConverter.ToUInt16(rim, descOff + 12);
        uint dataSize = BitConverter.ToUInt32(rim, descOff + 14);
        int stride = (int)((rimDesc & 0xF) * 4);
        Assert.Equal((uint)(verts * stride + tris * 6), dataSize);
        Assert.Equal(body.Length, rim.Length);
        Assert.Contains(EspNifWriter.ListNodeChildren(edited.Bytes!, 0), c => c == after[1].ShapeBlock);
    }

    [Fact]
    public void Rim_preserves_subindex_tail_and_clones_skin()
    {
        byte[] sub = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSSubIndexTriShape", skinRef: -1);
        var editedSub = EspNifWriter.ApplyItemGlow(sub, OneMaterial, "none", rimGlow: true);
        Assert.Null(editedSub.Error);
        Assert.Equal(1, editedSub.ShadersConverted);
        var subLinks = EspNifWriter.ListShaderLinks(editedSub.Bytes!);
        Assert.Equal(2, subLinks.Count);
        Assert.True(TryExtractShapeBlock(sub, subLinks[0].ShapeBlock, out var src));
        Assert.True(TryExtractShapeBlock(editedSub.Bytes!, subLinks[1].ShapeBlock, out var copy));
        Assert.Equal(src.Length, copy.Length);

        if (!TryGameRoot(out string root))
            return;
        AppPaths.GamePath = root;
        const string mesh = "meshes/atx/workshop/atx_vendorbot/atx_vendorbot.nif";
        Assert.True(EspMeshResolver.TryReadMesh(mesh, out var nif, out _), mesh);
        var before = EspNifWriter.ListShaderLinks(nif);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in before)
        {
            if (string.IsNullOrWhiteSpace(link.Material)) continue;
            map[link.Material] = @"materials\f76manager\esp\r_bot.bgem";
        }

        var edited = EspNifWriter.ApplyItemGlow(nif, map, "none", rimGlow: true);
        Assert.Null(edited.Error);
        Assert.True(edited.ShadersConverted > 0);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes!, out var err), err);
        Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(edited.Bytes!, out err), err);
        var after = EspNifWriter.ListShaderLinks(edited.Bytes!);
        var bodySkins = before.Where(l => l.SkinRef != -1).Select(l => l.SkinRef).ToHashSet();
        Assert.Contains(after.Skip(before.Count), l =>
            l.ShaderType == "BSEffectShaderProperty" &&
            l.SkinRef != -1 &&
            !bodySkins.Contains(l.SkinRef));
    }

    [Fact]
    public void Rim_bgem_has_falloff_additive_diffuse_only()
    {
        var opt = new EspMaterialWriter.GlowOptions
        {
            R = 0.918f, G = 0.714f, B = 0f,
            Alpha = 0.5f, ColorScale = 4f,
            ThroughWalls = true, TwoSided = true,
            Falloff = true, FalloffColor = false,
            FalloffStartAngle = 0.3f, FalloffStopAngle = 0f,
            FalloffStartOpacity = 0f, FalloffStopOpacity = 1f,
            DiffuseOnly = true, Additive = true,
            FlatColor = false
        };
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(null, opt, out var painted, out var err), err);
        Assert.True(EspMaterialWriter.TryReadGlowPaint(painted, out _, out _, out _, out float alpha, out bool depth, out _, out err), err);
        Assert.False(depth);
        Assert.Equal(0.5f, alpha, 2);
        Assert.Equal(0, BitConverter.ToInt32(painted, 37)); // dst blend One (additive)
        Assert.Equal(0, painted[EspMaterialWriter.ZBufferWriteOffset]);
        Assert.Equal(0, painted[EspMaterialWriter.ZBufferTestOffset]);
    }

    [Theory]
    [InlineData("meshes/landscape/plants/bloodleaf01.nif", EspBuilder.ItemFacingOpacity)]
    [InlineData("meshes/actors/deathclaw/deathclaw.nif", 0f)]
    public void Rim_stays_visible_on_items_that_face_the_player(string mesh, float facing)
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        string work = Path.Combine(Path.GetTempPath(), "f76esp_rimfacing_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var look = new EspLook { Mode = "rim", Marker = "none" };
            var outcome = EspBuilder.ProcessMesh(mesh, nif, look, work, written);
            Assert.True(outcome.Ok, outcome.SkipReason);

            byte[] bgem = File.ReadAllBytes(Path.Combine(work, Assert.Single(written)));
            Assert.True(TryFindFalloffParams(bgem, out float start, out float stop, out float startOpacity, out float stopOpacity));
            Assert.Equal(0.3f, start, 3);
            Assert.Equal(0f, stop, 3);
            Assert.Equal(facing, startOpacity, 3);
            Assert.Equal(1f, stopOpacity, 3);

            // Same texture and look in one pack: the item and the creature need their own material.
            string other = facing > 0f ? "meshes/actors/test/test.nif" : "meshes/props/test.nif";
            Assert.True(EspBuilder.ProcessMesh(other, nif, look, work, written).Ok);
            Assert.Equal(2, written.Count);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    [Fact]
    public void Marker_node_identity_shape_and_spin_blocks()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        // Letters may spin; arrows stay static (PintSize style).
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "letter", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerText: "A",
            markerSpin: true);
        Assert.Null(edited.Error);
        Assert.True(edited.BeamAttached);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes!, out var err), err);

        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        Assert.Equal(2, links.Count);
        Assert.True(TryExtractShapeBlock(edited.Bytes!, links[1].ShapeBlock, out var shape));
        // Shape sits at identity under the spin wrapper.
        Assert.Equal(0f, BitConverter.ToSingle(shape, 16));
        Assert.Equal(0f, BitConverter.ToSingle(shape, 20));
        Assert.Equal(0f, BitConverter.ToSingle(shape, 24));

        var rootKids = EspNifWriter.ListNodeChildren(edited.Bytes!, 0);
        int markerNode = rootKids.First(n => NodeOwnsShape(edited.Bytes!, n, links[1].ShapeBlock));
        Assert.True(TryExtractShapeBlock(edited.Bytes!, markerNode, out var markerBlk));
        Assert.Equal(-1, BitConverter.ToInt32(markerBlk, 8)); // placement node has no controller

        var markerKids = EspNifWriter.ListNodeChildren(edited.Bytes!, markerNode);
        Assert.Single(markerKids);
        int spinNode = markerKids[0];
        Assert.True(TryGetBlockType(edited.Bytes!, spinNode, out string spinType));
        Assert.Equal("NiNode", spinType);
        Assert.True(TryExtractShapeBlock(edited.Bytes!, spinNode, out var spinBlk));
        // Identity transform on esp_spin.
        Assert.Equal(0f, BitConverter.ToSingle(spinBlk, 16));
        Assert.Equal(0f, BitConverter.ToSingle(spinBlk, 20));
        Assert.Equal(0f, BitConverter.ToSingle(spinBlk, 24));
        Assert.Equal(1f, BitConverter.ToSingle(spinBlk, 28)); // R0
        int ctrl = BitConverter.ToInt32(spinBlk, 8);
        Assert.True(ctrl >= 0);

        // Controller 30, interpolator 36, data ~120+
        Assert.True(TryGetBlockSize(edited.Bytes!, ctrl, out int ctrlSize));
        Assert.Equal(30, ctrlSize);
        Assert.True(TryGetBlockSize(edited.Bytes!, ctrl + 1, out int interpSize));
        Assert.Equal(36, interpSize);
        Assert.True(TryExtractShapeBlock(edited.Bytes!, ctrl + 1, out var interp));
        // Vanilla unset sentinels: -FLT_MAX for T/R, scale = 1 (never +FLT_MAX).
        for (int i = 0; i < 7; i++)
            Assert.Equal(-float.MaxValue, BitConverter.ToSingle(interp, i * 4));
        Assert.Equal(1f, BitConverter.ToSingle(interp, 28));
        Assert.True(TryGetBlockSize(edited.Bytes!, ctrl + 2, out int dataSize));
        Assert.True(dataSize >= 100, $"spin data size {dataSize}");

        Assert.True(EspNifWriter.TryReadEspMarkerNode(
            edited.Bytes!, out _, out _, out _, out _, out bool hasSpin));
        Assert.True(hasSpin);
    }

    [Fact]
    public void Arrow_marker_never_gets_spin_controller()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "arrow", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerSpin: true);
        Assert.Null(edited.Error);
        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        var rootKids = EspNifWriter.ListNodeChildren(edited.Bytes!, 0);
        int markerNode = rootKids.First(n =>
            NodeOwnsShape(edited.Bytes!, n, links[^1].ShapeBlock));
        Assert.True(TryExtractShapeBlock(edited.Bytes!, markerNode, out var node));
        Assert.Equal(-1, BitConverter.ToInt32(node, 8));
    }

    [Fact]
    public void Rebuilt_nif_strings_have_no_trailing_nul()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(nif, OneMaterial, "arrow", markerSpin: false);
        Assert.Null(edited.Error);
        Assert.True(TryReadNifSizedStrings(edited.Bytes!, out var types, out var strings));
        Assert.All(types, t => Assert.False(t.Contains('\0'), $"type '{t}'"));
        Assert.All(strings, s => Assert.False(s.Contains('\0'), $"string '{s}'"));
        Assert.Contains(types, t => t == "BSTriShape");
        Assert.Contains(strings, s => s.Contains("esp_arrow", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Outline_main_edges_box_12_pyramid_8()
    {
        float[] box =
        {
            -64, -64, -64,  64, -64, -64,  64,  64, -64, -64,  64, -64,
            -64, -64,  64,  64, -64,  64,  64,  64,  64, -64,  64,  64
        };
        uint[] boxIdx =
        {
            0,1,2, 0,2,3, 4,6,5, 4,7,6,
            0,4,5, 0,5,1, 1,5,6, 1,6,2,
            2,6,7, 2,7,3, 3,7,4, 3,4,0
        };
        Assert.True(EspNifWriter.TryCountOutlineHardEdges(box, boxIdx, out int boxEdges));
        Assert.Equal(12, boxEdges);

        // Square pyramid: 4 base + 4 to apex = 8 (base diagonal is coplanar, dropped).
        float[] pyr =
        {
            -50, -50, 0,  50, -50, 0,  50, 50, 0, -50, 50, 0,
            0, 0, 100
        };
        uint[] pyrIdx =
        {
            0, 1, 2, 0, 2, 3,
            0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4
        };
        Assert.True(EspNifWriter.TryCountOutlineHardEdges(pyr, pyrIdx, out int pyrEdges));
        Assert.Equal(8, pyrEdges);
    }

    [Fact]
    public void Outline_box_with_button_still_12()
    {
        // Big box + tiny button cube (detail edges must drop).
        var pos = new List<float>
        {
            -64, -64, -64,  64, -64, -64,  64,  64, -64, -64,  64, -64,
            -64, -64,  64,  64, -64,  64,  64,  64,  64, -64,  64,  64
        };
        var idx = new List<uint>
        {
            0,1,2, 0,2,3, 4,6,5, 4,7,6,
            0,4,5, 0,5,1, 1,5,6, 1,6,2,
            2,6,7, 2,7,3, 3,7,4, 3,4,0
        };
        float s = 3f;
        float cx = 0, cy = 0, cz = 70;
        int b = 8;
        pos.AddRange(new float[]
        {
            cx - s, cy - s, cz - s,  cx + s, cy - s, cz - s,  cx + s, cy + s, cz - s,  cx - s, cy + s, cz - s,
            cx - s, cy - s, cz + s,  cx + s, cy - s, cz + s,  cx + s, cy + s, cz + s,  cx - s, cy + s, cz + s
        });
        idx.AddRange(new uint[]
        {
            (uint)(b+0),(uint)(b+1),(uint)(b+2), (uint)(b+0),(uint)(b+2),(uint)(b+3),
            (uint)(b+4),(uint)(b+6),(uint)(b+5), (uint)(b+4),(uint)(b+7),(uint)(b+6),
            (uint)(b+0),(uint)(b+4),(uint)(b+5), (uint)(b+0),(uint)(b+5),(uint)(b+1),
            (uint)(b+1),(uint)(b+5),(uint)(b+6), (uint)(b+1),(uint)(b+6),(uint)(b+2),
            (uint)(b+2),(uint)(b+6),(uint)(b+7), (uint)(b+2),(uint)(b+7),(uint)(b+3),
            (uint)(b+3),(uint)(b+7),(uint)(b+4), (uint)(b+3),(uint)(b+4),(uint)(b+0)
        });
        Assert.True(EspNifWriter.TryCountOutlineHardEdges(pos.ToArray(), idx.ToArray(), out int edges));
        Assert.Equal(12, edges);
    }

    [Fact]
    public void Outline_edges_lie_on_real_mesh_edges()
    {
        float[] box =
        {
            -64, -64, -64,  64, -64, -64,  64,  64, -64, -64,  64, -64,
            -64, -64,  64,  64, -64,  64,  64,  64,  64, -64,  64,  64
        };
        uint[] boxIdx =
        {
            0,1,2, 0,2,3, 4,6,5, 4,7,6,
            0,4,5, 0,5,1, 1,5,6, 1,6,2,
            2,6,7, 2,7,3, 3,7,4, 3,4,0
        };
        Assert.True(EspNifWriter.TryGetOutlineHardEdges(box, boxIdx, 0f, out var segs));
        var meshEdges = new HashSet<(int, int)>();
        var usedVerts = new HashSet<int>();
        for (int t = 0; t + 2 < boxIdx.Length; t += 3)
        {
            void Add(uint a, uint b)
            {
                int i = (int)a, j = (int)b;
                usedVerts.Add(i); usedVerts.Add(j);
                meshEdges.Add(i < j ? (i, j) : (j, i));
            }
            Add(boxIdx[t], boxIdx[t + 1]);
            Add(boxIdx[t + 1], boxIdx[t + 2]);
            Add(boxIdx[t + 2], boxIdx[t]);
        }
        Assert.NotEmpty(segs);
        foreach (var (a, b) in segs)
        {
            Assert.True(usedVerts.Contains(a) && usedVerts.Contains(b),
                $"outline ends ({a},{b}) must be real mesh verts");
            var key = a < b ? (a, b) : (b, a);
            Assert.True(meshEdges.Contains(key), $"outline segment ({a},{b}) is not a mesh edge");
        }
    }

    [Fact]
    public void Outline_cylinder_keeps_both_rim_loops()
    {
        // Open cylinder (no caps): top and bottom rims are open-edge loops.
        const int sides = 16;
        const float r = 40f, h = 80f;
        var pos = new List<float>();
        var idx = new List<uint>();
        for (int i = 0; i < sides; i++)
        {
            float a = i * (MathF.PI * 2f / sides);
            float x = r * MathF.Cos(a), y = r * MathF.Sin(a);
            pos.Add(x); pos.Add(y); pos.Add(0);
            pos.Add(x); pos.Add(y); pos.Add(h);
        }
        for (int i = 0; i < sides; i++)
        {
            uint b0 = (uint)(i * 2);
            uint t0 = b0 + 1;
            uint b1 = (uint)(((i + 1) % sides) * 2);
            uint t1 = b1 + 1;
            idx.Add(b0); idx.Add(b1); idx.Add(t1);
            idx.Add(b0); idx.Add(t1); idx.Add(t0);
        }
        Assert.True(EspNifWriter.TryGetOutlineHardEdges(pos.ToArray(), idx.ToArray(), 0f, out var segs));
        // Two rims × sides segments; verticals may also crease depending on normals.
        Assert.True(segs.Count >= sides * 2,
            $"expected ≥ {sides * 2} rim segments, got {segs.Count}");
        int onBottom = 0, onTop = 0;
        foreach (var (a, b) in segs)
        {
            float za = pos[a * 3 + 2], zb = pos[b * 3 + 2];
            if (MathF.Abs(za) < 0.01f && MathF.Abs(zb) < 0.01f) onBottom++;
            if (MathF.Abs(za - h) < 0.01f && MathF.Abs(zb - h) < 0.01f) onTop++;
        }
        Assert.Equal(sides, onBottom);
        Assert.Equal(sides, onTop);
    }

    [Fact]
    public void Outline_no_segment_longer_than_source_mesh_edge()
    {
        float[] box =
        {
            -64, -64, -64,  64, -64, -64,  64,  64, -64, -64,  64, -64,
            -64, -64,  64,  64, -64,  64,  64,  64,  64, -64,  64,  64
        };
        uint[] boxIdx =
        {
            0,1,2, 0,2,3, 4,6,5, 4,7,6,
            0,4,5, 0,5,1, 1,5,6, 1,6,2,
            2,6,7, 2,7,3, 3,7,4, 3,4,0
        };
        float maxMesh = 0f;
        for (int t = 0; t + 2 < boxIdx.Length; t += 3)
        {
            void Edge(uint ia, uint ib)
            {
                int a = (int)ia, b = (int)ib;
                float dx = box[b * 3] - box[a * 3];
                float dy = box[b * 3 + 1] - box[a * 3 + 1];
                float dz = box[b * 3 + 2] - box[a * 3 + 2];
                float el = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                if (el > maxMesh) maxMesh = el;
            }
            Edge(boxIdx[t], boxIdx[t + 1]);
            Edge(boxIdx[t + 1], boxIdx[t + 2]);
            Edge(boxIdx[t + 2], boxIdx[t]);
        }
        Assert.True(EspNifWriter.TryGetOutlineHardEdges(box, boxIdx, 0f, out var segs));
        foreach (var (a, b) in segs)
        {
            float dx = box[b * 3] - box[a * 3];
            float dy = box[b * 3 + 1] - box[a * 3 + 1];
            float dz = box[b * 3 + 2] - box[a * 3 + 2];
            float el = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            Assert.True(el <= maxMesh + 0.01f,
                $"outline segment length {el} exceeds longest mesh edge {maxMesh}");
        }
    }

    [Fact]
    public void Marker_centers_above_mesh_using_height()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "arrow", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerHeight: 1.5f,
            markerSpin: false);
        Assert.Null(edited.Error);
        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        Assert.Equal(2, links.Count);
        Assert.True(TryExtractShapeBlock(edited.Bytes!, links[1].ShapeBlock, out var marker));
        // Shape is identity under the marker node; the node carries the offset.
        Assert.True(TryReadShapeTranslation(marker, out float stx, out float sty, out float stz));
        Assert.InRange(stx, -0.01f, 0.01f);
        Assert.InRange(sty, -0.01f, 0.01f);
        Assert.InRange(stz, -0.01f, 0.01f);
        Assert.True(TryReadMarkerNodeTranslation(edited.Bytes!, links[1].ShapeBlock,
            out float tx, out float ty, out float tz));
        Assert.InRange(tx, -1f, 1f);
        Assert.InRange(ty, -1f, 1f);
        // Box top 192 + tip clearance 32 → tip sits just above the mesh.
        Assert.InRange(tz, 221f, 228f);
        Assert.True(TryReadTriShapeVertices(marker, 155, out var tipLocal, out _));
        Assert.Equal(14, tipLocal.Length / 3); // flat chevron: 7+7 verts
        Assert.InRange(tipLocal[0], -0.5f, 0.5f); // tip on local X center
        Assert.InRange(tipLocal[2], -0.5f, 0.5f); // tip at local Z 0 (aims down)
        float maxLocalZ = float.MinValue;
        for (int i = 0; i < tipLocal.Length; i += 3)
            if (tipLocal[i + 2] > maxLocalZ) maxLocalZ = tipLocal[i + 2];
        Assert.InRange(maxLocalZ, 185f, 195f); // shaft up +Z ~127 × 1.5
        float arrowLen = ExtentOf(tipLocal);
        Assert.InRange(arrowLen, 185f, 195f); // ~127 × 1.5
    }

    [Fact]
    public void Marker_legacy_gap_fraction_becomes_default_scale()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "arrow", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerHeight: 0.15f, // old gap fraction → scale 1.5
            markerSpin: false);
        Assert.Null(edited.Error);
        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        Assert.True(TryExtractShapeBlock(edited.Bytes!, links[1].ShapeBlock, out var marker));
        Assert.True(TryReadTriShapeVertices(marker, 155, out var tipLocal, out _));
        Assert.InRange(ExtentOf(tipLocal), 185f, 195f);
        Assert.Equal(EspMarkerFactory.DefaultMarkerScale, EspMarkerFactory.NormalizeMarkerScale(0.15f));
    }

    [Fact]
    public void Marker_on_skinned_vendorbot_sits_above_posed_bones()
    {
        if (!TryGameRoot(out string root))
            return;
        AppPaths.GamePath = root;
        const string mesh = "meshes/atx/workshop/atx_vendorbot/atx_vendorbot.nif";
        Assert.True(EspMeshResolver.TryReadMesh(mesh, out var nif, out _), mesh);
        var before = EspNifWriter.ListShaderLinks(nif);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in before)
        {
            if (string.IsNullOrWhiteSpace(link.Material)) continue;
            map[link.Material] = @"materials\f76manager\esp\m_bot.bgem";
        }
        Assert.NotEmpty(map);

        var edited = EspNifWriter.ApplyItemGlow(
            nif, map, "arrow", outlineRim: true,
            markerMaterial: @"materials\f76manager\esp\m_bot.bgem",
            markerHeight: 1.5f,
            markerSpin: true);
        Assert.Null(edited.Error);
        Assert.True(edited.BeamAttached);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes!, out var err), err);

        Assert.True(EspNifWriter.TryMeasureSkinnedArrowAnchor(nif,
            out float torsoX, out float torsoY, out float boneZ, out float posedTop));
        // Posed skin must clear the joint cloud; tip uses that top + gap, not joint alone.
        Assert.True(posedTop > boneZ + 4f,
            $"posed skin top {posedTop} should clear highest joint {boneZ}");

        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        Assert.True(TryReadMarkerNodeTranslation(edited.Bytes!, links[^1].ShapeBlock,
            out float tx, out float ty, out float tz));
        Assert.InRange(tx, torsoX - 2f, torsoX + 2f);
        Assert.InRange(ty, torsoY - 2f, torsoY + 2f);
        Assert.InRange(tz, posedTop + EspMarkerFactory.DefaultMarkerGap - 2f,
            posedTop + EspMarkerFactory.DefaultMarkerGap + 2f);
        Assert.True(TryExtractShapeBlock(edited.Bytes!, links[^1].ShapeBlock, out var arrowShape));
        Assert.True(TryReadTriShapeVertices(arrowShape, 155, out var tipLocal, out _));
        Assert.InRange(tipLocal[0], -0.5f, 0.5f);
        Assert.InRange(tipLocal[2], -0.5f, 0.5f); // tip-down at local Z 0

        var rootKids = EspNifWriter.ListNodeChildren(edited.Bytes!, 0);
        int markerNode = rootKids.First(n =>
            NodeOwnsShape(edited.Bytes!, n, links[^1].ShapeBlock));
        Assert.True(TryExtractShapeBlock(edited.Bytes!, markerNode, out var node));
        Assert.Equal(-1, BitConverter.ToInt32(node, 8)); // arrow never spins
    }

    [Fact]
    public void Fishing_workbench_with_water_shader_builds_every_look()
    {
        if (!TryGameRoot(out string root))
            return;
        AppPaths.GamePath = root;
        const string mesh = "meshes/setdressing/workbenchfishing/fishingworkbench.nif";
        Assert.True(EspMeshResolver.TryReadMesh(mesh, out var nif, out _), mesh);

        string work = Path.Combine(Path.GetTempPath(), "f76esp_water_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            foreach (var mode in new[] { "outline", "rim", "fill" })
            {
                var look = new EspLook { Mode = mode, Marker = "arrow", MarkerSpin = true };
                var outcome = EspBuilder.ProcessMesh(mesh, nif, look, work,
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                Assert.True(outcome.Ok, $"{mode}: {outcome.SkipReason}");
                Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(outcome.Bytes!, out var err), err);
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    [Fact]
    public void Json_source_material_is_reported_not_tinted()
    {
        byte[] json = System.Text.Encoding.UTF8.GetBytes("{\r\n   \"bAlphaTest\" : false,\r\n   \"bAnisoLighting\" : false\r\n}");
        Assert.True(EspMaterialWriter.IsJsonMaterial(json));
        Assert.False(EspMaterialWriter.TryPrepareOriginal(json, 1, 0, 0, 1, false, out _, out var err));
        Assert.Equal(EspMaterialWriter.JsonMaterialError, err);
        Assert.False(EspMaterialWriter.IsJsonMaterial(System.Text.Encoding.ASCII.GetBytes("BGSM\u0002\0\0\0")));

        if (!TryGameRoot(out string root))
            return;
        AppPaths.GamePath = root;
        const string mesh = "meshes/atx/setdressing/atx_plushie_mrfuzzy_valentines/atx_plushie_mr.fuzzy_valentinesday.nif";
        Assert.True(EspMeshResolver.TryReadMesh(mesh, out var nif, out _), mesh);
        string work = Path.Combine(Path.GetTempPath(), "f76esp_json_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var outcome = EspBuilder.ProcessMesh(mesh, nif, new EspLook { Mode = "bright", Marker = "none" }, work,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Assert.True(outcome.BrightTintQueued);
            Assert.NotEmpty(outcome.BrightMaterialPaths);
            foreach (var mat in outcome.BrightMaterialPaths)
            {
                Assert.True(EspMeshResolver.TryReadMaterial(mat, out var bytes, out _), mat);
                Assert.True(EspMaterialWriter.IsJsonMaterial(bytes), mat);
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    [Fact]
    public void Beam_anchors_at_base_and_reaches_sky()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "beam", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerHeight: 0.5f,
            markerSpin: false);
        Assert.Null(edited.Error);
        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        Assert.True(TryExtractShapeBlock(edited.Bytes!, links[^1].ShapeBlock, out var marker));
        Assert.True(TryReadMarkerNodeTranslation(edited.Bytes!, links[^1].ShapeBlock,
            out _, out _, out float tz));
        // Fixture minZ = -64.
        Assert.InRange(tz, -70f, -58f);
        Assert.True(TryReadTriShapeVertices(marker, 155, out var beamPos, out _));
        float minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 2; i < beamPos.Length; i += 3)
        {
            minZ = Math.Min(minZ, beamPos[i]);
            maxZ = Math.Max(maxZ, beamPos[i]);
        }
        Assert.True(maxZ - minZ >= EspMarkerFactory.BeamHeight - 1f, $"beam height {maxZ - minZ} should reach {EspMarkerFactory.BeamHeight}");
    }

    [Fact]
    public void Letter_centers_on_item_aabb_middle()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "letter", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerText: "A",
            markerHeight: 0.9f, // scale sizes the glyph; letters stay AABB-centered
            markerSpin: false);
        Assert.Null(edited.Error);
        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        Assert.True(TryReadMarkerNodeTranslation(edited.Bytes!, links[^1].ShapeBlock,
            out float tx, out float ty, out float tz));
        Assert.InRange(tx, -1f, 1f);
        Assert.InRange(ty, -1f, 1f);
        // Fixture middle Z = 64; letterH = 34 * 0.9 → tz ≈ 64 - 15.3 ≈ 48.7
        Assert.InRange(tz, 40f, 55f);
    }

    [Fact]
    public void Icon_marker_uses_generated_glyph_under_marker_node()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "icon", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerSpin: false);
        Assert.Null(edited.Error);
        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        Assert.Equal(2, links.Count);
        Assert.True(TryReadTriShapeVerticesFromNif(edited.Bytes!, links[1].ShapeBlock, out var icon, out _));
        Assert.Equal(4, icon.Length / 3); // generated card glyph
        Assert.True(TryExtractShapeBlock(edited.Bytes!, links[1].ShapeBlock, out var shape));
        Assert.True(TryReadShapeTranslation(shape, out float tx, out float ty, out float tz));
        Assert.InRange(tx, -0.01f, 0.01f);
        Assert.InRange(ty, -0.01f, 0.01f);
        Assert.InRange(tz, -0.01f, 0.01f);
    }

    [Fact]
    public void BuildGeometryTriShape_rejects_over_65535_verts()
    {
        const int verts = EspMarkerFactory.MaxTriShapeVertices + 10;
        var positions = new float[verts * 3];
        var indices = new uint[(verts - 2) * 3];
        for (int v = 0; v < verts; v++)
        {
            positions[v * 3] = v % 100;
            positions[v * 3 + 1] = v / 100;
            positions[v * 3 + 2] = 0;
        }
        for (int t = 0; t < verts - 2; t++)
        {
            indices[t * 3] = 0;
            indices[t * 3 + 1] = (uint)(t + 1);
            indices[t * 3 + 2] = (uint)(t + 2);
        }
        byte[] shape = EspMarkerFactory.BuildGeometryTriShape(
            0, 1, positions, indices, bsVersion: 155);
        Assert.Empty(shape);
    }

    [Fact]
    public void Icon_marker_caps_under_65535_when_mesh_is_huge()
    {
        // Two dense shapes (~35k verts each) would merge past 65k without the cap.
        byte[] nif = EspMarkerFactory.CreateDenseMultiShapeFixture(
            @"materials\setdressing\test.bgsm", shapeCount: 2, vertsPerShape: 35000);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "icon", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem");
        Assert.Null(edited.Error);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes!, out var err), err);
        Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(edited.Bytes!, out err), err);
        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        Assert.True(links.Count >= 3, "two bodies + icon");
        Assert.True(TryReadTriShapeVerticesFromNif(edited.Bytes!, links[^1].ShapeBlock, out var icon, out int iconTris));
        int iconVerts = icon.Length / 3;
        Assert.True(iconVerts <= 60000, $"icon verts {iconVerts} must stay under soft cap");
        Assert.True(iconVerts <= EspMarkerFactory.MaxTriShapeVertices);
        Assert.True(iconTris > 0);
    }

    [Fact]
    public void Letter_row_widens_with_text()
    {
        var shortGeo = EspMarkerFactory.BuildLetterTextGeometry("A", meshExtent: 100f);
        var longGeo = EspMarkerFactory.BuildLetterTextGeometry("ABCDEF", meshExtent: 100f);
        Assert.True(ExtentX(longGeo.Positions) > ExtentX(shortGeo.Positions) + 20f,
            $"longer text must be wider ({ExtentX(longGeo.Positions)} vs {ExtentX(shortGeo.Positions)})");

        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "letter", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerText: "HI");
        Assert.Null(edited.Error);
        Assert.True(edited.BeamAttached);
        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        Assert.True(TryReadTriShapeVerticesFromNif(edited.Bytes!, links[^1].ShapeBlock, out var letterPos, out _));
        Assert.True(letterPos.Length / 3 > 4, "typed letters use glyph strokes, not a blank card");
    }

    [Fact]
    public void Letter_marker_gap_and_offset_move_placement()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);

        float NodeZ(float gap, float ox = 0f, float oy = 0f, float oz = 0f)
        {
            var edited = EspNifWriter.ApplyItemGlow(
                nif, OneMaterial, "letter", outlineRim: false,
                markerMaterial: @"materials\f76manager\esp\m_test.bgem",
                markerText: "A", markerHeight: 1.5f, markerSpin: false,
                markerGap: gap,
                markerOffsetX: ox, markerOffsetY: oy, markerOffsetZ: oz);
            Assert.Null(edited.Error);
            Assert.True(edited.BeamAttached);
            var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
            Assert.True(TryReadMarkerNodeTranslation(edited.Bytes!, links[^1].ShapeBlock,
                out float tx, out float ty, out float tz));
            Assert.InRange(tx, ox - 1f, ox + 1f);
            Assert.InRange(ty, oy - 1f, oy + 1f);
            return tz;
        }

        // Default gap keeps AABB-centered placement: midZ 64 − letterH/2 (34*1.5/2) ≈ 38.5.
        float atDefault = NodeZ(EspMarkerFactory.DefaultMarkerGap);
        Assert.InRange(atDefault, 36f, 42f);

        float raised = NodeZ(EspMarkerFactory.DefaultMarkerGap + 48f);
        float lowered = NodeZ(EspMarkerFactory.DefaultMarkerGap - 16f);
        Assert.InRange(raised - atDefault, 46f, 50f);
        Assert.InRange(atDefault - lowered, 14f, 18f);

        float withOffset = NodeZ(EspMarkerFactory.DefaultMarkerGap, ox: 12f, oy: -5f, oz: 20f);
        Assert.InRange(withOffset - atDefault, 18f, 22f);
    }

    [Fact]
    public void Letter_glyphs_B_and_8_are_distinct()
    {
        var b = EspMarkerFactory.BuildLetterTextGeometry("B", scale: 1.5f);
        var eight = EspMarkerFactory.BuildLetterTextGeometry("8", scale: 1.5f);
        Assert.True(b.Positions.Length / 3 > 4);
        Assert.True(eight.Positions.Length / 3 > 4);
        Assert.NotEqual(b.Positions.Length, eight.Positions.Length);

        // B keeps a straight left spine near x≈0.16*cell; 8 pinches both sides at the waist.
        float Cell = 20f * 1.5f;
        float leftB = float.MaxValue, left8 = float.MaxValue;
        float rightAtWaistB = float.MinValue, leftAtWaist8 = float.MaxValue, rightAtWaist8 = float.MinValue;
        float h = 34f * 1.5f;
        float waistZ = h * 0.5f;
        float waistTol = h * 0.08f;

        for (int i = 0; i + 2 < b.Positions.Length; i += 3)
        {
            float x = b.Positions[i], z = b.Positions[i + 2];
            leftB = Math.Min(leftB, x);
            if (Math.Abs(z - waistZ) <= waistTol)
                rightAtWaistB = Math.Max(rightAtWaistB, x);
        }
        for (int i = 0; i + 2 < eight.Positions.Length; i += 3)
        {
            float x = eight.Positions[i], z = eight.Positions[i + 2];
            left8 = Math.Min(left8, x);
            if (Math.Abs(z - waistZ) <= waistTol)
            {
                leftAtWaist8 = Math.Min(leftAtWaist8, x);
                rightAtWaist8 = Math.Max(rightAtWaist8, x);
            }
        }

        // B's leftmost verts sit on the spine (cell-centered around 0).
        Assert.True(leftB < -Cell * 0.25f, $"B spine should reach left edge ({leftB})");
        // 8's waist is pinched on both sides — narrower than B's right bowl tip.
        Assert.True(rightAtWaistB > 0f, "B waist should reach into the right bowl");
        Assert.True(leftAtWaist8 > left8 + Cell * 0.05f,
            $"8 waist should pinch inward from its left edge ({leftAtWaist8} vs {left8})");
        Assert.True(rightAtWaist8 - leftAtWaist8 < rightAtWaistB - leftB,
            "8 waist span should be narrower than B's left-spine-to-bowl span");
    }

    [Fact]
    public void Letter_center_on_item_sits_at_aabb_mid_and_height_still_moves()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        float LetterMidZ(float gap)
        {
            var edited = EspNifWriter.ApplyItemGlow(
                nif, OneMaterial, "letter", outlineRim: false,
                markerMaterial: @"materials\f76manager\esp\m_test.bgem",
                markerText: "A", markerHeight: 1.5f, markerSpin: false,
                markerGap: gap, markerCenter: true);
            Assert.Null(edited.Error);
            var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
            Assert.True(TryReadMarkerNodeTranslation(edited.Bytes!, links[^1].ShapeBlock,
                out _, out _, out float tz));
            // Node is text bottom; mid = tz + letterH/2. letterH = 34*1.5 = 51 → +25.5
            return tz + 34f * 1.5f * 0.5f;
        }

        float midDefault = LetterMidZ(EspMarkerFactory.DefaultMarkerGap);
        float midRaised = LetterMidZ(EspMarkerFactory.DefaultMarkerGap + 80f);
        // Fixture AABB mid Z = 64 at default gap.
        Assert.InRange(midDefault, 60f, 68f);
        // Height slider still nudges a centered letter.
        Assert.InRange(midRaised - midDefault, 78f, 82f);
    }

    [Fact]
    public void Letter_center_with_face_camera_puts_billboard_at_aabb_mid()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "letter", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerText: "A", markerHeight: 1.5f, markerSpin: true,
            markerFaceCamera: true, markerCenter: true);
        Assert.Null(edited.Error);
        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        Assert.True(TryReadMarkerNodeTranslation(edited.Bytes!, links[^1].ShapeBlock,
            out _, out _, out float tz));
        // Billboard node sits at text center ≈ AABB mid 64.
        Assert.InRange(tz, 60f, 68f);
        Assert.True(TryGetBlockType(edited.Bytes!,
            EspNifWriter.ListNodeChildren(edited.Bytes!, 0)
                .First(n => NodeOwnsShape(edited.Bytes!, n, links[^1].ShapeBlock)),
            out string nodeType));
        Assert.Equal("NiBillboardNode", nodeType);
    }

    [Fact]
    public void Letter_font_thin_is_narrower_and_rounded_has_more_verts()
    {
        var block = EspMarkerFactory.BuildLetterTextGeometry("A", scale: 1.5f, font: "block");
        var thin = EspMarkerFactory.BuildLetterTextGeometry("A", scale: 1.5f, font: "thin");
        var rounded = EspMarkerFactory.BuildLetterTextGeometry("A", scale: 1.5f, font: "rounded");
        Assert.True(ExtentOf(thin.Positions) < ExtentOf(block.Positions),
            "thin strokes should make a smaller glyph extent than block");
        Assert.True(rounded.Positions.Length > block.Positions.Length,
            "rounded adds end-cap discs so it must have more verts");
        Assert.Equal("block", EspMarkerFactory.NormalizeLetterFont(null));
        Assert.Equal("thin", EspMarkerFactory.NormalizeLetterFont("THIN"));
    }

    [Fact]
    public void Letter_face_camera_emits_NiBillboardNode_mode_4()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "letter", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerText: "A",
            markerSpin: true,
            markerFaceCamera: true);
        Assert.Null(edited.Error);
        Assert.True(edited.BeamAttached);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes!, out var err), err);
        Assert.True(TryReadNifSizedStrings(edited.Bytes!, out var types, out _));
        Assert.Contains(types, t => t == "NiBillboardNode");

        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        var rootKids = EspNifWriter.ListNodeChildren(edited.Bytes!, 0);
        int markerNode = rootKids.First(n =>
            NodeOwnsShape(edited.Bytes!, n, links[^1].ShapeBlock));
        Assert.True(TryGetBlockType(edited.Bytes!, markerNode, out string nodeType));
        Assert.Equal("NiBillboardNode", nodeType);
        Assert.True(TryGetBlockSize(edited.Bytes!, markerNode, out int nodeSize));
        Assert.Equal(82, nodeSize);
        Assert.True(TryExtractShapeBlock(edited.Bytes!, markerNode, out var node));
        Assert.Equal(-1, BitConverter.ToInt32(node, 8)); // no spin even when markerSpin requested
        Assert.Equal((ushort)4, BitConverter.ToUInt16(node, node.Length - 2));
        // Identity rotation — FO76 ignores extra Rx on NiBillboardNode.
        float[] expectedRot = { 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f };
        for (int i = 0; i < 9; i++)
            Assert.Equal(expectedRot[i], BitConverter.ToSingle(node, 28 + i * 4), 3);

        Assert.True(TryReadTriShapeVerticesFromNif(edited.Bytes!, links[^1].ShapeBlock, out var pos, out _));
        float minY = float.MaxValue, maxY = float.MinValue;
        for (int i = 0; i + 2 < pos.Length; i += 3)
        {
            Assert.InRange(pos[i + 2], -0.05f, 0.05f); // vanilla XY card, z ≈ 0
            minY = Math.Min(minY, pos[i + 1]);
            maxY = Math.Max(maxY, pos[i + 1]);
        }
        Assert.True(maxY > 1f && minY < -1f, "billboard letter should be vertically centered on Y");
        Assert.InRange((minY + maxY) * 0.5f, -2f, 2f);

        Assert.True(TryGetRootBsxFlags(edited.Bytes!, out uint bsx), "root should carry BSXFlags");
        Assert.Equal(1u, bsx & 1u); // Animated — FO76 skips billboard updates without it
    }

    [Fact]
    public void Letter_spin_sets_root_animated_flag()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "letter", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerText: "A",
            markerSpin: true);
        Assert.Null(edited.Error);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes!, out var err), err);
        Assert.True(TryGetRootBsxFlags(edited.Bytes!, out uint bsx));
        Assert.Equal(1u, bsx & 1u);
    }

    private static bool TryGetRootBsxFlags(byte[] nif, out uint flags)
    {
        flags = 0;
        if (!TryExtractShapeBlock(nif, 0, out var root) || root.Length < 8) return false;
        uint extraCount = BitConverter.ToUInt32(root, 4);
        for (int i = 0; i < extraCount; i++)
        {
            int extra = BitConverter.ToInt32(root, 8 + i * 4);
            if (!TryGetBlockType(nif, extra, out string t) || t != "BSXFlags") continue;
            if (!TryExtractShapeBlock(nif, extra, out var bsx) || bsx.Length < 8) return false;
            flags = BitConverter.ToUInt32(bsx, 4);
            return true;
        }
        return false;
    }

    [Fact]
    public void Letter_without_face_camera_keeps_NiNode()
    {
        byte[] nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\test.bgsm", "BSTriShape", skinRef: -1);
        var edited = EspNifWriter.ApplyItemGlow(
            nif, OneMaterial, "letter", outlineRim: false,
            markerMaterial: @"materials\f76manager\esp\m_test.bgem",
            markerText: "A",
            markerSpin: false,
            markerFaceCamera: false);
        Assert.Null(edited.Error);
        var links = EspNifWriter.ListShaderLinks(edited.Bytes!);
        var rootKids = EspNifWriter.ListNodeChildren(edited.Bytes!, 0);
        int markerNode = rootKids.First(n =>
            NodeOwnsShape(edited.Bytes!, n, links[^1].ShapeBlock));
        Assert.True(TryGetBlockType(edited.Bytes!, markerNode, out string nodeType));
        Assert.Equal("NiNode", nodeType);
        Assert.True(TryGetBlockSize(edited.Bytes!, markerNode, out int nodeSize));
        Assert.Equal(80, nodeSize);

        Assert.True(TryReadTriShapeVerticesFromNif(edited.Bytes!, links[^1].ShapeBlock, out var pos, out _));
        float minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i + 2 < pos.Length; i += 3)
        {
            Assert.InRange(pos[i + 1], -0.05f, 0.05f); // upright XZ plane, y ≈ 0
            minZ = Math.Min(minZ, pos[i + 2]);
            maxZ = Math.Max(maxZ, pos[i + 2]);
        }
        Assert.True(maxZ > minZ + 10f);
        Assert.True(minZ < 10f && maxZ > 20f, $"static letter should stand on XZ (z {minZ}..{maxZ})");
        // Static letter (no billboard, no spin) leaves BSXFlags alone.
        Assert.False(TryGetRootBsxFlags(edited.Bytes!, out uint bsx) && (bsx & 1u) != 0);
    }

    private static float ExtentX(float[] positions)
    {
        float minX = float.MaxValue, maxX = float.MinValue;
        for (int i = 0; i + 2 < positions.Length; i += 3)
        {
            minX = Math.Min(minX, positions[i]);
            maxX = Math.Max(maxX, positions[i]);
        }
        return maxX - minX;
    }

    private static bool TryReadShapeTranslation(byte[] shape, out float tx, out float ty, out float tz)
    {
        tx = ty = tz = 0;
        if (shape == null || shape.Length < 32) return false;
        int p = 4 + 4;
        uint extra = BitConverter.ToUInt32(shape, 4);
        p += (int)extra * 4;
        p += 4 + 4; // controller + flags
        if (p + 12 > shape.Length) return false;
        tx = BitConverter.ToSingle(shape, p);
        ty = BitConverter.ToSingle(shape, p + 4);
        tz = BitConverter.ToSingle(shape, p + 8);
        return true;
    }

    [Fact]
    public void Arrow_marker_scales_with_marker_scale_not_mesh_extent()
    {
        byte[] tiny = EspMarkerFactory.BuildMarkerTriShape(
            "arrow", 0, 2, 155, baseZ: 0f, meshExtent: 40f, markerScale: 1.5f);
        byte[] big = EspMarkerFactory.BuildMarkerTriShape(
            "arrow", 0, 2, 155, baseZ: 0f, meshExtent: 200f, markerScale: 1.5f);
        byte[] taller = EspMarkerFactory.BuildMarkerTriShape(
            "arrow", 0, 2, 155, baseZ: 0f, meshExtent: 40f, markerScale: 3f);
        Assert.True(TryReadTriShapeVertices(tiny, 155, out var tinyPos, out _));
        Assert.True(TryReadTriShapeVertices(big, 155, out var bigPos, out _));
        Assert.True(TryReadTriShapeVertices(taller, 155, out var tallPos, out _));
        Assert.Equal(14, tinyPos.Length / 3);
        Assert.Equal(ExtentOf(tinyPos), ExtentOf(bigPos), 2);
        Assert.InRange(ExtentOf(tinyPos), 185f, 195f); // ~127 × 1.5
        Assert.InRange(ExtentOf(tallPos), 375f, 387f); // ~127 × 3
        Assert.Equal(15, EspMarkerFactory.BuildAlphaProperty().Length);
    }

    [Fact]
    public void Marker_bgem_is_unlit_additive_selected_color()
    {
        var painted = EspMaterialWriter.CreateMarkerBgem(new EspMaterialWriter.GlowOptions
        {
            R = 0.2f, G = 0.8f, B = 1f, ThroughWalls = true
        });
        Assert.True(EspMaterialWriter.TryReadGlowPaint(painted, out float r, out float g, out float b,
            out float alpha, out bool depth, out string diffuse, out var err), err);
        Assert.Equal(0.2f, r, 3);
        Assert.Equal(0.8f, g, 3);
        Assert.Equal(1f, b, 3);
        Assert.Equal(1f, alpha, 3);
        Assert.False(depth);
        Assert.True(string.IsNullOrEmpty(diffuse));
        Assert.Equal(0u, BitConverter.ToUInt32(painted, 37)); // destination One
    }

    [Fact]
    public void Glow_material_follows_color_opacity_and_depth()
    {
        var fill = new EspMaterialWriter.GlowOptions
        {
            R = 1f, G = 0f, B = 0f, Alpha = 0.5f, ColorScale = 1.2f,
            ThroughWalls = false, Falloff = false, TwoSided = false
        };
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(null, fill, out var solid, out var err), err);
        Assert.True(EspMaterialWriter.TryReadGlowPaint(solid, out float r, out float g, out float b, out float alpha, out bool depth, out string diffuse, out err), err);
        Assert.Equal(1f, r, 3);
        Assert.Equal(0f, g, 3);
        Assert.Equal(0f, b, 3);
        Assert.Equal(0.5f, alpha, 3);
        Assert.True(depth);
        Assert.False(string.IsNullOrWhiteSpace(diffuse));
        Assert.Equal(0, solid[EspMaterialWriter.ZBufferWriteOffset]);
        Assert.Equal(1, solid[EspMaterialWriter.ZBufferTestOffset]);
        Assert.Equal(0, solid[48]); // Fill is one-sided

        var outline = new EspMaterialWriter.GlowOptions
        {
            R = 1f, G = 0f, B = 0f, Alpha = 0.75f, ColorScale = 1f,
            ThroughWalls = false, Falloff = false, FalloffColor = false,
            TwoSided = true, FlatColor = true, DiffuseOnly = true,
            DiffusePath = EspMaterialWriter.FlatWhiteDiffuse
        };
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(null, outline, out var rim, out err), err);
        Assert.Equal(1, rim[48]); // Outline hard-edge strips are two-sided
        Assert.True(TryFindFalloffFlags(rim, out byte falloff, out byte falloffColor), "falloff flags");
        Assert.Equal((byte)0, falloff); // flat color, no falloff
        Assert.Equal((byte)0, falloffColor);
        Assert.True(EspMaterialWriter.TryReadGlowPaint(rim, out _, out _, out _, out _, out _, out string rimDiffuse, out err), err);
        Assert.Equal(EspMaterialWriter.FlatWhiteDiffuse, rimDiffuse.Replace('\\', '/'),
            StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("noglow", rimDiffuse, StringComparison.OrdinalIgnoreCase);

        // Flat color must refuse a vendor source photo and keep the glass diffuse.
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(null, fill, out var glassOnly, out err), err);
        Assert.True(EspMaterialWriter.TryReadGlowPaint(glassOnly, out _, out _, out _, out _, out _, out string glassDiffuse, out err), err);
        var vendorish = (byte[])glassOnly.Clone();
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(vendorish, new EspMaterialWriter.GlowOptions
        {
            R = 0f, G = 1f, B = 0f, Alpha = 0.5f, ColorScale = 1f, FlatColor = true,
            DiffuseOnly = true, DiffusePath = null
        }, out var flatFromVendor, out err), err);
        Assert.True(EspMaterialWriter.TryReadGlowPaint(flatFromVendor, out _, out _, out _, out _, out _, out string flatDiffuse, out err), err);
        Assert.Equal(glassDiffuse, flatDiffuse, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("noglow", flatDiffuse, StringComparison.OrdinalIgnoreCase);

        var xray = new EspMaterialWriter.GlowOptions
        {
            R = 0f, G = 1f, B = 0.2f, Alpha = 0.8f, ColorScale = 2f,
            ThroughWalls = true, Falloff = true, FalloffColor = false,
            FalloffStartAngle = 0f, FalloffStopAngle = 0.45f,
            FalloffStartOpacity = 1f, FalloffStopOpacity = 0f
        };
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(null, xray, out var through, out err), err);
        Assert.True(EspMaterialWriter.TryReadGlowPaint(through, out r, out g, out b, out alpha, out depth, out _, out err), err);
        Assert.Equal(0f, r, 3);
        Assert.Equal(1f, g, 3);
        Assert.Equal(0.2f, b, 3);
        Assert.False(depth);
        Assert.Equal(0, through[43]);
        Assert.Equal(0, through[44]);
        Assert.True(through.Length > 12);
    }

    private static bool TryFindFalloffFlags(byte[] bgem, out byte falloff, out byte falloffColor)
    {
        falloff = falloffColor = 0;
        if (bgem == null || bgem.Length < 64) return false;
        uint version = BitConverter.ToUInt32(bgem, 4);
        int p = 8;
        p += 4 + 16 + 4; // tile + uv + alpha
        p += 1 + 4 + 4; // blend
        p += 4; // alphaTestRef, alphaTest, zWrite, zTest
        p += 2; // SSR
        p += 4; // decal/twoSided/decalNoFade/nonOccluder
        p += 2 + 4; // refraction
        p += 1; // env mapping shared
        if (version < 10) p += 4;
        p += 1; // grayscale
        if (version >= 6) p += 1; // maskWrites
        int texCount = version >= 10 ? 8 : 5;
        for (int i = 0; i < texCount; i++)
        {
            if (p + 4 > bgem.Length) return false;
            int len = BitConverter.ToInt32(bgem, p);
            if (len < 0 || p + 4 + len > bgem.Length) return false;
            p += 4 + len;
        }
        if (version >= 21)
        {
            if (p + 4 > bgem.Length) return false;
            int len = BitConverter.ToInt32(bgem, p);
            if (len < 0 || p + 4 + len > bgem.Length) return false;
            p += 4 + len; // roughness
            if (p + 4 > bgem.Length) return false;
            len = BitConverter.ToInt32(bgem, p);
            if (len < 0 || p + 4 + len > bgem.Length) return false;
            p += 4 + len; // dirt
            if (p + 1 > bgem.Length) return false;
            byte glassEnabled = bgem[p++];
            if (glassEnabled != 0)
            {
                p += 12 + 4; // fresnel + blur
                if (version >= 22) p += 4;
                p += 4; // refraction scale
            }
        }
        if (version >= 10) p += 1 + 4; // effect env + scale
        if (p + 6 > bgem.Length) return false;
        falloff = bgem[p + 2];
        falloffColor = bgem[p + 3];
        return true;
    }

    private static bool TryFindFalloffParams(
        byte[] bgem, out float startAngle, out float stopAngle, out float startOpacity, out float stopOpacity)
    {
        startAngle = stopAngle = startOpacity = stopOpacity = 0;
        if (!TryFindFalloffFlags(bgem, out _, out _)) return false;
        uint version = BitConverter.ToUInt32(bgem, 4);
        int p = 8;
        p += 4 + 16 + 4;
        p += 1 + 4 + 4;
        p += 4;
        p += 2;
        p += 4;
        p += 2 + 4;
        p += 1;
        if (version < 10) p += 4;
        p += 1;
        if (version >= 6) p += 1;
        int texCount = version >= 10 ? 8 : 5;
        for (int i = 0; i < texCount; i++)
        {
            int len = BitConverter.ToInt32(bgem, p);
            p += 4 + len;
        }
        if (version >= 21)
        {
            int len = BitConverter.ToInt32(bgem, p); p += 4 + len;
            len = BitConverter.ToInt32(bgem, p); p += 4 + len;
            byte glassEnabled = bgem[p++];
            if (glassEnabled != 0)
            {
                p += 12 + 4;
                if (version >= 22) p += 4;
                p += 4;
            }
        }
        if (version >= 10) p += 1 + 4;
        p += 6; // flags
        p += 12; // base color
        p += 4; // baseColorScale
        if (p + 16 > bgem.Length) return false;
        startAngle = BitConverter.ToSingle(bgem, p);
        stopAngle = BitConverter.ToSingle(bgem, p + 4);
        startOpacity = BitConverter.ToSingle(bgem, p + 8);
        stopOpacity = BitConverter.ToSingle(bgem, p + 12);
        return true;
    }

    private static bool TryReadTriShapeVertices(byte[] shape, uint bsVersion, out float[] positions, out int triCount)
    {
        positions = Array.Empty<float>();
        triCount = 0;
        int p = 4 + 4;
        uint extra = BitConverter.ToUInt32(shape, 4);
        p += (int)extra * 4;
        p += 4 + 4 + 12 + 36 + 4 + 4;
        p += 16;
        if (bsVersion >= 155) p += 24;
        p += 4 + 4 + 4;
        if (p + 8 + 4 + 2 + 4 > shape.Length) return false;
        ulong desc = BitConverter.ToUInt64(shape, p);
        p += 8;
        triCount = (int)BitConverter.ToUInt32(shape, p);
        p += 4;
        ushort vertexCount = BitConverter.ToUInt16(shape, p);
        p += 2;
        uint dataSize = BitConverter.ToUInt32(shape, p);
        p += 4;
        int stride = (int)((desc & 0xF) * 4);
        bool fullPrec = ((desc >> 54) & 1) != 0;
        if (stride < 6 || vertexCount == 0 || dataSize == 0 || p + dataSize > shape.Length) return false;
        positions = new float[vertexCount * 3];
        for (int v = 0; v < vertexCount; v++)
        {
            int o = p + v * stride;
            if (fullPrec)
            {
                positions[v * 3] = BitConverter.ToSingle(shape, o);
                positions[v * 3 + 1] = BitConverter.ToSingle(shape, o + 4);
                positions[v * 3 + 2] = BitConverter.ToSingle(shape, o + 8);
            }
            else
            {
                positions[v * 3] = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, o));
                positions[v * 3 + 1] = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, o + 2));
                positions[v * 3 + 2] = EspMarkerFactory.HalfToFloat(BitConverter.ToUInt16(shape, o + 4));
            }
        }
        return true;
    }

    private static bool TryReadShapeAlphaRef(byte[] shape, uint bsVersion, out int alphaRef)
    {
        alphaRef = -1;
        if (!EspMarkerFactory.TryReadVertexDesc(shape, bsVersion, out _, out int descOff))
            return false;
        // desc sits after skin+shader+alpha (12 bytes)
        alphaRef = BitConverter.ToInt32(shape, descOff - 4);
        return true;
    }

    private static bool TryReadTriShapeVerticesFromNif(byte[] nif, int shapeBlock, out float[] positions, out int triCount)
    {
        positions = Array.Empty<float>();
        triCount = 0;
        if (!EspNifWriter.TryValidate(nif, out _)) return false;
        // Re-parse via shader links then pull the shape bytes from a round-trip list.
        var links = EspNifWriter.ListShaderLinks(nif);
        var link = links.FirstOrDefault(l => l.ShapeBlock == shapeBlock);
        if (link == null) return false;
        // Extract the block by rebuilding offsets from TryValidate path — use ListNodeChildren host.
        // Simpler: walk raw file through EspNifWriter public API isn't available; parse lightly.
        return TryExtractShapeBlock(nif, shapeBlock, out var shape) &&
               TryReadTriShapeVertices(shape, 155, out positions, out triCount);
    }

    private static bool TryExtractShapeBlock(byte[] nif, int shapeBlock, out byte[] shape)
    {
        shape = Array.Empty<byte>();
        if (!TryLocateShapeBlock(nif, shapeBlock, out int offset, out int size))
            return false;
        shape = new byte[size];
        Buffer.BlockCopy(nif, offset, shape, 0, size);
        return true;
    }

    private static bool TryGetBlockSize(byte[] nif, int blockIndex, out int size)
    {
        size = 0;
        return TryLocateShapeBlock(nif, blockIndex, out _, out size);
    }

    private static bool TryGetBlockType(byte[] nif, int blockIndex, out string typeName)
    {
        typeName = "";
        try
        {
            int pos = 0;
            while (pos < nif.Length && nif[pos] != 10) pos++;
            if (pos < nif.Length) pos++;
            pos += 4;
            if (nif[pos++] != 1) return false;
            pos += 4;
            int blockCount = BitConverter.ToInt32(nif, pos); pos += 4;
            uint bsVersion = BitConverter.ToUInt32(nif, pos); pos += 4;
            int exportLen = nif[pos++]; pos += exportLen;
            if (bsVersion > 130) pos += 4;
            if (bsVersion < 131) { exportLen = nif[pos++]; pos += exportLen; }
            exportLen = nif[pos++]; pos += exportLen;
            if (bsVersion >= 103) { exportLen = nif[pos++]; pos += exportLen; }
            int typeCount = BitConverter.ToUInt16(nif, pos); pos += 2;
            var types = new List<string>(typeCount);
            for (int i = 0; i < typeCount; i++)
            {
                int len = BitConverter.ToInt32(nif, pos); pos += 4;
                types.Add(System.Text.Encoding.Latin1.GetString(nif, pos, len));
                pos += len;
            }
            if (blockIndex < 0 || blockIndex >= blockCount) return false;
            ushort raw = BitConverter.ToUInt16(nif, pos + blockIndex * 2);
            int ti = raw & 0x7FFF;
            if (ti < 0 || ti >= types.Count) return false;
            typeName = types[ti];
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// True when <paramref name="node"/> owns the shape directly or via one
    /// identity <c>esp_spin</c> child (spin wrappers sit between marker and shape).
    /// </summary>
    private static bool NodeOwnsShape(byte[] nif, int node, int shapeBlock)
    {
        var kids = EspNifWriter.ListNodeChildren(nif, node);
        if (kids.Contains(shapeBlock)) return true;
        if (kids.Count != 1) return false;
        return EspNifWriter.ListNodeChildren(nif, kids[0]).Contains(shapeBlock);
    }

    private static bool TryReadMarkerNodeTranslation(
        byte[] nif, int shapeBlock, out float tx, out float ty, out float tz)
    {
        tx = ty = tz = 0f;
        var rootKids = EspNifWriter.ListNodeChildren(nif, 0);
        foreach (int node in rootKids)
        {
            if (!NodeOwnsShape(nif, node, shapeBlock))
                continue;
            if (!TryExtractShapeBlock(nif, node, out var block))
                return false;
            return TryReadShapeTranslation(block, out tx, out ty, out tz);
        }
        return false;
    }

    private static bool TryReadNifSizedStrings(byte[] nif, out List<string> types, out List<string> strings)
    {
        types = new List<string>();
        strings = new List<string>();
        try
        {
            int pos = 0;
            while (pos < nif.Length && nif[pos] != 10) pos++;
            if (pos < nif.Length) pos++;
            pos += 4;
            if (nif[pos++] != 1) return false;
            pos += 4;
            int blockCount = BitConverter.ToInt32(nif, pos); pos += 4;
            uint bsVersion = BitConverter.ToUInt32(nif, pos); pos += 4;
            int exportLen = nif[pos++]; pos += exportLen;
            if (bsVersion > 130) pos += 4;
            if (bsVersion < 131) { exportLen = nif[pos++]; pos += exportLen; }
            exportLen = nif[pos++]; pos += exportLen;
            if (bsVersion >= 103) { exportLen = nif[pos++]; pos += exportLen; }
            int typeCount = BitConverter.ToUInt16(nif, pos); pos += 2;
            for (int i = 0; i < typeCount; i++)
            {
                int len = BitConverter.ToInt32(nif, pos); pos += 4;
                types.Add(System.Text.Encoding.Latin1.GetString(nif, pos, len));
                pos += len;
            }
            pos += blockCount * 2;
            pos += blockCount * 4;
            int stringCount = BitConverter.ToInt32(nif, pos); pos += 4;
            pos += 4; // maxLen
            for (int i = 0; i < stringCount; i++)
            {
                int len = BitConverter.ToInt32(nif, pos); pos += 4;
                strings.Add(System.Text.Encoding.Latin1.GetString(nif, pos, len));
                pos += len;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryReplaceShapeBlock(byte[] nif, int shapeBlock, byte[] shape, out byte[] replaced)
    {
        replaced = Array.Empty<byte>();
        if (!TryLocateShapeBlock(nif, shapeBlock, out int offset, out int size) || shape.Length != size)
            return false;
        replaced = (byte[])nif.Clone();
        Buffer.BlockCopy(shape, 0, replaced, offset, size);
        return true;
    }

    private static bool TryLocateShapeBlock(byte[] nif, int shapeBlock, out int offset, out int size)
    {
        offset = 0;
        size = 0;
        try
        {
            int pos = 0;
            while (pos < nif.Length && nif[pos] != 10) pos++;
            if (pos < nif.Length) pos++;
            pos += 4; // version
            if (nif[pos++] != 1) return false;
            pos += 4; // user
            int blockCount = BitConverter.ToInt32(nif, pos); pos += 4;
            uint bsVersion = BitConverter.ToUInt32(nif, pos); pos += 4;
            _ = bsVersion;
            int exportLen = nif[pos++]; pos += exportLen;
            pos += 4;
            exportLen = nif[pos++]; pos += exportLen;
            exportLen = nif[pos++]; pos += exportLen;
            int typeCount = BitConverter.ToUInt16(nif, pos); pos += 2;
            for (int i = 0; i < typeCount; i++)
            {
                int len = BitConverter.ToInt32(nif, pos); pos += 4 + len;
            }
            pos += blockCount * 2; // type index
            var sizes = new int[blockCount];
            for (int i = 0; i < blockCount; i++)
            {
                sizes[i] = (int)BitConverter.ToUInt32(nif, pos);
                pos += 4;
            }
            int stringCount = (int)BitConverter.ToUInt32(nif, pos); pos += 4;
            pos += 4; // max
            for (int i = 0; i < stringCount; i++)
            {
                int len = BitConverter.ToInt32(nif, pos); pos += 4 + len;
            }
            int groupCount = (int)BitConverter.ToUInt32(nif, pos); pos += 4 + groupCount * 4;
            for (int i = 0; i < shapeBlock; i++)
                pos += sizes[i];
            if (shapeBlock < 0 || shapeBlock >= blockCount) return false;
            offset = pos;
            size = sizes[shapeBlock];
            return size > 0 && offset + size <= nif.Length;
        }
        catch
        {
            return false;
        }
    }

    [Fact]
    public void Source_bgem_textures_are_kept()
    {
        var opt = new EspMaterialWriter.GlowOptions { R = 1, G = 0, B = 0, Alpha = 1, ColorScale = 1 };
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(null, opt, out var template, out var err), err);
        Assert.True(EspMaterialWriter.TryReadGlowPaint(template, out _, out _, out _, out _, out _, out string glass, out err), err);
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(template, opt, out var painted, out err), err);
        Assert.True(EspMaterialWriter.TryReadGlowPaint(painted, out float r, out _, out _, out _, out _, out string diffuse, out err), err);
        Assert.Equal(1f, r, 3);
        Assert.Equal(glass, diffuse, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_edits_bobblehead_mesh_and_tints_skinned_bot()
    {
        var bobble = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\bobble.bgsm", "BSTriShape", skinRef: -1);
        var bot = EspMarkerFactory.CreateLightingFixture(
            @"materials\actors\vendorbot.bgsm", "BSSubIndexTriShape", skinRef: 0);
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(null, new EspMaterialWriter.GlowOptions(), out var fakeMat, out _),
            "embedded glow template required for tint fixture");

        EspBuilder.MeshBytesForTests = path =>
        {
            if (path.Contains("bobble", StringComparison.OrdinalIgnoreCase)) return bobble;
            if (path.Contains("vendorbot", StringComparison.OrdinalIgnoreCase)) return bot;
            return null;
        };
        EspBuilder.MaterialBytesForTests = _ => fakeMat;
        try
        {
            var catalog = new EspCatalog
            {
                Entries =
                {
                    Entry("bobble", "bobbleheads", "meshes/setdressing/bobbleheads/perception.nif"),
                    Entry("bot", "vending", "meshes/atx/workshop/atx_vendorbot/atx_vendorbot.nif")
                }
            };
            var request = new EspBuildRequest
            {
                Name = "ESP_GlowTest_" + Guid.NewGuid().ToString("N"),
                Items =
                {
                    new EspSelectionItem
                    {
                        EntryId = "bobble",
                        Look = new EspLook { Mode = "fill", R = 1, G = 0, B = 0, Alpha = 0.6f, Strength = 1, ThroughWalls = false, Marker = "arrow" }
                    },
                    new EspSelectionItem
                    {
                        EntryId = "bot",
                        Look = new EspLook { Mode = "outline", R = 0, G = 1, B = 0, Alpha = 0.7f, Strength = 1.4f, ThroughWalls = true, Marker = "beam" }
                    }
                }
            };

            var result = EspBuilder.Build(catalog, request);
            Assert.True(result.Ok, result.Error + " " + string.Join(" ", result.Warnings));
            // Bobble: solid in-place convert + arrow. Skinned bot: lighting body +
            // bind-pose edge lines + beam marker.
            Assert.Equal(2, result.MeshCount);
            Assert.True(result.MaterialCount >= 1);
            Assert.DoesNotContain(result.Warnings, w => w.Contains("Beam, Arrow, and Icon", StringComparison.OrdinalIgnoreCase));
            Assert.True(File.Exists(result.Ba2Path));

            var listed = BA2Utility.ListEntries(result.Ba2Path!);
            var paths = listed.Entries.Select(e => e.Path.Replace('\\', '/').ToLowerInvariant()).ToList();
            Assert.Contains(paths, p => p.Contains("perception.nif"));
            Assert.Contains(paths, p => p.Contains("vendorbot.nif"));
            Assert.Contains(paths, p => p.EndsWith(".bgem"));

            byte[] bobbleBytes = BA2Utility.ReadEntryBytes(result.Ba2Path!, paths.First(p => p.Contains("perception")));
            var links = EspNifWriter.ListShaderLinks(bobbleBytes);
            Assert.Contains(links, l => l.SkinRef == -1 && l.ShaderType == "BSEffectShaderProperty");
            Assert.DoesNotContain(links, l => l.ShaderType == "BSLightingShaderProperty");
            Assert.True(links.Count >= 2, "bobble should include solid body and arrow marker");

            byte[] botBytes = BA2Utility.ReadEntryBytes(result.Ba2Path!, paths.First(p => p.Contains("vendorbot") && p.EndsWith(".nif")));
            var botLinks = EspNifWriter.ListShaderLinks(botBytes);
            Assert.Contains(botLinks, l => l.SkinRef == 0 && l.ShaderType == "BSLightingShaderProperty");
            Assert.Contains(botLinks, l => l.SkinRef == -1 && l.ShaderType == "BSEffectShaderProperty");
            Assert.True(botLinks.Count(l => l.ShaderType == "BSEffectShaderProperty") >= 2,
                "bot outline needs edge lines plus the beam marker");

            // Outline BGEMs must sample solid white, not the glass template / NoGlow.
            bool foundFlatWhite = false;
            foreach (var bgemPath in paths.Where(p => p.EndsWith(".bgem") && p.Contains("f76manager/esp/")))
            {
                byte[] bgemBytes = BA2Utility.ReadEntryBytes(result.Ba2Path!, bgemPath);
                if (!EspMaterialWriter.TryReadGlowPaint(bgemBytes, out _, out _, out _, out _, out _,
                        out string outlineDiffuse, out _))
                    continue;
                if (string.Equals(outlineDiffuse.Replace('\\', '/'), EspMaterialWriter.FlatWhiteDiffuse,
                        StringComparison.OrdinalIgnoreCase))
                {
                    foundFlatWhite = true;
                    break;
                }
            }
            Assert.True(foundFlatWhite, "bot outline BGEM should use shared/flatwhite01_d.dds");

            try { File.Delete(result.Ba2Path!); } catch { }
        }
        finally
        {
            EspBuilder.MeshBytesForTests = null;
            EspBuilder.MaterialBytesForTests = null;
        }
    }

    [Fact]
    public void Build_skips_mesh_shared_with_world_object()
    {
        var nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\nuka.bgsm", "BSTriShape", skinRef: -1);
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(null, new EspMaterialWriter.GlowOptions(), out var fakeMat, out _),
            "embedded glow template required");

        EspBuilder.MeshBytesForTests = _ => nif;
        EspBuilder.MaterialBytesForTests = _ => fakeMat;
        try
        {
            const string sharedMesh = "meshes/setdressing/nukacolamachine01.nif";
            var catalog = new EspCatalog
            {
                Entries =
                {
                    new EspEntry
                    {
                        Id = "vendor",
                        EditorId = "ATX_WorkshopPlayerVendingMachine_Nuka",
                        Name = "Nuka Vendor",
                        Category = "vending",
                        Parts = { new EspPart { Id = "model", Label = "Model", Mesh = sharedMesh } }
                    },
                    new EspEntry
                    {
                        Id = "world",
                        EditorId = "NukaColaMachine01",
                        Name = "Nuka-Cola Machine",
                        Category = "world_objects",
                        Parts = { new EspPart { Id = "model", Label = "Model", Mesh = sharedMesh } }
                    }
                }
            };
            var request = new EspBuildRequest
            {
                Name = "ESP_SharedMesh_" + Guid.NewGuid().ToString("N"),
                Items =
                {
                    new EspSelectionItem
                    {
                        EntryId = "vendor",
                        Look = new EspLook { Mode = "outline", R = 1, G = 1, B = 0, Alpha = 0.7f, Marker = "icon" }
                    }
                }
            };

            var result = EspBuilder.Build(catalog, request);
            Assert.False(result.Ok);
            Assert.Equal(0, result.MeshCount);
            Assert.Contains(result.Warnings, w =>
                w.Contains("Nuka Vendor", StringComparison.OrdinalIgnoreCase) &&
                w.Contains("world object", StringComparison.OrdinalIgnoreCase) &&
                w.Contains("Nuka-Cola Machine", StringComparison.OrdinalIgnoreCase));
            Assert.Contains("world object", result.Error ?? "", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            EspBuilder.MeshBytesForTests = null;
            EspBuilder.MaterialBytesForTests = null;
        }
    }

    [Fact]
    public void Build_allows_mesh_shared_with_atx_workshop_camp_buildable()
    {
        var nif = EspMarkerFactory.CreateLightingFixture(
            @"materials\setdressing\slocum.bgsm", "BSTriShape", skinRef: -1);
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(null, new EspMaterialWriter.GlowOptions(), out var fakeMat, out _),
            "embedded glow template required");

        EspBuilder.MeshBytesForTests = _ => nif;
        EspBuilder.MaterialBytesForTests = _ => fakeMat;
        try
        {
            const string sharedMesh = "meshes/atx/workshop/atx_slocum_joe_vending_protectron/atx_workshop_slocum_joe_vending_protectron.nif";
            var catalog = new EspCatalog
            {
                Entries =
                {
                    new EspEntry
                    {
                        Id = "vendor",
                        EditorId = "ATX_WorkshopPlayerVendingMachine_SlocumsJoe",
                        Name = "Slocum's Joe Vending Machine",
                        Category = "vending",
                        Parts = { new EspPart { Id = "model", Label = "Model", Mesh = sharedMesh } }
                    },
                    new EspEntry
                    {
                        Id = "camp",
                        EditorId = "ATX_Workshop_Slocum_Joe_Vending_Protectron",
                        Name = "Slocum's Joe Protectron",
                        Category = "world_objects",
                        Parts = { new EspPart { Id = "model", Label = "Model", Mesh = sharedMesh } }
                    }
                }
            };
            var request = new EspBuildRequest
            {
                Name = "ESP_CampShared_" + Guid.NewGuid().ToString("N"),
                Items =
                {
                    new EspSelectionItem
                    {
                        EntryId = "vendor",
                        Look = new EspLook { Mode = "outline", R = 1, G = 0.55f, B = 0.1f, Alpha = 1f, Marker = "none" }
                    }
                }
            };

            var result = EspBuilder.Build(catalog, request);
            Assert.True(result.Ok, result.Error + " " + string.Join(" ", result.Warnings));
            Assert.Equal(1, result.MeshCount);
            Assert.DoesNotContain(result.Warnings, w => w.Contains("world object", StringComparison.OrdinalIgnoreCase));
            Assert.True(File.Exists(result.Ba2Path));
            var listed = BA2Utility.ListEntries(result.Ba2Path!);
            Assert.Contains(listed.Entries.Select(e => e.Path.Replace('\\', '/').ToLowerInvariant()),
                p => p.Contains("slocum") && p.EndsWith(".nif"));
            try { File.Delete(result.Ba2Path!); } catch { }
        }
        finally
        {
            EspBuilder.MeshBytesForTests = null;
            EspBuilder.MaterialBytesForTests = null;
        }
    }

    [Fact]
    public void Real_game_meshes_convert_solid_in_place()
    {
        if (!TryGameRoot(out string root))
            return;

        AppPaths.GamePath = root;
        string[] meshes =
        {
            "meshes/setdressing/bobbleheads/perception.nif",
            "meshes/atx/workshop/atx_playervendingstation_freestates/atx_playervendingstation_freestates.nif",
            "meshes/atx/workshop/atx_vendorbot/atx_vendorbot.nif"
        };

        foreach (var mesh in meshes)
        {
            Assert.True(EspMeshResolver.TryReadMesh(mesh, out var nif, out _), mesh);
            var before = EspNifWriter.ListShaderLinks(nif);
            Assert.NotEmpty(before);
            Assert.All(before, link => Assert.Null(link.Error));

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var link in before)
            {
                if (string.IsNullOrWhiteSpace(link.Material)) continue;
                map[link.Material] = @"materials\f76manager\esp\g_real.bgem";
            }
            Assert.NotEmpty(map);

            int convertible = before.Count(l =>
                l.ShaderBlock >= 0 &&
                l.ShaderBlockSize == 12 &&
                (l.ShaderType is "BSLightingShaderProperty" or "BSEffectShaderProperty") &&
                !string.IsNullOrWhiteSpace(l.Material) &&
                map.ContainsKey(l.Material));

            var edited = EspNifWriter.ApplyItemGlow(nif, map, "arrow");
            Assert.Null(edited.Error);
            Assert.True(edited.BeamAttached, mesh);
            if (convertible > 0)
                Assert.True(edited.ShadersConverted > 0, mesh);

            Assert.True(EspNifWriter.TryValidate(edited.Bytes, out var err), mesh + " " + err);
            Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(edited.Bytes, out err), mesh + " " + err);

            var after = EspNifWriter.ListShaderLinks(edited.Bytes);
            Assert.True(after.Count >= before.Count, mesh);
            for (int i = 0; i < before.Count; i++)
            {
                Assert.Null(after[i].Error);
                Assert.Equal(before[i].ShaderBlock, after[i].ShaderBlock);
                Assert.Equal(before[i].SkinRef, after[i].SkinRef);
                Assert.Equal(12, after[i].ShaderBlockSize);
                if (before[i].ShaderBlockSize == 12 &&
                    !string.IsNullOrWhiteSpace(before[i].Material) &&
                    map.ContainsKey(before[i].Material))
                {
                    Assert.Equal("BSEffectShaderProperty", after[i].ShaderType);
                    Assert.Equal(-1, after[i].ShaderController);
                    Assert.EndsWith("g_real.bgem", after[i].Material, StringComparison.OrdinalIgnoreCase);
                }
            }

            Assert.Contains(after.Skip(before.Count), c =>
                c.ShaderType == "BSEffectShaderProperty" && c.ShaderController == -1);
        }
    }

    [Fact]
    public void Real_vendor_bot_outline_adds_edge_strips_and_marker()
    {
        if (!TryGameRoot(out string root))
            return;

        AppPaths.GamePath = root;
        const string mesh = "meshes/atx/workshop/atx_vendorbot/atx_vendorbot.nif";
        Assert.True(EspMeshResolver.TryReadMesh(mesh, out var nif, out _), mesh);
        var before = EspNifWriter.ListShaderLinks(nif);
        Assert.Contains(before, l => l.SkinRef != -1 && l.ShaderType == "BSLightingShaderProperty");

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in before)
        {
            if (string.IsNullOrWhiteSpace(link.Material)) continue;
            map[link.Material] = @"materials\f76manager\esp\g_bot.bgem";
        }

        var edited = EspNifWriter.ApplyItemGlow(nif, map, "beam", outlineRim: true);
        Assert.Null(edited.Error);
        Assert.True(edited.ShadersConverted > 0);
        Assert.True(edited.BeamAttached);
        Assert.True(EspNifWriter.TryValidate(edited.Bytes, out var err), err);
        Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(edited.Bytes, out err), err);

        var after = EspNifWriter.ListShaderLinks(edited.Bytes);
        Assert.True(after.Count > before.Count);
        for (int i = 0; i < before.Count; i++)
        {
            Assert.Equal(before[i].SkinRef, after[i].SkinRef);
            Assert.Equal(before[i].ShaderType, after[i].ShaderType);
        }
        // Edge strips get their own skin instance; the beam marker stays unskinned.
        var bodySkins = before
            .Where(l => l.ShaderType == "BSLightingShaderProperty" && l.SkinRef != -1)
            .Select(l => l.SkinRef)
            .ToHashSet();
        var strips = after.Skip(before.Count)
            .Where(c => c.ShaderType == "BSEffectShaderProperty" && c.SkinRef != -1)
            .ToList();
        Assert.NotEmpty(strips);
        Assert.All(strips, c =>
        {
            Assert.Equal(-1, c.ShaderController);
            Assert.DoesNotContain(c.SkinRef, bodySkins);
        });
        Assert.Contains(after.Skip(before.Count), c =>
            c.SkinRef == -1 &&
            c.ShaderType == "BSEffectShaderProperty");

        // Strips keep the body's skinned vertex layout (stride 32 on vendorbot).
        var body = before.First(l => l.SkinRef != -1 && l.ShaderType == "BSLightingShaderProperty");
        var strip = strips.First();
        Assert.True(TryExtractShapeBlock(edited.Bytes!, body.ShapeBlock, out var bodyShape));
        Assert.True(TryExtractShapeBlock(edited.Bytes!, strip.ShapeBlock, out var stripShape));
        Assert.True(EspMarkerFactory.TryReadVertexDesc(bodyShape, 155, out ulong bodyDesc, out _));
        Assert.True(EspMarkerFactory.TryReadVertexDesc(stripShape, 155, out ulong stripDesc, out _));
        Assert.Equal(bodyDesc & 0xF, stripDesc & 0xF);
        Assert.Equal(8u, bodyDesc & 0xF); // stride 32
        Assert.Equal((bodyDesc >> 44) & 0x7FF, (stripDesc >> 44) & 0x7FF);
        Assert.True(TryReadTriShapeVerticesFromNif(edited.Bytes!, strip.ShapeBlock, out var stripPos, out int stripTris));
        Assert.True(stripPos.Length / 3 >= 4);
        Assert.True(stripTris >= 2);
        Assert.True(after.Count(c => c.ShaderType == "BSEffectShaderProperty") >= 2);
    }

    [Fact]
    public void Real_bobblehead_textures_are_copied_into_the_glow()
    {
        if (!TryGameRoot(out string root))
            return;

        AppPaths.GamePath = root;
        Assert.True(EspMeshResolver.TryReadMaterial(
            "materials/setdressing/vaultboybobbleheads/vaultboy.bgsm", out var bgsm, out _),
            "Vault-Tec bobblehead material was not in the archives.");
        Assert.True(EspMaterialWriter.TryReadSourceTextures(bgsm, out var slots, out var err), err);
        Assert.Contains("VaultBoy_d", slots[0], StringComparison.OrdinalIgnoreCase);

        var opt = new EspMaterialWriter.GlowOptions
        {
            R = 1, G = 0, B = 0, Alpha = 0.55f, ColorScale = 1, ThroughWalls = true, Falloff = false
        };
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(bgsm, opt, out var painted, out err), err);
        Assert.True(EspMaterialWriter.TryReadGlowPaint(painted, out float r, out _, out _, out _, out bool depth, out string diffuse, out err), err);
        Assert.Equal(1f, r, 3);
        Assert.False(depth);
        Assert.Contains("VaultBoy_d", diffuse, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_keeps_distinct_per_item_colors_and_explicit_look_over_default_on_shared_mesh()
    {
        var plantA = EspMarkerFactory.CreateLightingFixture(
            @"materials\plants\plant_a.bgsm", "BSTriShape", skinRef: -1);
        var plantB = EspMarkerFactory.CreateLightingFixture(
            @"materials\plants\plant_b.bgsm", "BSTriShape", skinRef: -1);
        Assert.True(EspMaterialWriter.TryCreateItemGlowBgem(null, new EspMaterialWriter.GlowOptions(), out var fakeMat, out _),
            "embedded glow template required");

        EspBuilder.MeshBytesForTests = path =>
        {
            if (path.Contains("plant_a", StringComparison.OrdinalIgnoreCase)) return plantA;
            if (path.Contains("plant_b", StringComparison.OrdinalIgnoreCase)) return plantB;
            return null;
        };
        EspBuilder.MaterialBytesForTests = _ => fakeMat;
        try
        {
            const string meshA = "meshes/plants/plant_a.nif";
            const string meshB = "meshes/plants/plant_b.nif";
            var catalog = new EspCatalog
            {
                Entries =
                {
                    Entry("plant_a", "plants", meshA),
                    Entry("plant_a_dup", "plants", meshA),
                    Entry("plant_b", "plants", meshB)
                }
            };

            var req = new EspBuildRequest
            {
                Name = "TestMultiColorPlants_" + Guid.NewGuid().ToString("N")[..8],
                DefaultLook = new EspLook { Mode = "fill", R = 0f, G = 1f, B = 0f },
                Items =
                {
                    new EspSelectionItem
                    {
                        EntryId = "plant_a",
                        Look = new EspLook { Mode = "fill", R = 1f, G = 0f, B = 0f }
                    },
                    new EspSelectionItem
                    {
                        EntryId = "plant_a_dup",
                        Look = null // uncustomized duplicate sharing meshA must not clobber plant_a's red look
                    },
                    new EspSelectionItem
                    {
                        EntryId = "plant_b",
                        Look = new EspLook { Mode = "fill", R = 0f, G = 0f, B = 1f }
                    }
                }
            };

            var result = EspBuilder.Build(catalog, req);
            Assert.True(result.Ok, result.Error);
            try
            {
                var nifA = BA2Utility.ReadEntryBytes(result.Ba2Path!, meshA);
                var nifB = BA2Utility.ReadEntryBytes(result.Ba2Path!, meshB);
                Assert.NotNull(nifA);
                Assert.NotNull(nifB);

                var matA = EspNifWriter.ListShaderLinks(nifA!).Single().Material.Replace('\\', '/');
                var matB = EspNifWriter.ListShaderLinks(nifB!).Single().Material.Replace('\\', '/');
                Assert.NotEqual(matA, matB, StringComparer.OrdinalIgnoreCase);

                var bgemA = BA2Utility.ReadEntryBytes(result.Ba2Path!, matA);
                var bgemB = BA2Utility.ReadEntryBytes(result.Ba2Path!, matB);
                Assert.NotNull(bgemA);
                Assert.NotNull(bgemB);

                Assert.True(EspMaterialWriter.TryReadGlowPaint(bgemA!, out float ra, out float ga, out float ba, out _, out _, out _, out var errA), errA);
                Assert.True(EspMaterialWriter.TryReadGlowPaint(bgemB!, out float rb, out float gb, out float bb, out _, out _, out _, out var errB), errB);
                Assert.Equal(1f, ra, 2);
                Assert.Equal(0f, ga, 2);
                Assert.Equal(0f, ba, 2);
                Assert.Equal(0f, rb, 2);
                Assert.Equal(0f, gb, 2);
                Assert.Equal(1f, bb, 2);
            }
            finally
            {
                try { File.Delete(result.Ba2Path!); } catch { }
            }
        }
        finally
        {
            EspBuilder.MeshBytesForTests = null;
            EspBuilder.MaterialBytesForTests = null;
        }
    }

    [Fact]
    public void Solid_and_hologram_detach_lighting_controllers_and_sequence_entries()
    {
        if (!TryGameRoot(out var gameRoot))
            return;

        byte[]? alien = BA2Utility.ReadEntryBytes(
            Path.Combine(gameRoot, "Data", "SeventySix - Meshes.ba2"),
            "meshes/atx/workshop/atx_playervendingstation_alien/atx_playervendingmachine_alien.nif");
        if (alien == null)
            return;

        var links = EspNifWriter.ListShaderLinks(alien);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in links)
        {
            if (l.ShaderType == "BSLightingShaderProperty" && !string.IsNullOrWhiteSpace(l.Material))
                map[l.Material] = @"materials\f76manager\esp\h_test.bgem";
        }
        Assert.NotEmpty(map);

        foreach (float? holo in new float?[] { null, 1.5f })
        {
            var edited = EspNifWriter.ApplyItemGlow(alien, map, "none", hologramScale: holo);
            Assert.Null(edited.Error);
            Assert.True(edited.ShadersConverted > 0);
            Assert.True(EspNifWriter.TryValidate(edited.Bytes, out var err), err);
            Assert.True(EspNifWriter.TryValidateGeometryShaderRefs(edited.Bytes, out err), err);

            // Parse edited NIF and assert zero BSLightingShaderProperty*Controller blocks target a non-lighting shader,
            // and zero NiControllerSequence ControlledBlocks reference BSLightingShaderProperty on converted shapes.
            Assert.True(EspNifWriter.TryParseForTests(edited.Bytes, out var btypes, out var blocks, out var strings));
            for (int i = 0; i < btypes.Length; i++)
            {
                if (btypes[i].StartsWith("BSLightingShaderProperty", StringComparison.Ordinal) &&
                    btypes[i].EndsWith("Controller", StringComparison.Ordinal) &&
                    blocks[i].Length >= 26)
                {
                    int tgt = BitConverter.ToInt32(blocks[i], 22);
                    if (tgt >= 0 && tgt < btypes.Length)
                        Assert.Equal("BSLightingShaderProperty", btypes[tgt]);
                }
                else if (btypes[i] == "NiControllerSequence" && blocks[i].Length >= 12 + 34)
                {
                    uint ncb = BitConverter.ToUInt32(blocks[i], 4);
                    for (int c = 0; c < ncb; c++)
                    {
                        int off = 12 + c * 29;
                        int ctrl = BitConverter.ToInt32(blocks[i], off + 4);
                        if (ctrl >= 0 && ctrl < btypes.Length)
                            Assert.False(btypes[ctrl].StartsWith("BSLightingShaderProperty", StringComparison.Ordinal),
                                $"NiControllerSequence[{i}] still references lighting controller {ctrl}");
                    }
                }
            }
        }
    }

    private static EspEntry Entry(string id, string category, string mesh) => new()
    {
        Id = id,
        Category = category,
        Parts = { new EspPart { Id = "model", Label = "Model", Mesh = mesh } }
    };

    private static bool TryGameRoot(out string root)
    {
        string[] candidates =
        {
            @"D:\Steam\steamapps\common\Fallout76",
            @"C:\Program Files (x86)\Steam\steamapps\common\Fallout76"
        };
        foreach (var candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "Data", "SeventySix - Meshes.ba2")))
            {
                root = candidate;
                return true;
            }
        }

        root = "";
        return false;
    }
}
