using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using F76ManagerApp.Managers;
using Xunit;
using Meta = F76ManagerApp.Managers.ModManager.ModMetadata;

namespace F76ManagerApp.Tests;

/// <summary>Settings → "New Mod List Position": Top, Bottom and Random.</summary>
[Collection("Game paths")]
public class NewModListPositionTests : IDisposable
{
    private const string New = "New.ba2", Creation = "Bundles/MyCreation.ba2";
    private static readonly string[] Listed = { "A.ba2", "B.ba2", "C.ba2", "D.ba2", "E.ba2" };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "F76ListPos_" + Guid.NewGuid().ToString("N"));
    private readonly string _oldGame = AppPaths.GamePath, _oldDocs = AppPaths.DocumentsPath, _oldLocal = AppPaths.LocalAppDataPath;
    private readonly Dictionary<string, Meta> _before;
    private readonly ModManager _mods;
    private readonly Form1 _app;

    public NewModListPositionTests()
    {
        AppPaths.SetPlatform(false);
        AppPaths.GamePath = Path.Combine(_root, "Game");
        AppPaths.DocumentsPath = Path.Combine(_root, "Docs");
        AppPaths.LocalAppDataPath = Path.Combine(_root, "Local");
        Directory.CreateDirectory(AppPaths.DataPath);
        Directory.CreateDirectory(AppPaths.DocumentsPath);
        _mods = new ModManager(new GameConfigManager(_ => { }, (_, _) => { }), _ => { }, (_, _) => { });
        _before = _mods.LoadMetadataPublic();

        // The window itself is not opened; only its placement and preset code runs.
        _app = (Form1)RuntimeHelpers.GetUninitializedObject(typeof(Form1));
        GC.SuppressFinalize(_app);
        Set("_modManager", _mods);
        Set("activeModPreset", "Default");
        Set("logFolderPath", _root);
    }

    public void Dispose()
    {
        _mods.SaveMetadataPublic(_before);
        AppPaths.GamePath = _oldGame;
        AppPaths.DocumentsPath = _oldDocs;
        AppPaths.LocalAppDataPath = _oldLocal;
        try { Directory.Delete(_root, true); } catch { }
    }

    private static FieldInfo Field(string name) => typeof(Form1).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
    private void Set(string field, object value) => Field(field).SetValue(_app, value);

    private void Start(string setting, string[] order, params string[] presetOrder)
    {
        _mods.SaveMetadataPublic(order.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => new Meta
        {
            Name = x.k, IsEnabled = x.k != Creation, IsBundle = x.k == Creation, Files = new() { x.k }, LoadOrder = x.i
        }));
        Set("importModPlacement", ModManager.NormalizeImportModPlacement(setting));
        Set("modPresetsJson", JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Default"] = new { Mods = Listed.Append(Creation).Append(New), Enabled = Listed, LoadOrder = presetOrder }
        }));
    }

    private void Place(string key, bool addedToList = false) =>
        typeof(Form1).GetMethod("PlaceImportedModsWithSetting", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(_app, new object[] { new[] { key }, addedToList });

    /// <summary>What the app does when a creation is turned on in the creations tab.</summary>
    private void TurnOnCreation()
    {
        bool added = !_mods.IsCreationInList(Creation);
        _mods.UpdateModMetadata(Creation, new Meta { IsEnabled = true, LoadOrder = ModManager.UnassignedLoadOrder });
        Place(Creation, added);
    }

    private List<string> Order() => _mods.GetOrderedModKeys();

    private void AssertSpot(string setting, string key)
    {
        var order = Order();
        Assert.Equal(Listed, order.Where(k => Listed.Contains(k)));      // nobody else is shuffled
        if (setting == "top") Assert.Equal(key, order[0]);
        if (setting == "bottom") Assert.Equal(key, order[^1]);
        Assert.Contains(key, order);
    }

    [Theory, InlineData("top"), InlineData("bottom"), InlineData("random")]
    public void New_import_goes_where_the_setting_says(string setting)
    {
        Start(setting, Listed);
        var all = _mods.LoadMetadataPublic();
        all[New] = new Meta { Name = New, IsEnabled = true, Files = new() { New } };
        _mods.SaveMetadataPublic(all);
        Place(New);
        AssertSpot(setting, New);
    }

    [Theory]
    [InlineData("top", true), InlineData("top", false)]
    [InlineData("bottom", true), InlineData("bottom", false)]
    [InlineData("random", true), InlineData("random", false)]
    public void Creation_turned_on_again_follows_the_setting_not_its_old_spot(string setting, bool wasAtTop)
    {
        Start(setting, wasAtTop ? Listed.Prepend(Creation).ToArray() : Listed.Append(Creation).ToArray());
        TurnOnCreation();
        AssertSpot(setting, Creation);
        Assert.True(_mods.LoadMetadataPublic()[Creation].IsEnabled);
    }

    [Fact]
    public void Random_uses_every_spot()
    {
        var spots = new HashSet<int>();
        for (int i = 0; i < 200; i++)
        {
            Start("random", Listed.Prepend(Creation).ToArray());
            TurnOnCreation();
            AssertSpot("random", Creation);
            spots.Add(Order().IndexOf(Creation));
        }
        Assert.Equal(Enumerable.Range(0, Listed.Length + 1), spots.Order());
    }

    [Theory, InlineData("top"), InlineData("bottom"), InlineData("random")]
    public void Mods_already_in_the_list_stay_put(string setting)
    {
        var order = new[] { "A.ba2", "B.ba2", Creation, "C.ba2", "D.ba2", "E.ba2" };
        Start(setting, order);
        var all = _mods.LoadMetadataPublic();
        all[Creation].IsEnabled = true;
        _mods.SaveMetadataPublic(all);

        TurnOnCreation();       // already on
        Place("C.ba2");         // imported over itself
        Assert.Equal(order, Order());
    }

    [Theory, InlineData("top"), InlineData("bottom"), InlineData("random")]
    public void Applying_the_preset_again_keeps_the_new_spot(string setting)
    {
        // The preset remembers the creation at the opposite end.
        var old = setting == "top" ? Listed.Append(Creation).ToArray() : Listed.Prepend(Creation).ToArray();
        Start(setting, old, old);
        TurnOnCreation();
        var placed = Order();
        AssertSpot(setting, Creation);

        using var presets = JsonDocument.Parse((string)Field("modPresetsJson").GetValue(_app)!);
        var saved = presets.RootElement.GetProperty("Default").GetProperty("LoadOrder").EnumerateArray().Select(e => e.GetString()!).ToList();
        _mods.ApplyPresetLoadOrder(saved, syncIni: false);
        Assert.Equal(placed, Order());
    }

    [Theory]
    [InlineData("top", "top"), InlineData("bottom", "bottom"), InlineData("random", "random")]
    [InlineData("Bottom", "bottom"), InlineData(null, "top"), InlineData("nonsense", "top")]
    public void Saved_setting_is_read_back(string? saved, string used) =>
        Assert.Equal(used, ModManager.NormalizeImportModPlacement(saved));
}
