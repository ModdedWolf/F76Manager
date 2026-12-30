using System;
using System.IO;
using System.Linq;
using F76ManagerApp.Managers;
using Xunit;

public class NxmProxyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "F76M Nxm " + Guid.NewGuid().ToString("N"));
    private const string Link = "nxm://skyrimspecialedition/mods/12/files/34?key=a_b-C&expires=99&user_id=7";

    public NxmProxyTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    private string Exe(string name)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllText(path, "");
        return path;
    }

    [Theory]
    [InlineData("nxm://fallout76/mods/1/files/2?key=x&expires=1", false)]
    [InlineData("NXM://Fallout76/mods/1/files/2", false)]
    [InlineData("nxm://fallout76/collections/abc/revisions/3", false)]
    [InlineData(Link, true)]
    [InlineData("nxm://fallout4/mods/1/files/2", true)]
    [InlineData("nxm://eafc25/mods/1/files/2", true)]
    [InlineData("nxm://stardewvalley/collections/abc/revisions/3", true)]
    [InlineData("https://www.nexusmods.com/skyrim", false)]
    [InlineData("SHOW", false)]
    [InlineData(null, false)]
    public void OnlyNexusLinksForOtherGamesArePassedOn(string? url, bool other) =>
        Assert.Equal(other, NxmProxy.IsOtherGameLink(url));

    [Fact]
    public void VortexGetsTheLinkAsADownload()
    {
        string exe = Exe("Vortex.exe");
        var start = NxmProxy.BuildStartInfo(NxmProxy.CommandForExe(exe), Link)!;

        Assert.Equal(exe, start.FileName);
        Assert.Equal(new[] { "-d", Link }, start.ArgumentList);
    }

    [Fact]
    public void ModOrganizerUsesItsLinkHelperWhenPresent()
    {
        string exe = Exe("ModOrganizer.exe");
        Assert.Equal(exe, NxmProxy.BuildStartInfo(NxmProxy.CommandForExe(exe), Link)!.FileName);

        string helper = Exe("nxmhandler.exe");
        var start = NxmProxy.BuildStartInfo(NxmProxy.CommandForExe(exe), Link)!;
        Assert.Equal(helper, start.FileName);
        Assert.Equal(new[] { Link }, start.ArgumentList);
    }

    [Fact]
    public void ALinkCannotAddExtraArguments()
    {
        string sneaky = "nxm://skyrim/mods/1/files/2?key=\" --install \"evil";
        var start = NxmProxy.BuildStartInfo($"\"{Exe("Vortex.exe")}\" \"-d\" \"%1\"", sneaky)!;
        Assert.Equal(new[] { "-d", sneaky }, start.ArgumentList);
    }

    [Theory]
    [InlineData("F76Manager.exe")]
    [InlineData("F76ManagerApp.exe")]
    [InlineData("F76Manager (1).exe")]
    [InlineData("F76 Manager.exe")]
    public void NeverPassesLinksToAnotherCopyOfItself(string name) =>
        Assert.False(NxmProxy.IsUsable(NxmProxy.CommandForExe(Exe(name))));

    [Fact]
    public void SkipsManagersThatWereUninstalled()
    {
        Assert.True(NxmProxy.IsUsable(NxmProxy.CommandForExe(Exe("Vortex.exe"))));
        Assert.False(NxmProxy.IsUsable(NxmProxy.CommandForExe(Path.Combine(_dir, "Gone.exe"))));
        Assert.False(NxmProxy.IsUsable(""));
    }

    [Fact]
    public void EachGameGoesToItsOwnManagerAndTheRestToEverythingElse()
    {
        var config = new NxmProxyConfig();
        var vortex = config.AddApp("Vortex", Exe("Vortex.exe"));
        var other = config.AddApp("Other", Exe("Other.exe"));
        config.EverythingElse = vortex.Id;
        config.Games.Add(new NxmGame { Game = "https://www.nexusmods.com/games/SkyrimSpecialEdition/mods/3", App = other.Id });
        config.Games.Add(new NxmGame { Game = "fallout76", App = other.Id });
        config.Games.Add(new NxmGame { Game = "", App = other.Id });
        config.Games.Add(new NxmGame { Game = "fallout4", App = "removed" });

        string file = Path.Combine(_dir, "Settings", "nxm-proxy.json");
        config.Clean().Save(file);
        var loaded = NxmProxyConfig.Load(file);

        Assert.Equal("skyrimspecialedition", Assert.Single(loaded.Games).Game);
        Assert.Equal(other.Location, loaded.CommandFor("SkyrimSpecialEdition"));
        Assert.Equal(vortex.Location, loaded.CommandFor("eafc25"));
        loaded.EverythingElse = "";
        Assert.Null(loaded.CommandFor("eafc25"));
    }

    [Fact]
    public void ReadsTheSetupFromVortexsOwnProxy()
    {
        string vortex = Exe("Vortex.exe"), me3 = Exe("ME3 Tweaks.exe"), self = Exe("F76Manager.exe");
        string toml = $"[games]\r\n_ = \"Vortex\"\r\nfallout76 = \"F76 Manager\"\r\nmasseffect3 = \"ME3\"\r\n\r\n[managers]\r\n" +
            $"Vortex = '\"{vortex}\" --download %1'\r\n\"F76 Manager\" = '\"{self}\" \"%1\"'\r\n" +
            $"ME3 = \"\\\"{me3.Replace("\\", "\\\\")}\\\" --nxmlink %1\"\r\n\r\n[pipes]\r\nVortex = \"vortex_download\"\r\n";

        var config = NxmProxyConfig.FromVortexProxy(toml);

        Assert.Equal(new[] { "Vortex", "ME3" }, config.Apps.Select(a => a.Name));
        Assert.Equal(vortex, config.CommandFor("skyrim"));
        Assert.Equal("masseffect3", Assert.Single(config.Games).Game);
        var start = NxmProxy.BuildStartInfo(config.CommandFor("masseffect3")!, Link)!;
        Assert.Equal(me3, start.FileName);
        Assert.Equal(new[] { "--nxmlink", Link }, start.ArgumentList);
    }

    [Fact]
    public void ALocationWorksWithoutQuotesEvenWithSpaces()
    {
        string exe = Exe("My Manager.exe");
        Assert.True(NxmProxy.IsUsable(exe));
        Assert.Equal(new[] { Link }, NxmProxy.BuildStartInfo(exe, Link)!.ArgumentList);

        var start = NxmProxy.BuildStartInfo(exe + " --nxmlink %1 --quiet", Link)!;
        Assert.Equal(exe, start.FileName);
        Assert.Equal(new[] { "--nxmlink", Link, "--quiet" }, start.ArgumentList);
        Assert.Equal(new[] { "-d", Link }, NxmProxy.BuildStartInfo(Exe("Vortex.exe"), Link)!.ArgumentList);
    }

    [Fact]
    public void TheGameListIsShortenedWithTheMostModdedGamesFirst()
    {
        string json = """[{"name":"Small","domain_name":"small","mods":2},{"name":"Fallout 76","domain_name":"fallout76","mods":9},{"name":"Big","domain_name":"big","mods":50}]""";
        Assert.Equal("""[["big","Big"],["small","Small"]]""", NexusGameList.Shorten(json));
    }

    [Fact]
    public void ALinkThatComesStraightBackIsNotSentAgain()
    {
        string file = Path.Combine(_dir, "last.txt");
        var now = DateTime.UtcNow;

        Assert.False(NxmProxy.JustForwarded(file, Link, now));
        Assert.True(NxmProxy.JustForwarded(file, Link, now.AddSeconds(1)));
        Assert.False(NxmProxy.JustForwarded(file, Link + "2", now.AddSeconds(2)));
        Assert.False(NxmProxy.JustForwarded(file, Link + "2", now.AddMinutes(1)));
        Assert.DoesNotContain("a_b-C", File.ReadAllText(file));
    }

    [Fact]
    public void FindsModOrganizerFromItsLinkList()
    {
        string ini = "[handlers]\r\nsize=2\r\n1\\games=skyrimse\r\n1\\executable=C:\\\\Tools\\\\MO2\\\\ModOrganizer.exe\r\n" +
                     "2\\executable=\"D:/My Mods/ModOrganizer.exe\"\r\n3\\executable=C:\\\\F76Manager.exe\r\n";
        Assert.Equal(new[] { @"C:\Tools\MO2\ModOrganizer.exe", @"D:\My Mods\ModOrganizer.exe" },
            NxmProxy.ModOrganizerPaths(ini).ToArray());
    }
}
