using System.Globalization;
using System.Text;

namespace Pulsar.Core.Analysis;

/// <summary>Un résultat de la recherche globale : ce qu'on trouve et la page qui l'affiche.</summary>
public sealed record SearchEntry(string Title, string Detail, string Page, string Keywords = "");

/// <summary>
/// Recherche globale de PULSAR : pages, fonctions et réglages. Insensible à la casse et aux accents (« reseau » trouve « réseau ») ;
/// chaque mot tapé doit apparaître. Les titres qui commencent par la recherche passent en premier.
/// </summary>
public static class SearchIndex
{
    public static string Normalize(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static IReadOnlyList<SearchEntry> Find(string? query, IEnumerable<SearchEntry> entries, int max = 8)
    {
        var words = Normalize(query).Split(new[] { ' ', '\t', '-', '\'' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words.Sum(w => w.Length) < 2) return Array.Empty<SearchEntry>();
        var scored = new List<(SearchEntry Entry, int Score)>();
        foreach (var e in entries)
        {
            var title = Normalize(e.Title);
            var all = title + " " + Normalize(e.Detail) + " " + Normalize(e.Keywords) + " " + Normalize(e.Page);
            if (!words.All(all.Contains)) continue;
            var q = string.Join(' ', words);
            var score = title.StartsWith(q, StringComparison.Ordinal) ? 0
                      : words.All(title.Contains) ? 1
                      : words.All(w => (title + " " + Normalize(e.Keywords)).Contains(w)) ? 2 : 3;
            scored.Add((e, score));
        }
        return scored.OrderBy(s => s.Score).ThenBy(s => s.Entry.Title.Length)
                     .Select(s => s.Entry).DistinctBy(e => (e.Title, e.Page)).Take(max).ToList();
    }

    /// <summary>Page qui affiche un réglage, d'après le début de son identifiant.</summary>
    public static string PageFor(string optimizationId) =>
        optimizationId.StartsWith("network.", StringComparison.Ordinal) ? "Network"
        : optimizationId.StartsWith("cleanup.", StringComparison.Ordinal) ? "Check-up"
        : optimizationId.StartsWith("peripherals.", StringComparison.Ordinal) ? "Périphériques"
        : optimizationId.StartsWith("display.", StringComparison.Ordinal) ? "Gaming"
        : "Optimizer";

    /// <summary>Fonctions qui ne sont pas des réglages (outils, options), avec des mots-clés en français et en anglais.</summary>
    public static readonly IReadOnlyList<SearchEntry> Features = new[]
    {
        new SearchEntry("Overlay FPS", "FPS, frametime, 1 % low et températures en jeu.", "Gaming", "overlay compteur fps frametime counter"),
        new SearchEntry("Bibliothèque de jeux", "Jeux détectés, profils et lancement optimisé.", "Gaming", "games library jeux profil"),
        new SearchEntry("Préférence de carte graphique d'un jeu", "Forcer la carte graphique la plus puissante pour un jeu.", "Gaming", "gpu graphics card carte graphique"),
        new SearchEntry("Langue de l'interface", "Français ou anglais.", "Settings", "language english anglais francais"),
        new SearchEntry("Mises à jour automatiques", "Vérifier et installer une nouvelle version de PULSAR.", "Settings", "update version maj"),
        new SearchEntry("Alerte de surchauffe", "Alerte dans l'overlay si le CPU ou le GPU chauffe trop.", "Settings", "temperature chauffe overheat"),
        new SearchEntry("Check-up automatique", "Nettoyage hebdomadaire sans risque.", "Settings", "planifie hebdomadaire scheduled automatique"),
        new SearchEntry("Démarrage de PULSAR avec Windows", "Lancer PULSAR à l'ouverture de session.", "Settings", "startup demarrage boot"),
        new SearchEntry("Raccourci de l'overlay", "Touche pour afficher ou masquer l'overlay.", "Settings", "hotkey raccourci clavier shortcut"),
        new SearchEntry("Crosshair", "Un viseur au centre de l'écran.", "Laboratoire", "viseur crosshair reticule"),
        new SearchEntry("Filtre de couleur", "Couleurs vives, contraste, niveaux de gris, lumière chaude.", "Laboratoire", "color filter couleur daltonien saturation"),
        new SearchEntry("Désinstallateur profond", "Désinstalle un programme et retrouve ses dossiers restants.", "Laboratoire", "uninstall desinstaller programme"),
        new SearchEntry("Programmes au démarrage de Windows", "Activer ou désactiver ce qui se lance avec Windows.", "Advanced Tools", "startup demarrage boot"),
        new SearchEntry("Processus", "Programmes en cours, mémoire et processeur.", "Advanced Tools", "process task manager gestionnaire"),
        new SearchEntry("Pilotes", "État et date de vos pilotes.", "Advanced Tools", "driver pilote"),
        new SearchEntry("Plan d'alimentation", "Changer de plan d'alimentation Windows.", "Advanced Tools", "power plan alimentation energie"),
        new SearchEntry("Diagnostic réseau", "Ping, gigue, pertes et explication des problèmes.", "Network", "ping latence jitter gigue lag"),
        new SearchEntry("Comparaison des serveurs DNS", "Trouver le serveur DNS le plus rapide.", "Network", "dns cloudflare google quad9"),
        new SearchEntry("Ping sous charge (bufferbloat)", "Voir si le ping explose quand la ligne est occupée.", "Network", "bufferbloat speed test debit"),
        new SearchEntry("Gaming Network", "Appliquer les réglages réseau utiles en un clic.", "Network", "profil reseau network profile"),
        new SearchEntry("Micro et haut-parleurs", "Volumes et niveaux de vos appareils audio.", "Périphériques", "audio son sound volume micro microphone casque"),
        new SearchEntry("Souris", "Vitesse du pointeur et test de fréquence d'interrogation.", "Périphériques", "mouse polling rate dpi"),
        new SearchEntry("Clavier et manettes", "Tester les touches et les manettes.", "Périphériques", "keyboard gamepad controller manette"),
        new SearchEntry("Annuler un réglage", "Restaurer un réglage à son état d'origine.", "Security & Recovery", "undo restaurer annuler restore"),
        new SearchEntry("Point de restauration Windows", "Créer un point de restauration système.", "Security & Recovery", "restore point systeme"),
        new SearchEntry("Licence Premium", "Acheter, activer ou libérer votre licence.", "Boutique et licence", "premium licence license cle key acheter buy"),
        new SearchEntry("Rapport du PC", "Exporter un rapport complet de votre PC.", "Dashboard", "export rapport report"),
        new SearchEntry("Score santé", "Analyse de votre PC et points à améliorer.", "Dashboard", "score sante analyse health"),
        new SearchEntry("Comparaison avant / après", "Mesurer le gain d'une optimisation avec le Benchmark.", "Benchmark", "avant apres before after test"),
        new SearchEntry("Historique des sessions de jeu", "FPS moyens par jeu et par jour.", "Historique", "history sessions"),
    };
}
