using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using F76ManagerApp;
using F76ManagerApp.Managers;
using Xunit;
using Meta = F76ManagerApp.Managers.ModManager.ModMetadata;

public class PresetImportIsolationTests
{
    [Fact]
    public void ApplyLoadOrderToMetadata_transfers_imported_preset_order_over_existing_load_order()
    {
        var metadata = new Dictionary<string, Meta>(StringComparer.OrdinalIgnoreCase)
        {
            ["ModA.ba2"] = new Meta { Name = "ModA", LoadOrder = 0, IsEnabled = true },
            ["ModB.ba2"] = new Meta { Name = "ModB", LoadOrder = 1, IsEnabled = true },
            ["Disabled/ModC.ba2"] = new Meta { Name = "ModC", LoadOrder = 2, IsEnabled = false },
            ["OtherPresetOnly.ba2"] = new Meta { Name = "Other", LoadOrder = 3, IsEnabled = false },
        };

        bool changed = ModManager.ApplyLoadOrderToMetadata(
            metadata,
            new[] { "ModC.ba2", "ModB.ba2", "ModA.ba2" });

        Assert.True(changed);
        Assert.Equal(0, metadata["Disabled/ModC.ba2"].LoadOrder);
        Assert.Equal(1, metadata["ModB.ba2"].LoadOrder);
        Assert.Equal(2, metadata["ModA.ba2"].LoadOrder);
        Assert.Equal(3, metadata["OtherPresetOnly.ba2"].LoadOrder);
    }

    [Fact]
    public void ApplyLoadOrderToMetadata_restores_original_preset_order_when_switching_back()
    {
        var metadata = new Dictionary<string, Meta>(StringComparer.OrdinalIgnoreCase)
        {
            ["ModC.ba2"] = new Meta { Name = "ModC", LoadOrder = 0, IsEnabled = true },
            ["ModB.ba2"] = new Meta { Name = "ModB", LoadOrder = 1, IsEnabled = true },
            ["ModA.ba2"] = new Meta { Name = "ModA", LoadOrder = 2, IsEnabled = false },
            ["Unassigned.ba2"] = new Meta { Name = "Unassigned", LoadOrder = ModManager.UnassignedLoadOrder, IsEnabled = false },
        };

        ModManager.ApplyLoadOrderToMetadata(metadata, new[] { "ModA.ba2", "ModB.ba2", "ModC.ba2" });

        Assert.Equal(0, metadata["ModA.ba2"].LoadOrder);
        Assert.Equal(1, metadata["ModB.ba2"].LoadOrder);
        Assert.Equal(2, metadata["ModC.ba2"].LoadOrder);
        Assert.Equal(ModManager.UnassignedLoadOrder, metadata["Unassigned.ba2"].LoadOrder);
    }

    [Fact]
    public void DeriveLoadOrderFromMetadata_recovers_order_from_legacy_pack_metadata()
    {
        var incoming = new Dictionary<string, Meta>(StringComparer.OrdinalIgnoreCase)
        {
            ["Alpha.ba2"] = new Meta { LoadOrder = 20 },
            ["Disabled/Beta.ba2"] = new Meta { LoadOrder = 5 },
            ["Gamma.ba2"] = new Meta { LoadOrder = 10 },
            ["Unrelated.ba2"] = new Meta { LoadOrder = 0 },
        };

        var derived = ModManager.DeriveLoadOrderFromMetadata(
            incoming,
            new[] { "Alpha.ba2", "Beta.ba2", "Gamma.ba2", "MissingMeta.ba2" });

        Assert.Equal(new[] { "Beta.ba2", "Gamma.ba2", "Alpha.ba2", "MissingMeta.ba2" }, derived);
    }

    [Fact]
    public void RewriteModPresetKeys_updates_loadOrder_alongside_mods_and_enabled()
    {
        string json = """
            {
              "Default": {
                "Mods": ["Old.ba2", "Keep.ba2"],
                "Enabled": ["Old.ba2"],
                "LoadOrder": ["Keep.ba2", "Old.ba2"],
                "ReceiveUpdates": false
              }
            }
            """;

        string rewritten = Form1.RewriteModPresetKeys(
            json,
            k => k.Equals("Old.ba2", StringComparison.OrdinalIgnoreCase) ? "New.ba2" : k,
            out int changed);

        Assert.Equal(3, changed);
        Assert.Contains("\"LoadOrder\":[\"Keep.ba2\",\"New.ba2\"]", rewritten);
        Assert.DoesNotContain("Old.ba2", rewritten);
    }
}
