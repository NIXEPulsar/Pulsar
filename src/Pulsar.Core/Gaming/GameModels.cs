using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pulsar.Core.Gaming;

public sealed record KnownGame(string Id, string Name, string[] ProcessNames, string[] ProcessPrefixes, string Advice);

public sealed record DetectedGame(
    string Id, string Name, string Source, string? InstallDirectory, string? ExePath, bool Installed,
    string? LaunchUri = null, string? CoverUrl = null);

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

    public sealed record SteamApp(string AppId, string Name, string InstallDir)
    {
        public string LaunchUri => "steam://rungameid/" + AppId;
        /// <summary>Jaquette publique du CDN de Steam (sans authentification). Peut ne pas exister pour certains jeux.</summary>
        public string CoverUrl => "https://cdn.cloudflare.steamstatic.com/steam/apps/" + AppId + "/library_600x900.jpg";
    }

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
    public sealed record EpicApp(string Name, string InstallLocation, string? LaunchExecutable, string? LaunchUri = null);

    public static EpicApp? ParseEpicManifest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string? S(string p) => r.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var name = S("DisplayName"); var loc = S("InstallLocation");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(loc)) return null;
            string? uri = null;
            var ns = S("CatalogNamespace"); var cat = S("CatalogItemId"); var app = S("AppName");
            if (!string.IsNullOrWhiteSpace(ns) && !string.IsNullOrWhiteSpace(cat) && !string.IsNullOrWhiteSpace(app))
                uri = "com.epicgames.launcher://apps/" + Uri.EscapeDataString(ns + ":" + cat + ":" + app) + "?action=launch&silent=true";
            return new EpicApp(name, loc, S("LaunchExecutable"), uri);
        }
        catch (JsonException) { return null; }
    }

    // ---- Ubisoft Connect / EA app / Battle.net / autres : entrées de désinstallation Windows ----
    public sealed record UninstallEntry(string DisplayName, string? Publisher, string? InstallLocation);
    public sealed record StoreGame(string Name, string Platform, string InstallDir);

    /// <summary>Classe une entrée de désinstallation Windows par éditeur ; null si ce n'est pas un jeu d'une plateforme connue.</summary>
    public static StoreGame? ClassifyUninstall(UninstallEntry e)
    {
        if (string.IsNullOrWhiteSpace(e.DisplayName) || string.IsNullOrWhiteSpace(e.InstallLocation)) return null;
        var name = e.DisplayName.Trim();
        var pub = (e.Publisher ?? "").ToLowerInvariant();
        string? platform = null;
        if (pub.Contains("blizzard")) platform = "Battle.net";
        else if (pub.Contains("ubisoft")) platform = "Ubisoft Connect";
        else if (pub.Contains("electronic arts") || pub.StartsWith("ea ") || pub == "ea") platform = "EA app";
        else if (pub.Contains("rockstar")) platform = "Rockstar Games";
        if (platform is null) return null;
        var lower = name.ToLowerInvariant();
        // Les lanceurs eux-mêmes et leurs composants ne sont pas des jeux.
        string[] skip = { "battle.net", "ubisoft connect", "uplay", "ea app", "ea desktop", "origin", "launcher", "redistributable", "social club", "agent" };
        if (skip.Any(lower.Contains)) return null;
        return new StoreGame(name, platform, e.InstallLocation.Trim().Trim('"'));
    }

    /// <summary>Ubisoft Connect : clé de registre Installs\&lt;id&gt; (InstallDir). Le nom est déduit du dossier.</summary>
    public static StoreGame? ParseUbisoftInstall(string id, string? installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir)) return null;
        var dir = installDir.Trim().TrimEnd('/', '\\').Replace('/', '\\');
        var name = dir[(dir.LastIndexOf('\\') + 1)..];
        return string.IsNullOrWhiteSpace(name) ? null : new StoreGame(name, "Ubisoft Connect", dir);
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex SteamPathRegex();
}
