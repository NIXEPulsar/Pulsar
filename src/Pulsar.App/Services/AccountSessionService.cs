using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pulsar.Core.Licensing;

namespace Pulsar.App.Services;

public enum SessionState { SignedIn, NeedLogin }

/// <summary>
/// Compte PULSAR dans l'application : connexion e-mail + mot de passe, ou Google/Discord via le navigateur (code secret généré ici,
/// jamais envoyé en clair dans l'adresse du navigateur sans être à usage unique côté serveur). Le jeton de session est chiffré avec
/// DPAPI (propre à l'utilisateur Windows) dans %LocalAppData%\Pulsar\account.bin. Sans internet, une session déjà ouverte reste valable.
/// </summary>
public sealed class AccountSessionService
{
    private readonly StoreConfig _config;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private string? _token;

    public AccountSessionService(StoreConfig config) { _config = config; }

    public string? Email { get; private set; }
    public bool IsSignedIn => _token is not null;
    public bool SiteAvailable => _config.SiteAvailable;

    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulsar", "account.bin");

    /// <summary>Relit la session mémorisée : valide, expirée, ou impossible à vérifier (hors ligne : on la garde).</summary>
    public async Task<SessionState> RestoreAsync()
    {
        try
        {
            if (!File.Exists(FilePath)) return SessionState.NeedLogin;
            var plain = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser));
            var parts = plain.Split('\n');
            if (parts.Length < 2 || parts[1].Length != 64) { Forget(); return SessionState.NeedLogin; }
            Email = parts[0]; _token = parts[1];
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            App.Log("Session du compte illisible : " + ex.Message);
            Forget(); return SessionState.NeedLogin;
        }
        if (!SiteAvailable) return SessionState.SignedIn;
        try
        {
            var email = await FetchEmailAsync(_token!).ConfigureAwait(false);
            if (email is null) { Forget(); return SessionState.NeedLogin; } // session expirée ou révoquée
            Email = email;
            return SessionState.SignedIn;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            App.Log("Compte : site injoignable, session conservée (" + ex.Message + ")");
            return SessionState.SignedIn;
        }
    }

    public async Task<(bool ok, string message)> LoginWithPasswordAsync(string email, string password)
    {
        if (!SiteAvailable) return (false, "Le site PULSAR n'est pas joignable : utilisez « Continuer sans compte ».");
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, _config.Url("/api/account/applogin"))
            { Content = new StringContent(JsonSerializer.Serialize(new { email, password }), Encoding.UTF8, "application/json") };
            using var res = await _http.SendAsync(req).ConfigureAwait(false);
            var body = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            if (!res.IsSuccessStatusCode)
                return (false, doc.RootElement.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } msg ? msg : "Connexion refusée.");
            return await SaveAsync(doc.RootElement.GetProperty("token").GetString() ?? "", email.Trim().ToLowerInvariant()).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            App.Log("Connexion au compte : " + ex.Message);
            return (false, "Impossible de joindre le site PULSAR. Vérifiez votre connexion internet.");
        }
    }

    /// <summary>Ouvre le navigateur sur Google/Discord puis attend (jusqu'à 10 min) que la connexion soit faite.</summary>
    public async Task<(bool ok, string message)> LoginWithProviderAsync(string provider, CancellationToken ct)
    {
        if (!SiteAvailable) return (false, "Le site PULSAR n'est pas joignable : utilisez « Continuer sans compte ».");
        if (provider is not ("google" or "discord")) return (false, "Fournisseur inconnu.");
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        try { Process.Start(new ProcessStartInfo(_config.Url($"/api/auth/{provider}/start?next=app&code={code}")) { UseShellExecute = true }); }
        catch (Exception ex) { App.Log("Navigateur : " + ex.Message); return (false, "Impossible d'ouvrir le navigateur."); }
        var deadline = DateTime.UtcNow.AddMinutes(10);
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            try { await Task.Delay(2000, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, _config.Url("/api/account/appclaim"))
                { Content = new StringContent(JsonSerializer.Serialize(new { code }), Encoding.UTF8, "application/json") };
                using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (!res.IsSuccessStatusCode) continue;
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (doc.RootElement.TryGetProperty("ok", out var ok) && ok.GetBoolean())
                {
                    var token = doc.RootElement.GetProperty("token").GetString() ?? "";
                    var email = await FetchEmailAsync(token).ConfigureAwait(false) ?? provider;
                    return await SaveAsync(token, email).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { /* on réessaie au prochain tour */ }
        }
        return (false, ct.IsCancellationRequested ? "Connexion annulée." : "Délai dépassé : la connexion dans le navigateur n'a pas abouti.");
    }

    public void SignOut() { Forget(); }

    private async Task<string?> FetchEmailAsync(string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, _config.Url("/api/account/me"));
        req.Headers.Add("Cookie", "pulsar_session=" + token);
        using var res = await _http.SendAsync(req).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException("me : " + (int)res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
        return doc.RootElement.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object && u.TryGetProperty("email", out var e) ? e.GetString() : null;
    }

    private Task<(bool, string)> SaveAsync(string token, string email)
    {
        if (token.Length != 64) return Task.FromResult((false, "Réponse inattendue du serveur."));
        _token = token; Email = email;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllBytes(FilePath, ProtectedData.Protect(Encoding.UTF8.GetBytes(email + "\n" + token), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { App.Log("Session du compte non mémorisée : " + ex.Message); }
        return Task.FromResult((true, "Connecté."));
    }

    private void Forget()
    {
        _token = null; Email = null;
        try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
