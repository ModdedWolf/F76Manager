using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using F76ManagerApp.Managers;
using F76ManagerApp.Managers.Esp;
using Xunit;

public class EspActorRegressionTests
{
    [Fact]
    public void Creature_deathclaw_resolves_mesh_and_arrow_sits_above_posed_skin()
    {
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;
        var catalog = EspCatalogBuilder.LoadOrBuild(force: true);

        var claw = catalog.Entries.FirstOrDefault(e =>
            e.RecordType == "NPC_" &&
            e.EditorId.Contains("Deathclaw", StringComparison.OrdinalIgnoreCase) &&
            e.Parts.Count > 0 &&
            e.Parts.Any(p => p.Mesh.Contains("deathclaw", StringComparison.OrdinalIgnoreCase)));
        Assert.NotNull(claw);

        string mesh = claw!.Parts.First(p => p.Mesh.Contains("deathclaw", StringComparison.OrdinalIgnoreCase)).Mesh;
        AssertArrowAbove(mesh);
    }

    [Fact]
    public void Human_with_outfit_resolves_clothes_not_player_body_and_arrow_above()
    {
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;
        var catalog = EspCatalogBuilder.LoadOrBuild(force: true);

        static bool IsHumanClothes(string mesh) =>
            !mesh.Contains("/parts/", StringComparison.OrdinalIgnoreCase) &&
            !mesh.Contains("/robot/", StringComparison.OrdinalIgnoreCase) &&
            (mesh.Contains("clothes", StringComparison.OrdinalIgnoreCase) ||
             mesh.Contains("armor", StringComparison.OrdinalIgnoreCase) ||
             mesh.Contains("outfit", StringComparison.OrdinalIgnoreCase));

        var human = catalog.Entries.FirstOrDefault(e =>
            e.RecordType == "NPC_" &&
            e.Category == "humans" &&
            e.Parts.Count > 0 &&
            e.Parts.Any(p => IsHumanClothes(p.Mesh)));
        Assert.NotNull(human);
        Assert.DoesNotContain(human!.Parts, p => EspCatalogBuilder.IsPlayerBodyMeshPath(p.Mesh));

        string mesh = human.Parts.First(p => IsHumanClothes(p.Mesh)).Mesh;
        AssertArrowAbove(mesh);
    }

    [Fact]
    public void Boss_resolves_mesh_and_arrow_sits_above_posed_skin()
    {
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;
        var catalog = EspCatalogBuilder.LoadOrBuild(force: true);

        var boss = catalog.Entries.FirstOrDefault(e =>
            e.RecordType == "NPC_" &&
            e.Category == "bosses" &&
            e.Parts.Count > 0);
        Assert.NotNull(boss);

        string mesh = boss!.Parts[0].Mesh;
        AssertArrowAbove(mesh);
    }

    [Fact]
    public void Raider_outfit_excludes_player_wearable_armor_meshes()
    {
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;
        var catalog = EspCatalogBuilder.LoadOrBuild(force: true);
        Assert.NotEmpty(catalog.PlayerWearableMeshes);

        var raider = catalog.Entries.FirstOrDefault(e =>
            e.RecordType == "NPC_" &&
            e.EditorId.Contains("Raider", StringComparison.OrdinalIgnoreCase) &&
            !e.EditorId.Contains("PowerArmor", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(raider);

        Assert.DoesNotContain(raider!.Parts, p => EspCatalogBuilder.IsPlayerBodyMeshPath(p.Mesh));
        Assert.DoesNotContain(raider.Parts, p =>
            catalog.PlayerWearableMeshes.Contains(EspMeshResolver.NormalizeMesh(p.Mesh)));
    }

    private static void AssertArrowAbove(string meshPath)
    {
        Assert.True(EspMeshResolver.TryReadMesh(meshPath, out var nif, out _), meshPath);
        var before = EspNifWriter.ListShaderLinks(nif);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in before)
        {
            if (string.IsNullOrWhiteSpace(link.Material)) continue;
            map[link.Material] = @"materials\f76manager\esp\m_actor.bgem";
        }
        Assert.NotEmpty(map);

        string work = Path.Combine(Path.GetTempPath(), "f76esp_actor_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var look = new EspLook
            {
                Mode = "fill",
                Marker = "arrow",
                MarkerHeight = 1.5f,
                MarkerSpin = true,
                R = 1f, G = 0.2f, B = 0.1f, Alpha = 0.7f, Strength = 1f
            };
            var outcome = EspBuilder.ProcessMesh(meshPath, nif, look, work, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Assert.True(outcome.Ok, outcome.SkipReason ?? string.Join("; ", outcome.Warnings));
            Assert.NotNull(outcome.Bytes);

            EspNifWriter.TryMeasureMeshBounds(nif, out _, out _, out _, out float maxZ, out _);
            bool skinned = EspNifWriter.TryMeasureSkinnedArrowAnchor(nif, out float torsoX, out float torsoY, out _, out float posedTop);
            float expectedZ = (skinned ? Math.Max(maxZ, posedTop) : maxZ) + EspMarkerFactory.DefaultMarkerGap;

            Assert.True(EspNifWriter.TryReadEspMarkerNode(
                outcome.Bytes!, out float tx, out float ty, out float tz, out _, out bool hasSpin));
            Assert.False(hasSpin);
            Assert.InRange(tz, expectedZ - 4f, expectedZ + 8f);
            if (skinned)
            {
                Assert.InRange(tx, torsoX - 8f, torsoX + 8f);
                Assert.InRange(ty, torsoY - 8f, torsoY + 8f);
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    [Fact]
    public void Catalog_lists_only_parts_whose_mesh_exists_in_the_game()
    {
        if (!TryGameRoot(out string root)) return;
        AppPaths.GamePath = root;
        var catalog = EspCatalogBuilder.LoadOrBuild();
        var known = EspMeshResolver.MeshNamesFor(AppPaths.DataPath);
        var missing = catalog.Entries
            .Where(e => e.RecordType != "NPC_")
            .SelectMany(e => e.Parts.Select(p => (e.Id, p.Mesh)))
            .Where(x => !known.Contains(x.Mesh))
            .Take(10)
            .ToList();
        Assert.Empty(missing);
        Assert.DoesNotContain(catalog.Entries, e => e.Id == "Babylon_Test");
    }

    private static bool TryGameRoot(out string root)
    {
        string[] candidates =
        {
            @"D:\Steam\steamapps\common\Fallout76",
            @"C:\Program Files (x86)\Steam\steamapps\common\Fallout76"
        };
        foreach (var candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "Fallout76.exe")) ||
                Directory.Exists(Path.Combine(candidate, "Data")))
            {
                root = candidate;
                return true;
            }
        }
        root = "";
        return false;
    }
}
