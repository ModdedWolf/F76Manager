using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using F76ManagerApp;
using F76ManagerApp.Managers;
using Xunit;
using Meta = F76ManagerApp.Managers.ModManager.ModMetadata;

public class CreationBranchSeparationTests
{
    private static Dictionary<string, Meta> Branch(params (string Key, Meta Value)[] entries)
    {
        var dict = new Dictionary<string, Meta>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in entries)
            dict[key] = value;
        return dict;
    }

    private static Meta Creation(bool enabled = false, params string[] files) => new Meta
    {
        Name = "Creation",
        IsBundle = true,
        IsEnabled = enabled,
        Files = files.ToList()
    };

    [Fact]
    public void Creation_known_only_to_other_branch_is_not_listed()
    {
        var current = Branch();
        var other = Branch(("Bundles/ESP_Foo.ba2", Creation(true, "Bundles/ESP_Foo.ba2")));

        Assert.False(ModManager.ShouldListCreation(current, other, "Bundles/ESP_Foo.ba2"));
    }

    [Fact]
    public void Creation_known_to_other_branch_through_files_is_not_listed()
    {
        var current = Branch();
        var other = Branch(("Bundles/Foo - Main.ba2", Creation(false, "Bundles/Foo - Main.ba2", "Foo - Textures.ba2")));

        Assert.False(ModManager.ShouldListCreation(current, other, "Bundles/foo - textures.BA2"));
    }

    [Fact]
    public void Unknown_creation_file_is_adopted()
    {
        var current = Branch(("Bundles/Other.ba2", Creation()));
        var other = Branch(("Bundles/Another.ba2", Creation()));

        Assert.True(ModManager.ShouldListCreation(current, other, "Bundles/ESP_New.ba2"));
        Assert.True(ModManager.ShouldListCreation(current, null, "Bundles/ESP_New.ba2"));
    }

    [Fact]
    public void Creation_known_to_both_branches_is_listed()
    {
        var current = Branch(("bundles/esp_foo.ba2", Creation()));
        var other = Branch(("Bundles/ESP_Foo.ba2", Creation(true)));

        Assert.True(ModManager.ShouldListCreation(current, other, "Bundles/ESP_Foo.ba2"));
    }

    [Fact]
    public void Transfer_copies_entry_disabled_with_display_fields()
    {
        var source = Branch(("Bundles/ESP_Foo.ba2", new Meta
        {
            Name = "Foo Glow",
            Author = "Me",
            Details = "Glowing things",
            Version = "2.1",
            Category = "Visuals",
            URL = "https://example.invalid/foo",
            IsBundle = true,
            IsEnabled = true,
            LoadOrder = 3,
            Files = new List<string> { "Bundles/ESP_Foo.ba2", "ESP_Foo - Textures.ba2" }
        }));
        var target = Branch();

        var result = ModManager.CopyCreationEntry(source, target, "Bundles/ESP_Foo.ba2", "Bundles/ESP_Foo.ba2");

        Assert.Equal(ModManager.CreationTransferResult.Copied, result);
        var copied = target["Bundles/ESP_Foo.ba2"];
        Assert.False(copied.IsEnabled);
        Assert.True(copied.IsBundle);
        Assert.Equal("Foo Glow", copied.Name);
        Assert.Equal("Me", copied.Author);
        Assert.Equal("Glowing things", copied.Details);
        Assert.Equal("2.1", copied.Version);
        Assert.Equal("Visuals", copied.Category);
        Assert.Equal("https://example.invalid/foo", copied.URL);
        Assert.Equal(new[] { "Bundles/ESP_Foo.ba2", "ESP_Foo - Textures.ba2" }, copied.Files);
        Assert.NotSame(source["Bundles/ESP_Foo.ba2"].Files, copied.Files);
        Assert.True(source["Bundles/ESP_Foo.ba2"].IsEnabled);
    }

    [Fact]
    public void Transfer_reports_already_present_and_keeps_target_entry()
    {
        var source = Branch(("Bundles/ESP_Foo.ba2", Creation(true, "Bundles/ESP_Foo.ba2")));
        var existing = Creation(true, "Bundles/ESP_Foo.ba2");
        existing.Name = "Target name";
        var target = Branch(("Bundles/ESP_Foo.ba2", existing));

        var result = ModManager.CopyCreationEntry(source, target, "Bundles/ESP_Foo.ba2", "Bundles/ESP_Foo.ba2");

        Assert.Equal(ModManager.CreationTransferResult.AlreadyPresent, result);
        Assert.Equal("Target name", target["Bundles/ESP_Foo.ba2"].Name);
        Assert.True(target["Bundles/ESP_Foo.ba2"].IsEnabled);
    }

    [Fact]
    public void Transfer_of_missing_entry_reports_not_found()
    {
        var target = Branch();

        var result = ModManager.CopyCreationEntry(Branch(), target, "", "Bundles/ESP_Foo.ba2");

        Assert.Equal(ModManager.CreationTransferResult.NotFound, result);
        Assert.Empty(target);
    }

    [Fact]
    public void Delete_keeps_shared_file_when_other_branch_references_it()
    {
        var other = Branch(("Bundles/ESP_Foo.ba2", Creation(false, "Bundles/ESP_Foo.ba2", "ESP_Foo - Textures.ba2")));

        Assert.True(ModManager.MetadataReferencesCreationFile(other, "Bundles/ESP_Foo.ba2"));
        Assert.True(ModManager.MetadataReferencesCreationFile(other, "ESP_Foo - Textures.ba2"));
        Assert.False(ModManager.MetadataReferencesCreationFile(other, "Bundles/ESP_Bar.ba2"));
        Assert.False(ModManager.MetadataReferencesCreationFile(Branch(), "Bundles/ESP_Foo.ba2"));
    }

    [Fact]
    public void Cleanup_removes_missing_and_disabled_live_duplicates_only()
    {
        var pts = Branch(
            ("Bundles/Missing.ba2", Creation(true)),
            ("Bundles/SharedDisabled.ba2", Creation(false)),
            ("Bundles/SharedEnabled.ba2", Creation(true)),
            ("Bundles/PtsOnly.ba2", Creation(false)),
            ("SomeMod.esp", new Meta { IsEnabled = false }));
        var live = Branch(
            ("Bundles/SharedDisabled.ba2", Creation(true)),
            ("bundles/sharedenabled.ba2", Creation(true)),
            ("SomeMod.esp", new Meta()));
        var onDisk = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SharedDisabled.ba2", "SharedEnabled.ba2", "PtsOnly.ba2"
        };

        var removed = ModManager.PlanPtsCreationCleanup(pts, live, onDisk.Contains);

        Assert.Equal(
            new[] { "Bundles/Missing.ba2", "Bundles/SharedDisabled.ba2" },
            removed.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    [Fact]
    public void Cleanup_removes_keys_from_every_preset_list()
    {
        string json = "{\"Default\":{\"Mods\":[\"Bundles/Gone.ba2\",\"Keep.esp\"],\"Enabled\":[\"bundles\\\\gone.ba2\",\"Keep.esp\"],\"ReceiveUpdates\":true}," +
                      "\"Other\":{\"Mods\":[\"Bundles/Gone.ba2\"],\"Enabled\":[]}}";
        var remove = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Bundles/Gone.ba2" };

        string rewritten = Form1.RewriteModPresetKeys(json, k => remove.Contains(k.Replace('\\', '/')) ? null : k, out int changed);

        Assert.Equal(3, changed);
        using var doc = JsonDocument.Parse(rewritten);
        var def = doc.RootElement.GetProperty("Default");
        Assert.Equal(new[] { "Keep.esp" }, def.GetProperty("Mods").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Equal(new[] { "Keep.esp" }, def.GetProperty("Enabled").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.True(def.GetProperty("ReceiveUpdates").GetBoolean());
        Assert.Equal(0, doc.RootElement.GetProperty("Other").GetProperty("Mods").GetArrayLength());
    }

    [Fact]
    public void Preset_rewrite_without_matches_returns_original_json()
    {
        string json = "{\"Default\":{\"Mods\":[\"Keep.esp\"],\"Enabled\":[]}}";

        string rewritten = Form1.RewriteModPresetKeys(json, k => k, out int changed);

        Assert.Equal(0, changed);
        Assert.Same(json, rewritten);
    }

    [Fact]
    public void Rename_rekeys_other_branch_entry_and_files()
    {
        var other = Branch(("Bundles/Foo.ba2", new Meta
        {
            Name = "Foo",
            IsBundle = true,
            IsEnabled = true,
            Files = new List<string> { "Bundles/Foo.ba2", "Foo - Textures.ba2", "Unrelated.ba2" }
        }));

        bool rekeyed = ModManager.RekeyCreationEntry(other, "Bundles/Foo.ba2", "Bundles/Bar.ba2",
            new List<(string, string)> { ("Bundles/Foo - Textures.ba2", "Bundles/Bar - Textures.ba2") });

        Assert.True(rekeyed);
        Assert.False(other.ContainsKey("Bundles/Foo.ba2"));
        var meta = other["Bundles/Bar.ba2"];
        Assert.Equal("Bar", meta.Name);
        Assert.True(meta.IsEnabled);
        Assert.Equal(new[] { "Bundles/Bar.ba2", "Bar - Textures.ba2", "Unrelated.ba2" }, meta.Files);
    }

    [Fact]
    public void Rename_leaves_other_branch_alone_when_it_lacks_the_key()
    {
        var other = Branch(("Bundles/Else.ba2", Creation()));

        Assert.False(ModManager.RekeyCreationEntry(other, "Bundles/Foo.ba2", "Bundles/Bar.ba2", null));
        Assert.Single(other);
    }
}
