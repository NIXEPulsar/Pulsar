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

    /// <summary>Télécharge une jaquette publique (jamais bloquant : un échec laisse simplement la tuile sans image).</summary>
    public static async Task<string?> FetchCoverAsync(string id, string? url)
    {
        if (CachedCover(id) is { } c) return c;
        if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            Directory.CreateDirectory(CoverDir);
            var bytes = await Http.GetByteArrayAsync(url).ConfigureAwait(false);
            if (bytes.Length < 1000) return null;
            var f = Path.Combine(CoverDir, Sanitize(id) + ".jpg");
            await File.WriteAllBytesAsync(f, bytes).ConfigureAwait(false);
            return f;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Sanitize(string s) => string.Concat(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_'));
}
