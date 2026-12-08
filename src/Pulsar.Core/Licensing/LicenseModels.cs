using System.Text.Json;

namespace Pulsar.Core.Licensing;

public enum Edition { Demo, Premium }

/// <summary>État de licence affiché dans l'application (calculé, jamais saisi à la main).</summary>
public sealed record LicenseInfo(
    Edition Edition, string Headline, string Detail, bool StoreConfigured,
    string? Email = null, string? KeyHint = null, DateTimeOffset? LastCheck = null, DateTimeOffset? ValidUntil = null,
    int Activations = 0, int MaxActivations = 0);

public sealed record LicenseResult(bool Ok, string Message);

/// <summary>Configuration de la boutique (adresse du site et clé publique de vérification), embarquée dans le programme.</summary>
public sealed class StoreConfig
{
    public string SiteUrl { get; init; } = "";
    public string PublicKey { get; init; } = "";

    public bool IsConfigured =>
        Uri.TryCreate(SiteUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && PublicKey.Length > 40;

    /// <summary>Adresse du site valide : suffit pour ouvrir le site (achat, téléchargement) même si la version ne peut pas activer de licence.</summary>
    public bool SiteAvailable => Uri.TryCreate(SiteUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;

    public string Url(string path) => SiteUrl.TrimEnd('/') + path;

    public static StoreConfig Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new StoreConfig();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            return new StoreConfig
            {
                SiteUrl = r.TryGetProperty("siteUrl", out var s) ? (s.GetString() ?? "").Trim() : "",
                PublicKey = r.TryGetProperty("publicKey", out var k) ? (k.GetString() ?? "").Trim() : "",
            };
        }
        catch (JsonException) { return new StoreConfig(); }
    }
}

/// <summary>Contenu d'un jeton de licence signé par le serveur.</summary>
public sealed record TokenPayload(
    string Status, string Plan, string LicenseId, string KeyHint, string Email, string MachineId, string Nonce,
    long IssuedAt, long ValidUntil, long PurchasedAt, int Activations, int MaxActivations);
