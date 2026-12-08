using System.Security.Cryptography;
using System.Text.Json;

namespace Pulsar.Core.Licensing;

/// <summary>
/// Vérifie qu'un jeton a bien été signé par le serveur PULSAR (ECDSA P-256 / SHA-256, signature IEEE P1363).
/// La clé privée n'existe que sur le serveur : un jeton fabriqué ou modifié localement est rejeté.
/// </summary>
public static class LicenseVerifier
{
    public static bool TryVerify(string tokenBase64, string signatureBase64, string publicKeyBase64,
        out TokenPayload? payload, out string error)
    {
        payload = null; error = "";
        try
        {
            var bytes = Convert.FromBase64String(tokenBase64);
            var sig = Convert.FromBase64String(signatureBase64);
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            if (!ecdsa.VerifyData(bytes, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            { error = "Signature invalide."; return false; }
            using var doc = JsonDocument.Parse(bytes);
            var r = doc.RootElement;
            string S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            long L(string n) => r.TryGetProperty(n, out var v) && v.TryGetInt64(out var x) ? x : 0;
            int I(string n) => (int)L(n);
            payload = new TokenPayload(S("status"), S("plan"), S("licenseId"), S("keyHint"), S("email"), S("mid"), S("nonce"),
                L("issuedAt"), L("validUntil"), L("purchasedAt"), I("activations"), I("maxActivations"));
            return true;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or JsonException or ArgumentException)
        {
            error = "Jeton illisible.";
            return false;
        }
    }
}
