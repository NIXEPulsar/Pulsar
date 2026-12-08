using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pulsar.Core.Localization;

namespace Pulsar.Core.Licensing;

public readonly record struct TransportResponse(int Status, string Body);

/// <summary>Accès réseau au serveur de licences (HTTP en production, simulé dans les tests). Lève HttpRequestException hors ligne.</summary>
public interface ILicenseTransport
{
    Task<TransportResponse> PostAsync(string path, string json, CancellationToken ct);
}

/// <summary>Stockage local de la licence (chiffré pour l'utilisateur Windows en production).</summary>
public interface ILicenseStorage
{
    string? Load();
    void Save(string content);
    void Clear();
}

/// <summary>
/// Gère l'édition Démo / Premium. Le statut Premium ne vient jamais d'une simple valeur enregistrée : il exige un jeton
/// signé par le serveur, lié à cet appareil, encore valide, et revérifié en ligne régulièrement.
/// </summary>
public sealed class LicenseManager
{
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromHours(24);

    private readonly StoreConfig _config;
    private readonly ILicenseTransport _transport;
    private readonly ILicenseStorage _storage;
    private readonly string _machineId, _machineName, _appVersion;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _lock = new();
    private Stored? _stored;
    private LicenseInfo _current;
    private bool _diagnosticPremium;

    public LicenseManager(StoreConfig config, ILicenseTransport transport, ILicenseStorage storage,
        string machineId, string machineName, string appVersion, Func<DateTimeOffset>? now = null)
    {
        _config = config; _transport = transport; _storage = storage;
        _machineId = machineId.ToLowerInvariant(); _machineName = machineName; _appVersion = appVersion;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _current = DemoInfo(NotLinkedHeadline(config), NotLinkedDetail(config));
    }

    public StoreConfig Config => _config;
    public event Action? Changed;
    public LicenseInfo Current { get { lock (_lock) return _current; } }
    public bool IsPremium { get { lock (_lock) return _diagnosticPremium || _current.Edition == Edition.Premium; } }

    /// <summary>Vrai si une licence est enregistrée et doit être revérifiée en ligne (plus de 24 h).</summary>
    public bool NeedsRefresh
    {
        get { lock (_lock) return _stored is not null && (_now() - DateTimeOffset.FromUnixTimeSeconds(_stored.LastCheck)) >= RefreshEvery; }
    }

    /// <summary>Modes de vérification automatique (captures, auto-tests) : ils quittent seuls et n'exposent aucune interface utilisable.</summary>
    public void EnableDiagnosticPremium() { lock (_lock) _diagnosticPremium = true; }

    public static string MachineIdFrom(string rawMachineGuid) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawMachineGuid + "|pulsar-license-v1"))).ToLowerInvariant();

    public static string NormalizeKey(string? input)
    {
        var s = new string((input ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (s.StartsWith("PULS", StringComparison.Ordinal)) s = s[4..];
        s = s.Replace('O', '0').Replace('I', '1').Replace('L', '1');
        return s.Length == 20 ? "PULS-" + string.Join('-', Enumerable.Range(0, 4).Select(i => s.Substring(i * 5, 5))) : "";
    }

    /// <summary>Relit la licence enregistrée et la valide localement (signature, appareil, validité). Aucun accès réseau.</summary>
    public void Load()
    {
        Stored? stored = null;
        try
        {
            var text = _storage.Load();
            if (!string.IsNullOrEmpty(text)) stored = JsonSerializer.Deserialize<Stored>(text);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or CryptographicException) { stored = null; }
        lock (_lock) { _stored = stored; }
        Evaluate();
    }

    public async Task<LicenseResult> ActivateAsync(string rawKey, CancellationToken ct = default)
    {
        if (!_config.IsConfigured) return new(false, "Cette version n'est pas reliée à la boutique.");
        var key = NormalizeKey(rawKey);
        if (key.Length == 0) return new(false, "Format de clé invalide. Exemple : PULS-XXXXX-XXXXX-XXXXX-XXXXX.");
        return await CallAsync("/api/license/activate", key, isActivation: true, ct).ConfigureAwait(false);
    }

    /// <summary>Revérifie la licence auprès du serveur. Sans licence enregistrée, ne fait rien.</summary>
    public async Task<LicenseResult> RefreshAsync(CancellationToken ct = default)
    {
        string? key; lock (_lock) key = _stored?.Key;
        if (key is null || !_config.IsConfigured) return new(true, "Aucune licence à vérifier.");
        return await CallAsync("/api/license/verify", key, isActivation: false, ct).ConfigureAwait(false);
    }

    /// <summary>Libère cet appareil côté serveur (pour activer la licence ailleurs) puis repasse en Démo.</summary>
    public async Task<LicenseResult> DeactivateAsync(CancellationToken ct = default)
    {
        string? key; lock (_lock) key = _stored?.Key;
        if (key is null) return new(true, "Aucune licence enregistrée.");
        try
        {
            var body = JsonSerializer.Serialize(new { key, machineId = _machineId });
            var r = await _transport.PostAsync("/api/license/deactivate", body, ct).ConfigureAwait(false);
            if (r.Status is not (200 or 404))
                return new(false, ServerMessage(r) ?? "Le serveur n'a pas pu libérer cet appareil. Réessayez.");
        }
        catch (HttpRequestException) { return new(false, "Connexion impossible : l'appareil n'a pas été libéré. Réessayez en ligne."); }
        catch (TaskCanceledException) { return new(false, "Le serveur ne répond pas : l'appareil n'a pas été libéré."); }
        Forget("Licence retirée de cet appareil.");
        return new(true, "Cet appareil est libéré. PULSAR repasse en version Démo.");
    }

    private async Task<LicenseResult> CallAsync(string path, string key, bool isActivation, CancellationToken ct)
    {
        var nonce = NewNonce();
        var body = JsonSerializer.Serialize(new { key, machineId = _machineId, machineName = _machineName, appVersion = _appVersion, nonce });
        TransportResponse r;
        try { r = await _transport.PostAsync(path, body, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            Evaluate(offlineNote: true);
            return new(false, "Connexion au serveur de licences impossible. Vérifiez votre connexion Internet.");
        }

        if (r.Status == 200)
        {
            string? token = null, sig = null;
            try
            {
                using var doc = JsonDocument.Parse(r.Body);
                token = doc.RootElement.GetProperty("token").GetString();
                sig = doc.RootElement.GetProperty("signature").GetString();
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
            if (token is null || sig is null) return new(false, "Réponse du serveur illisible.");
            if (!LicenseVerifier.TryVerify(token, sig, _config.PublicKey, out var p, out _) || p is null)
                return new(false, "La réponse du serveur n'est pas authentique : licence refusée.");
            if (p.Nonce != nonce || p.Status != "active" || p.MachineId != MidOf(_machineId))
                return new(false, "La réponse du serveur ne correspond pas à cette demande : licence refusée.");
            var stored = new Stored { Key = key, Token = token, Signature = sig, LastCheck = _now().ToUnixTimeSeconds() };
            try { _storage.Save(JsonSerializer.Serialize(stored)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            { return new(false, Loc.F("Impossible d'enregistrer la licence sur cet ordinateur : {0}", ex.Message)); }
            lock (_lock) { _stored = stored; }
            Evaluate();
            return new(true, isActivation ? "PULSAR Premium est activé." : "Licence vérifiée.");
        }

        var code = ErrorCode(r);
        var message = ServerMessage(r) ?? Loc.F("Erreur du serveur de licences ({0}).", r.Status);
        // La licence n'existe plus, a été retirée ou désactivée : l'appareil repasse en Démo.
        if (!isActivation && (code is "invalid_key" or "revoked" or "not_activated"))
            Forget(code == "revoked" ? "Licence désactivée (remboursement ou litige)." : "Licence introuvable ou libérée pour cet appareil.");
        return new(false, message);
    }

    private void Forget(string reason)
    {
        try { _storage.Clear(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        lock (_lock) { _stored = null; }
        SetCurrent(DemoInfo("Version Démo", reason));
    }

    /// <summary>Recalcule l'édition à partir de la licence enregistrée.</summary>
    private void Evaluate(bool offlineNote = false)
    {
        Stored? s; lock (_lock) s = _stored;
        if (s is null)
        {
            SetCurrent(DemoInfo(NotLinkedHeadline(_config), NotLinkedDetail(_config)));
            return;
        }
        if (!_config.IsConfigured) { SetCurrent(DemoInfo("Version Démo", "La boutique n'est pas configurée dans cette version.")); return; }
        if (!LicenseVerifier.TryVerify(s.Token, s.Signature, _config.PublicKey, out var p, out _) || p is null
            || p.Status != "active" || p.Plan != "premium" || p.MachineId != MidOf(_machineId))
        {
            SetCurrent(DemoInfo("Version Démo", "La licence enregistrée n'est pas valide sur cet ordinateur. Réactivez-la avec votre clé."));
            return;
        }
        var now = _now();
        var until = DateTimeOffset.FromUnixTimeSeconds(p.ValidUntil);
        var issued = DateTimeOffset.FromUnixTimeSeconds(p.IssuedAt);
        var last = DateTimeOffset.FromUnixTimeSeconds(s.LastCheck);
        if (now < issued - TimeSpan.FromMinutes(10) || now < last - TimeSpan.FromMinutes(10))
        {
            SetCurrent(DemoInfo("Version Démo", "L'horloge de l'ordinateur semble incorrecte : corrigez la date et l'heure puis revérifiez la licence."));
            return;
        }
        if (now >= until)
        {
            SetCurrent(DemoInfo("Version Démo", "La licence n'a pas pu être vérifiée en ligne depuis plus de 7 jours. Connectez-vous à Internet puis cliquez sur « Vérifier maintenant ».")
                with { Email = p.Email, KeyHint = p.KeyHint, LastCheck = last });
            return;
        }
        var detail = Loc.F("Licence personnelle · valide hors ligne jusqu'au {0}.", until.ToLocalTime().ToString("d", Loc.Culture));
        if (offlineNote || (now - last) >= RefreshEvery) detail += " " + Loc.T("Dernière vérification en ligne : ") + last.ToLocalTime().ToString("g", Loc.Culture) + ".";
        SetCurrent(new LicenseInfo(Edition.Premium, "PULSAR Premium", detail, true, p.Email, p.KeyHint, last, until, p.Activations, p.MaxActivations));
    }

    private void SetCurrent(LicenseInfo info)
    {
        bool changed;
        lock (_lock) { changed = !Equals(_current, info); _current = info; }
        if (changed) Changed?.Invoke();
    }

    private static string NotLinkedHeadline(StoreConfig c) => c.IsConfigured || c.SiteAvailable ? "Version Démo" : "Boutique non configurée";
    private static string NotLinkedDetail(StoreConfig c) =>
        c.IsConfigured ? "Entrez votre clé pour activer PULSAR Premium."
        : c.SiteAvailable ? "Cette version gratuite ne peut pas être débloquée. Pour PULSAR Premium : achetez-le sur le site officiel, puis installez la version Premium."
        : "Cette version n'est pas reliée à la boutique : seule la version Démo est disponible.";

    private LicenseInfo DemoInfo(string headline, string detail) => new(Edition.Demo, headline, detail, _config.IsConfigured);

    private static string MidOf(string machineId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(machineId))).ToLowerInvariant()[..16];

    private static string NewNonce() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string? ErrorCode(TransportResponse r)
    {
        try { using var d = JsonDocument.Parse(r.Body); return d.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null; }
        catch (JsonException) { return null; }
    }

    private static string? ServerMessage(TransportResponse r)
    {
        try { using var d = JsonDocument.Parse(r.Body); return d.RootElement.TryGetProperty("message", out var e) ? e.GetString() : null; }
        catch (JsonException) { return null; }
    }

    private sealed class Stored
    {
        public string Key { get; set; } = "";
        public string Token { get; set; } = "";
        public string Signature { get; set; } = "";
        public long LastCheck { get; set; }
    }
}
