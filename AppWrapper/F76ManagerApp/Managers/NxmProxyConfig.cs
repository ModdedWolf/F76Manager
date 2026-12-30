using System.Text.Json;
using System.Text.RegularExpressions;

namespace F76ManagerApp.Managers;

public sealed class NxmApp
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Location { get; set; } = "";
}

public sealed class NxmGame
{
    public string Game { get; set; } = "";
    public string Name { get; set; } = "";
    public string App { get; set; } = "";
}

public sealed class NxmProxyConfig
{
    public bool Enabled { get; set; } = true;
    public List<NxmApp> Apps { get; set; } = new();
    public List<NxmGame> Games { get; set; } = new();
    public string EverythingElse { get; set; } = "";

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private static readonly object FileLock = new();

    public static string DefaultFile => Path.Combine(AppPaths.SettingsFolder, "nxm-proxy.json");

    public static NxmProxyConfig Load(string? file = null)
    {
        file ??= DefaultFile;
        lock (FileLock)
        {
            try
            {
                if (File.Exists(file)
                    && JsonSerializer.Deserialize<NxmProxyConfig>(File.ReadAllText(file), Json) is { } saved)
                    return saved.Clean();
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
            }
        }
        var detected = NxmProxy.DetectSetup();
        try
        {
            if (detected.Apps.Count > 0 && !File.Exists(file)) detected.Save(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return detected;
    }

    public void Save(string? file = null)
    {
        file ??= DefaultFile;
        lock (FileLock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, file, true);
        }
    }

    public string? CommandFor(string game)
    {
        string id = Games.FirstOrDefault(g => g.Game.Equals(game, StringComparison.OrdinalIgnoreCase))?.App ?? EverythingElse;
        return Apps.FirstOrDefault(a => a.Id == id)?.Location;
    }

    public NxmApp AddApp(string name, string location)
    {
        var app = new NxmApp { Id = Guid.NewGuid().ToString("N")[..8], Name = name, Location = location };
        Apps.Add(app);
        return app;
    }

    public NxmProxyConfig Clean()
    {
        Apps = (Apps ?? new()).Where(a => a != null && !string.IsNullOrWhiteSpace(a.Id) && !string.IsNullOrWhiteSpace(a.Location))
            .DistinctBy(a => a.Id).ToList();
        foreach (var app in Apps)
        {
            app.Location = app.Location.Trim();
            app.Name = string.IsNullOrWhiteSpace(app.Name) ? NxmProxy.NameFor(app.Location) : app.Name.Trim();
        }
        Games = (Games ?? new()).Where(g => g != null).ToList();
        foreach (var game in Games)
        {
            game.Game = GameId(game.Game);
            if (string.IsNullOrWhiteSpace(game.Name)) game.Name = game.Game;
        }
        Games = Games.Where(g => g.Game.Length > 0 && g.Game != NxmProxy.OwnGame && Apps.Any(a => a.Id == g.App))
            .DistinctBy(g => g.Game).ToList();
        if (Apps.All(a => a.Id != EverythingElse)) EverythingElse = "";
        return this;
    }

    public static string GameId(string? text)
    {
        text = (text ?? "").Trim().ToLowerInvariant();
        var address = Regex.Match(text, @"nexusmods\.com/(?:games/)?([a-z0-9]+)");
        return address.Success ? address.Groups[1].Value : Regex.Replace(text, "[^a-z0-9]", "");
    }

    public static NxmProxyConfig FromVortexProxy(string toml)
    {
        var config = new NxmProxyConfig();
        var games = new List<(string Game, string Manager)>();
        string section = "";
        foreach (string raw in toml.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith('[')) { section = line.Trim('[', ']', ' '); continue; }
            var pair = Regex.Match(line, @"^(""(?:[^""\\]|\\.)*""|'[^']*'|[\w-]+)\s*=\s*(""(?:[^""\\]|\\.)*""|'[^']*')");
            if (!pair.Success) continue;
            string key = Text(pair.Groups[1].Value), value = Text(pair.Groups[2].Value);
            if (section == "managers")
            {
                string location = NxmProxy.Simplify(value);
                if (NxmProxy.IsUsable(location)) config.AddApp(key, location);
            }
            else if (section == "games") games.Add((key, value));
        }
        foreach (var (game, manager) in games)
        {
            string id = config.Apps.FirstOrDefault(a => a.Name == manager)?.Id ?? "";
            if (game == "_") config.EverythingElse = id;
            else config.Games.Add(new NxmGame { Game = game, App = id });
        }
        return config.Clean();

        static string Text(string value) => value[0] switch
        {
            '\'' => value[1..^1],
            '"' => Regex.Replace(value[1..^1], @"\\(.)", "$1"),
            _ => value
        };
    }
}
