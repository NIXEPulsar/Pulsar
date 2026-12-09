using System.Net.Http;
using Pulsar.Core.Gaming;

namespace Pulsar.App.Services;

/// <summary>Persistance locale de la bibliothèque (%AppData%\Pulsar\library.json) et cache des jaquettes (%LocalAppData%\Pulsar\covers).</summary>
public sealed class GameLibraryService
{
    private static readonly string DataFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulsar", "library.json");
    private static readonly string CoverDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulsar", "covers");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public LibraryUserData Data { get; private set; } = new();

    public void Load()
    {
        try { Data = LibraryUserData.FromJson(File.Exists(DataFile) ? File.ReadAllText(DataFile) : null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Bibliothèque : lecture impossible : " + ex.Message); Data = new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DataFile)!);
            var tmp = DataFile + ".tmp";
            File.WriteAllText(tmp, Data.ToJson());
            File.Move(tmp, DataFile, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Bibliothèque : écriture impossible : " + ex.Message); }
    }

    /// <summary>Chemin d'une jaquette déjà en cache, sinon null.</summary>
    public static string? CachedCover(string id)
    {
        var f = Path.Combine(CoverDir, Sanitize(id) + ".jpg");
        return File.Exists(f) && new FileInfo(f).Length > 0 ? f : null;
    }

    /// <summary>Télécharge une jaquette publique (jamais bloquant : un échec laisse simplement la tuile sans image).
    /// Ordre : image fournie par le lanceur, puis image « bannière » Steam, puis recherche stricte du même jeu dans le catalogue Steam.</summary>
    public static async Task<string?> FetchCoverAsync(string id, string? url, string? name = null)
    {
        if (CachedCover(id) is { } c) return c;
        var urls = new List<string>();
        var appId = CoverMatching.SteamAppIdFromUrl(url);
        if (appId is not null) urls.AddRange(CoverMatching.SteamImageUrls(appId));
        else if (!string.IsNullOrEmpty(url) && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) urls.Add(url);
        try
        {
            if (urls.Count == 0 && !string.IsNullOrWhiteSpace(name) && await FindSteamAppIdAsync(CoverMatching.SearchTerm(id, name)).ConfigureAwait(false) is { } found)
                urls.AddRange(CoverMatching.SteamImageUrls(found));
            Directory.CreateDirectory(CoverDir);
            foreach (var u in urls)
            {
                try
                {
                    var bytes = await Http.GetByteArrayAsync(u).ConfigureAwait(false);
                    if (bytes.Length < 1000) continue;
                    var f = Path.Combine(CoverDir, Sanitize(id) + ".jpg");
                    await File.WriteAllBytesAsync(f, bytes).ConfigureAwait(false);
                    return f;
                }
                catch (HttpRequestException) { /* image absente chez Steam : on essaie la suivante */ }
            }
            // Jeux Steam récents : les images sont dans un dossier à empreinte que seule l'API de la boutique indique.
            if (appId is not null && await SteamHeaderFromDetailsAsync(appId).ConfigureAwait(false) is { } hashed)
            {
                try
                {
                    var bytes = await Http.GetByteArrayAsync(hashed).ConfigureAwait(false);
                    if (bytes.Length >= 1000)
                    {
                        var f = Path.Combine(CoverDir, Sanitize(id) + ".jpg");
                        await File.WriteAllBytesAsync(f, bytes).ConfigureAwait(false);
                        return f;
                    }
                }
                catch (HttpRequestException) { }
            }
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static async Task<string?> SteamHeaderFromDetailsAsync(string appId)
    {
        var json = await Http.GetStringAsync("https://store.steampowered.com/api/appdetails?filters=basic&appids=" + Uri.EscapeDataString(appId)).ConfigureAwait(false);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty(appId, out var app) || !app.TryGetProperty("data", out var data)) return null;
        var url = data.TryGetProperty("header_image", out var h) ? h.GetString() : null;
        return url is not null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : null;
    }

    /// <summary>Image choisie par l'utilisateur pour un jeu : copiée dans le cache des jaquettes, jamais remplacée automatiquement.</summary>
    public static bool SetCustomCover(string id, string sourcePath)
    {
        try
        {
            var info = new FileInfo(sourcePath);
            var ext = info.Extension.ToLowerInvariant();
            if (!info.Exists || info.Length is 0 or > 20_000_000 || ext is not (".png" or ".jpg" or ".jpeg" or ".bmp")) return false;
            Directory.CreateDirectory(CoverDir);
            File.Copy(sourcePath, Path.Combine(CoverDir, Sanitize(id) + ".jpg"), true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Image du jeu : copie impossible : " + ex.Message); return false; }
    }

    /// <summary>Cherche le jeu dans le catalogue public de Steam ; ne retient qu'un résultat portant exactement le même nom.</summary>
    private static async Task<string?> FindSteamAppIdAsync(string term)
    {
        var json = await Http.GetStringAsync("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(term)).ConfigureAwait(false);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != System.Text.Json.JsonValueKind.Array) return null;
        foreach (var it in items.EnumerateArray())
        {
            if (!it.TryGetProperty("name", out var n) || !it.TryGetProperty("id", out var i)) continue;
            if (it.TryGetProperty("type", out var t) && t.GetString() is { } ty && !ty.Equals("app", StringComparison.OrdinalIgnoreCase)) continue;
            if (CoverMatching.IsSameGame(term, n.GetString())) return i.ValueKind == System.Text.Json.JsonValueKind.Number ? i.GetInt64().ToString() : i.GetString();
        }
        return null;
    }

    private static string Sanitize(string s) => string.Concat(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_'));
}
