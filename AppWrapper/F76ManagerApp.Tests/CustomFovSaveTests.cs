using System;
using System.IO;
using F76ManagerApp.Managers;
using Xunit;

public class CustomFovSaveTests : IDisposable
{
    private readonly string _docs = Path.Combine(Path.GetTempPath(), "F76M_Fov_" + Guid.NewGuid().ToString("N"));
    private readonly GameConfigManager _config = new(_ => { }, (_, _) => { });

    private string Custom => Path.Combine(_docs, "Fallout76Custom.ini");
    private string Prefs => Path.Combine(_docs, "Fallout76Prefs.ini");

    public CustomFovSaveTests()
    {
        Directory.CreateDirectory(_docs);
        File.WriteAllText(Custom, "[Display]\r\nfDefaultWorldFOV=120\r\nfDefault1stPersonFOV=130\r\nfPipboy1stFOV=130\r\n");
        File.WriteAllText(Prefs, "[Camera]\r\nfTPWorldFOV=120.0000\r\nfFPWorldFOV=130.0000\r\n");
    }

    public void Dispose() => Directory.Delete(_docs, true);

    [Theory]
    [InlineData("fDefault1stPersonFOV", "120")]
    [InlineData("fDefault1stPersonFOV", "90")]
    [InlineData("fDefault1stPersonFOV", "135")]
    [InlineData("fPipboy1stFOV", "70")]
    [InlineData("fDefaultWorldFOV", "67.5")]
    public void SavesTheChosenFovEvenWhenItIsLowerThanBefore(string key, string value)
    {
        _config.SaveCustomFov(key, value, _docs, "Fallout76");

        Assert.Equal(value, _config.ReadIniValue(Custom, "Display", key));
    }

    [Fact]
    public void LoweringFirstPersonFovAlsoLowersTheCameraValue()
    {
        _config.SaveCustomFov("fDefault1stPersonFOV", "120", _docs, "Fallout76");

        Assert.Equal("120.0000", _config.ReadIniValue(Prefs, "Camera", "fFPWorldFOV"));
        Assert.Equal("120.0000", _config.ReadIniValue(Prefs, "Camera", "fTPWorldFOV"));
    }

    [Theory]
    [InlineData("[Display]\r\nfDefaultWorldFOV=90\r\n\r\n[Archive]\r\nsResourceArchive2List=MyMod.ba2\r\n")]
    [InlineData("[Archive]\r\nsResourceArchive2List=MyMod.ba2\r\n")]
    public void AddsTheFovLineWhenCustomIniLacksIt(string ini)
    {
        File.WriteAllText(Custom, ini);

        _config.SaveCustomFov("fDefault1stPersonFOV", "120", _docs, "Fallout76");
        _config.SaveCustomFov("fPipboy1stFOV", "80", _docs, "Fallout76");

        Assert.Equal("120", _config.ReadIniValue(Custom, "Display", "fDefault1stPersonFOV"));
        Assert.Equal("80", _config.ReadIniValue(Custom, "Display", "fPipboy1stFOV"));
        Assert.Equal("MyMod.ba2", _config.ReadIniValue(Custom, "Archive", "sResourceArchive2List"));
        Assert.Equal("120.0000", _config.ReadIniValue(Prefs, "Camera", "fFPWorldFOV"));
    }

    [Fact]
    public void CreatesCustomIniWhenThereIsNone()
    {
        File.Delete(Custom);

        _config.SaveCustomFov("fDefaultWorldFOV", "90", _docs, "Fallout76");

        Assert.Equal("90", _config.ReadIniValue(Custom, "Display", "fDefaultWorldFOV"));
        Assert.Equal("90.0000", _config.ReadIniValue(Prefs, "Camera", "fTPWorldFOV"));
    }

    [Fact]
    public void SavingAgainDoesNotAddASecondLine()
    {
        File.WriteAllText(Custom, "[Display]\r\n");

        _config.SaveCustomFov("fDefault1stPersonFOV", "120", _docs, "Fallout76");
        _config.SaveCustomFov("fDefault1stPersonFOV", "100", _docs, "Fallout76");

        Assert.Single(File.ReadAllLines(Custom), l => l.StartsWith("fDefault1stPersonFOV"));
        Assert.Equal("100", _config.ReadIniValue(Custom, "Display", "fDefault1stPersonFOV"));
    }
}
