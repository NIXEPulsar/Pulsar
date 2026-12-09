using System.Text.Json;

namespace Pulsar.Core.Gaming;

public enum GameProfileKind { Balanced, Performance, Quality, Custom }

/// <summary>Un jeu manuellement ajouté par l'utilisateur (chemin de l'exécutable).</summary>
public sealed record ManualGame(string Name, string ExePath);

/// <summary>Données de l'utilisateur sur sa bibliothèque : tout est local, rien n'est envoyé.</summary>
public sealed class LibraryUserData
{
    public HashSet<string> Favorites { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Jeux retirés de la bibliothèque (non désinstallés).</summary>
    public HashSet<string> Hidden { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ManualGame> Manual { get; set; } = new();
    public Dictionary<string, GameProfileKind> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, DateTimeOffset> LastLaunch { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Réglages du profil PERSONNALISÉ, par jeu.</summary>
    public Dictionary<string, ProfileFlags> CustomFlags { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public GameProfileKind ProfileOf(string id) => Profiles.TryGetValue(id, out var p) ? p : GameProfileKind.Balanced;
    public ProfileFlags FlagsOf(string id) => GameProfiles.For(ProfileOf(id), CustomFlags.TryGetValue(id, out var f) ? f : null);
    public DateTimeOffset? LastLaunchOf(string id) => LastLaunch.TryGetValue(id, out var d) ? d : null;

    public static string ManualId(string exePath) =>
        "manual-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(exePath.ToLowerInvariant())))[..10].ToLowerInvariant();

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Lecture tolérante : un fichier absent ou corrompu donne une bibliothèque vide, jamais une exception.</summary>
    public static LibraryUserData FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new LibraryUserData();
        try
        {
            var d = JsonSerializer.Deserialize<LibraryUserData>(json) ?? new LibraryUserData();
            d.Favorites = new HashSet<string>(d.Favorites ?? new(), StringComparer.OrdinalIgnoreCase);
            d.Hidden = new HashSet<string>(d.Hidden ?? new(), StringComparer.OrdinalIgnoreCase);
            d.Manual ??= new();
            d.Profiles = new Dictionary<string, GameProfileKind>(d.Profiles ?? new(), StringComparer.OrdinalIgnoreCase);
            d.LastLaunch = new Dictionary<string, DateTimeOffset>(d.LastLaunch ?? new(), StringComparer.OrdinalIgnoreCase);
            d.CustomFlags = new Dictionary<string, ProfileFlags>(d.CustomFlags ?? new(), StringComparer.OrdinalIgnoreCase);
            return d;
        }
        catch (JsonException) { return new LibraryUserData(); }
    }
}

public enum LibraryFilter { All, Installed, Favorites, NotFound }
public enum LibrarySort { Name, LastLaunch }

public static class GameLibrary
{
    /// <summary>Fusionne les jeux détectés avec les ajouts manuels, sans les jeux retirés. Les profils PULSAR non installés restent des « introuvables ».</summary>
    public static IReadOnlyList<DetectedGame> Merge(IEnumerable<DetectedGame> detected, LibraryUserData data, Func<string, bool> fileExists)
    {
        var map = new Dictionary<string, DetectedGame>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in detected) map[g.Id] = g;
        foreach (var m in data.Manual)
        {
            var id = LibraryUserData.ManualId(m.ExePath);
            map[id] = new DetectedGame(id, m.Name, "Ajout manuel", Path.GetDirectoryName(m.ExePath), m.ExePath, fileExists(m.ExePath));
        }
        return map.Values.Where(g => !data.Hidden.Contains(g.Id)).ToList();
    }

    public static IReadOnlyList<DetectedGame> Apply(IEnumerable<DetectedGame> games, LibraryUserData data,
        string? search, LibraryFilter filter, LibrarySort sort, string? platform = null)
    {
        var q = games;
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(g => g.Name.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase));
        if (!string.IsNullOrWhiteSpace(platform))
            q = q.Where(g => g.Source.Equals(platform, StringComparison.OrdinalIgnoreCase));
        q = filter switch
        {
            LibraryFilter.Installed => q.Where(g => g.Installed),
            LibraryFilter.Favorites => q.Where(g => data.Favorites.Contains(g.Id)),
            LibraryFilter.NotFound => q.Where(g => !g.Installed),
            _ => q,
        };
        // Favoris toujours en tête, puis le tri choisi.
        var ordered = q.OrderByDescending(g => data.Favorites.Contains(g.Id));
        ordered = sort == LibrarySort.LastLaunch
            ? ordered.ThenByDescending(g => data.LastLaunchOf(g.Id) ?? DateTimeOffset.MinValue).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            : ordered.ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase);
        return ordered.ToList();
    }
}

/// <summary>Ce que fait PULSAR autour du lancement d'un jeu. Tout est réversible et soumis à confirmation.</summary>
public sealed record ProfileFlags(bool PrepareWindows, bool ShowOverlay, bool MeasureFps);

public static class GameProfiles
{
    public static string Label(GameProfileKind k) => k switch
    {
        GameProfileKind.Performance => "PERFORMANCE MAXIMALE",
        GameProfileKind.Quality => "QUALITÉ GRAPHIQUE",
        GameProfileKind.Custom => "PERSONNALISÉ",
        _ => "ÉQUILIBRÉ",
    };

    public static string Describe(GameProfileKind k) => k switch
    {
        GameProfileKind.Performance => "Prépare Windows (Mode Gaming), active l'overlay et la mesure des FPS, et donne au jeu une priorité élevée pendant la partie.",
        GameProfileKind.Quality => "Ne modifie rien dans Windows : mesure seulement les FPS pour vérifier la fluidité.",
        GameProfileKind.Custom => "Vous choisissez : préparation de Windows, overlay, mesure des FPS.",
        _ => "Prépare Windows (Mode Gaming) et mesure les FPS, sans overlay.",
    };

    /// <summary>Priorité « Élevée » du processus du jeu pendant la partie (jamais « Temps réel », qui peut bloquer Windows). Valable pour Performance maximale seulement.</summary>
    public static bool RaisesPriority(GameProfileKind k) => k == GameProfileKind.Performance;

    public static ProfileFlags For(GameProfileKind k, ProfileFlags? custom) => k switch
    {
        GameProfileKind.Performance => new(true, true, true),
        GameProfileKind.Quality => new(false, false, true),
        GameProfileKind.Custom => custom ?? new(false, false, true),
        _ => new(true, false, true),
    };
}
