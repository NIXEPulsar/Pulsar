using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pulsar.Core.Gaming;

public sealed record KnownGame(string Id, string Name, string[] ProcessNames, string[] ProcessPrefixes, string Advice);

public sealed record DetectedGame(
    string Id, string Name, string Source, string? InstallDirectory, string? ExePath, bool Installed);

/// <summary>Jeux pour lesquels PULSAR fournit un profil dédié (le processus à mesurer est connu à l'avance).</summary>
public static class KnownGames
{
    public static readonly IReadOnlyList<KnownGame> All = new KnownGame[]
    {
        new("valorant", "Valorant", new[] { "VALORANT-Win64-Shipping" }, Array.Empty<string>(),
            "Jeu protégé par l'anti-triche Riot Vanguard. PULSAR ne s'injecte jamais dans le jeu : la mesure passe par les événements Windows (ETW)."),
        new("fortnite", "Fortnite", new[] { "FortniteClient-Win64-Shipping" }, Array.Empty<string>(),
            "Jeu protégé par Easy Anti-Cheat. Aucune injection : la mesure passe par les événements Windows (ETW)."),
        new("gta5", "GTA V / GTA RP", new[] { "GTA5", "GTA5_Enhanced" }, new[] { "FiveM_" },
            "Couvre GTA V et GTA RP (FiveM). Le processus mesuré est celui du jeu en cours (GTA5 ou FiveM_*_GTAProcess)."),
        new("minecraft", "Minecraft", new[] { "Minecraft.Windows" }, Array.Empty<string>(),
            "Édition Bedrock (Minecraft.Windows) ou Java (javaw : choisissez-la dans « Mesurer un autre programme »). Aucune injection : mesure par événements Windows (ETW)."),
    };

    public static KnownGame? ByProcess(string processName)
    {
        foreach (var g in All)
        {
            if (g.ProcessNames.Any(n => n.Equals(processName, StringComparison.OrdinalIgnoreCase))) return g;
            if (g.ProcessPrefixes.Any(p => processName.StartsWith(p, StringComparison.OrdinalIgnoreCase)) &&
                processName.Contains("GTAProcess", StringComparison.OrdinalIgnoreCase)) return g;
        }
        return null;
    }
}

public sealed record RunningGame(DetectedGame Game, string ProcessName, int ProcessId);

public static class GameMatcher
{
    private static string BaseName(string path)
    {
        var f = path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
        var dot = f.LastIndexOf('.');
        return dot > 0 ? f[..dot] : f;
    }

    /// <summary>Associe les processus en cours aux jeux détectés/connus (par nom d'exécutable ou profil connu).</summary>
    public static IReadOnlyList<RunningGame> Match(IEnumerable<(string Name, int Pid)> processes, IReadOnlyList<DetectedGame> games)
    {
        var result = new List<RunningGame>();
        foreach (var (name, pid) in processes)
        {
            var known = KnownGames.ByProcess(name);
            var game = known is not null
                ? games.FirstOrDefault(g => g.Id == known.Id)
                : games.FirstOrDefault(g => g.ExePath is not null &&
                    string.Equals(BaseName(g.ExePath), name, StringComparison.OrdinalIgnoreCase));
            if (game is not null) result.Add(new RunningGame(game, name, pid));
        }
        return result;
    }
}

public static partial class LauncherParsers
{
    // ---- Steam ----
    public static IReadOnlyList<string> ParseSteamLibraries(string libraryFoldersVdf) =>
        SteamPathRegex().Matches(libraryFoldersVdf).Select(m => m.Groups[1].Value.Replace(@"\\", @"\")).Distinct().ToList();

    public sealed record SteamApp(string AppId, string Name, string InstallDir);

    public static SteamApp? ParseSteamManifest(string acf)
    {
        string? Get(string key)
        {
            var m = Regex.Match(acf, "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }
        var id = Get("appid"); var name = Get("name"); var dir = Get("installdir");
        if (id is null || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(dir)) return null;
        // Composants Steam qui ne sont pas des jeux.
        if (id == "228980" || name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Steamworks", StringComparison.OrdinalIgnoreCase))
            return null;
        return new SteamApp(id, name, dir);
    }

    // ---- Epic Games ----
    public sealed record EpicApp(string Name, string InstallLocation, string? LaunchExecutable);

    public static EpicApp? ParseEpicManifest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string? S(string p) => r.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var name = S("DisplayName"); var loc = S("InstallLocation");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(loc)) return null;
            return new EpicApp(name, loc, S("LaunchExecutable"));
        }
        catch (JsonException) { return null; }
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SteamPathRegex();
}
