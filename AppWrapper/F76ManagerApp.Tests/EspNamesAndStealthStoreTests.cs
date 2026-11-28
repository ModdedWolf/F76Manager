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
