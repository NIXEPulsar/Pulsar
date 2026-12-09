using System.Text;

namespace Pulsar.Core.Gaming;

/// <summary>Règles pour retrouver la jaquette Steam d'un jeu qui n'a pas été détecté via Steam (Epic, Ubisoft…).
/// Correspondance stricte : mieux vaut aucune image qu'une image d'un autre jeu.</summary>
public static class CoverMatching
{
    /// <summary>Minuscules, sans accents ni symboles (®, ™, :, ’), sans le préfixe « Tom Clancy's ».</summary>
    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var decomposed = name.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        var s = sb.ToString();
        return s.StartsWith("tomclancys", StringComparison.Ordinal) ? s["tomclancys".Length..] : s;
    }

    // Suffixes d'édition que Steam ajoute au titre d'un même jeu (ex. « Grand Theft Auto V Legacy »).
    private static readonly string[] EditionSuffixes = { "legacy", "enhanced", "remastered", "definitiveedition", "gameoftheyearedition", "goty", "completeedition" };

    /// <summary>Vrai seulement si les deux noms désignent exactement le même jeu (après normalisation),
    /// à une édition près (Legacy, Enhanced, Remastered…). « Minecraft » ne correspond donc jamais à « Minecraft Dungeons ».</summary>
    public static bool IsSameGame(string? wanted, string? candidate)
    {
        var a = Normalize(wanted);
        if (a.Length < 3) return false;
        var b = Normalize(candidate);
        if (a == b) return true;
        return b.StartsWith(a, StringComparison.Ordinal) && EditionSuffixes.Contains(b[a.Length..]);
    }

    /// <summary>Terme à chercher sur Steam : les noms regroupés de la bibliothèque sont remplacés par le titre officiel.</summary>
    public static string SearchTerm(string id, string name) => id switch
    {
        "gta5" => "Grand Theft Auto V",
        _ => name,
    };

    public static string[] SteamImageUrls(string appId) => new[]
    {
        $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_600x900.jpg",
        $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/header.jpg",
    };

    /// <summary>Identifiant d'application Steam extrait d'une URL du CDN Steam, sinon null.</summary>
    public static string? SteamAppIdFromUrl(string? url)
    {
        const string marker = "/steam/apps/";
        if (string.IsNullOrEmpty(url)) return null;
        var i = url.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        var rest = url[(i + marker.Length)..];
        var end = rest.IndexOf('/');
        var id = end < 0 ? rest : rest[..end];
        return id.Length > 0 && id.All(char.IsDigit) ? id : null;
    }
}
