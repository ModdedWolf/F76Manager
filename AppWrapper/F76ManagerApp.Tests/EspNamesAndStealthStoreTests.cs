using System.IO;
using System.Linq;
using F76ManagerApp.Managers.Esp;
using Xunit;

public class EspNamesAndStealthStoreTests
{
    private const string DataPath = @"D:\Steam\steamapps\common\Fallout76\Data";

    [Fact]
    public void Strings_come_from_current_localization_archive()
    {
        if (!File.Exists(Path.Combine(DataPath, EspCatalogBuilder.LocalizationArchiveName))) return;
        var strings = EspCatalogBuilder.LoadStrings(DataPath);
        Assert.NotEmpty(strings);
        // Ghost Boy is newer than the stale loose strings file; it only resolves from the archive.
        Assert.Contains(strings.Values, v => v.Contains("Ghost Boy"));
    }

    [Theory]
    [InlineData("ghost boy", "SDOW_SlasherGhostBoy")]
    [InlineData("ghost boy", "Ghost Boy")]
    [InlineData("Ghost_Boy", "Ghost Boy")]
    [InlineData("ghostboy", "Ghost Boy")]
    [InlineData("stealth", "Stealth Boy Mark III")]
    public void Search_ignores_spaces_underscores_and_case(string query, string field)
    {
        Assert.True(EspSearch.Matches(field, query, EspSearch.Normalize(query)));
    }

    [Fact]
    public void Search_still_rejects_non_matches()
    {
        Assert.False(EspSearch.Matches("Stimpak", "ghost boy", EspSearch.Normalize("ghost boy")));
        Assert.False(EspSearch.Matches(null, "x", "x"));
        Assert.False(EspSearch.MatchesWords(EspSearch.Words("ghost boy"), "Stimpak", "Stimpak"));
        Assert.False(EspSearch.MatchesWords(EspSearch.Words("brain jar"), "Brain Fungus", "BrainFungus"));
        Assert.False(EspSearch.MatchesWords(EspSearch.Words(""), "Brain in a Jar", null));
    }

    [Theory]
    [InlineData("SeventySix - 01UpdateMain.ba2", "Main", 1)]
    [InlineData("SeventySix - 00UpdateMain.ba2", "Main", 0)]
    [InlineData(@"D:\Data\SeventySix - 12UpdateTextures.ba2", "Textures", 12)]
    [InlineData("SeventySix - 00UpdateTextures.ba2", "Main", -1)]
    [InlineData("SeventySix - 01UpdateStream.ba2", "Main", -1)]
    [InlineData("SeventySix - Meshes.ba2", "Main", -1)]
    [InlineData("MyMod - 01UpdateMain.ba2", "Main", -1)]
    public void Update_archive_numbers_are_recognized(string file, string kind, int expected)
    {
        Assert.Equal(expected, F76ManagerApp.Managers.GameTextureIndex.UpdateArchiveNumber(file, kind));
    }

    [Theory]
    [InlineData("meshes/data/meshes/setdressing/signage/signclarksburg_patch01.nif", "meshes/setdressing/signage/signclarksburg_patch01.nif")]
    [InlineData(@"meshes\current\build\pc\data\meshes\props\royaljelly.nif", "meshes/props/royaljelly.nif")]
    [InlineData(@"meshes/c:/projects/fallout4/build/pc/data/meshes/armor/leather/m_arm_lite_l_1stperson.nif", "meshes/armor/leather/m_arm_lite_l_1stperson.nif")]
    [InlineData("SetDressing/Foo.nif", "meshes/setdressing/foo.nif")]
    [InlineData("meshes/props/royaljelly.nif", "meshes/props/royaljelly.nif")]
    public void Mesh_paths_drop_build_machine_prefixes(string raw, string expected)
    {
        Assert.Equal(expected, EspMeshResolver.NormalizeMesh(raw));
    }

    [Fact]
    public void Pts_update_meshes_resolve_from_newer_update_archive()
    {
        const string ptsData = @"D:\Steam\steamapps\common\Fallout 76 Playtest\Data";
        if (!File.Exists(Path.Combine(ptsData, "SeventySix - 01UpdateMain.ba2"))) return;
        var archives = EspMeshResolver.MeshArchivesFor(ptsData);
        Assert.EndsWith("SeventySix - 01UpdateMain.ba2", archives[0]);
        Assert.EndsWith("SeventySix - 00UpdateMain.ba2", archives[1]);
        var bytes = F76ManagerApp.Managers.BA2Utility.ReadEntryBytes(archives[0],
            "meshes/setdressing/rtsv_assets/rtsv_braininjar_brainproject/rtsv_braininjar_brainproject_camp.nif");
        Assert.NotEmpty(bytes);
    }

    [Theory]
    [InlineData("brains in jars", "Brain in a Jar", "RTSV_SQ01_BrainInJar")]
    [InlineData("brain jar", "Brain in a Jar", "RTSV_SQ01_BrainInJar")]
    [InlineData("jars brain", "Brain in a Jar", "RTSV_SQ01_BrainInJar")]
    [InlineData("jars", "Brain in a Jar", "RTSV_SQ01_BrainInJar")]
    [InlineData("berries", "Mutfruit Berry", "MutBerry")]
    [InlineData("boxes", "Ammo Box", "AmmoBox")]
    public void Search_matches_every_word_in_any_order_and_plural(string query, string name, string editorId)
    {
        Assert.True(EspSearch.MatchesWords(EspSearch.Words(query), name, editorId));
    }

    [Theory]
    [InlineData("StealthOutline1")]
    [InlineData("Pink Cloak")]
    [InlineData("ESP_AlreadyPrefixed")]
    public void Outline_name_and_bundle_key_map_to_same_settings_file(string name)
    {
        string stem = StealthOutlineStore.StemForName(name);
        string bundleKey = "Bundles/" + EspBuilder.MakeEspFileName(name);
        Assert.Equal(stem, StealthOutlineStore.StemForBundle(bundleKey));
        Assert.Equal(stem, StealthOutlineStore.StemForBundle(@"C:\x\Bundles\" + EspBuilder.MakeEspFileName(name)));
        Assert.StartsWith("ESP_", stem);
    }
}
