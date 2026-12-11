using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pulsar.Core.Updates;

/// <summary>Dernière version publiée sur le site. <see cref="Sha256"/> vide : l'empreinte n'est pas connue (installation automatique refusée).</summary>
public sealed record UpdateInfo(string Version, string Sha256, long SizeBytes);

/// <summary>Règles de la mise à jour dans l'application : comparaison des versions, lecture de la réponse du site, contrôle d'empreinte.</summary>
public static class UpdateLogic
{
    /// <summary>Version d'un programme non numéroté (compilation locale sans numéro) : aucune mise à jour n'est proposée.</summary>
    public const string Unversioned = "1.0.0";

    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0);
        var t = (text ?? "").Trim().TrimStart('v', 'V');
        return Regex.IsMatch(t, @"^\d+(\.\d+){1,3}$") && Version.TryParse(t, out version!);
    }

    /// <summary>Vrai si <paramref name="latest"/> est strictement plus récente que <paramref name="current"/>. Version illisible ou programme non numéroté : faux.</summary>
    public static bool IsNewer(string? current, string? latest)
    {
        if (!TryParseVersion(current, out var c) || !TryParseVersion(latest, out var l)) return false;
        if (c == new Version(Unversioned)) return false;
        return l > c;
    }

    /// <summary>Lit la réponse de /api/release. Null si aucune version n'est publiée ou si la réponse est invalide.</summary>
    public static UpdateInfo? ParseRelease(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("release", out var r) || r.ValueKind != JsonValueKind.Object) return null;
            var version = r.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim().TrimStart('v', 'V') : "";
            if (!TryParseVersion(version, out _)) return null;
            var sha = r.TryGetProperty("sha256", out var s) && s.ValueKind == JsonValueKind.String ? (s.GetString() ?? "").Trim().ToLowerInvariant() : "";
            if (!Regex.IsMatch(sha, "^[0-9a-f]{64}$")) sha = "";
            var size = r.TryGetProperty("size_bytes", out var z) && z.ValueKind == JsonValueKind.Number && z.TryGetInt64(out var n) ? n : 0;
            return new UpdateInfo(version, sha, size);
        }
        catch (JsonException) { return null; }
    }

    public static bool HashMatches(string expectedHex, string actualHex) =>
        expectedHex.Length == 64 && string.Equals(expectedHex.Trim(), actualHex.Trim(), StringComparison.OrdinalIgnoreCase);
}
