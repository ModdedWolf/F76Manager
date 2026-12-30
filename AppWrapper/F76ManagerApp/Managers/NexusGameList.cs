using System.Text.Json;

namespace F76ManagerApp.Managers;

public static class NexusGameList
{
    private const string Address = "https://data.nexusmods.com/file/nexus-data/games.json";
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30) };

    private static string CacheFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "F76Manager", "nexus-games.json");

    public static async Task<string> GetJsonAsync()
    {
        string file = CacheFile;
        if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < MaxAge)
            return await File.ReadAllTextAsync(file).ConfigureAwait(false);
        try
        {
            string games = Shorten(await Client.GetStringAsync(Address).ConfigureAwait(false));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, games).ConfigureAwait(false);
            return games;
        }
        catch when (File.Exists(file))
        {
            return await File.ReadAllTextAsync(file).ConfigureAwait(false);
        }
    }

    public static string Shorten(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var games = doc.RootElement.EnumerateArray()
            .Select(g => (
                Id: g.GetProperty("domain_name").GetString() ?? "",
                Name: g.GetProperty("name").GetString() ?? "",
                Mods: g.TryGetProperty("mods", out var mods) && mods.TryGetInt64(out long count) ? count : 0))
            .Where(g => g.Id.Length > 0 && g.Name.Length > 0 && g.Id != NxmProxy.OwnGame)
            .OrderByDescending(g => g.Mods)
            .Select(g => new[] { g.Id, g.Name });
        return JsonSerializer.Serialize(games);
    }
}
