using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using Pulsar.Core.Licensing;
using Pulsar.Core.Updates;

namespace Pulsar.App.Services;

/// <summary>
/// Mise à jour dans l'application. Interroge le site officiel (/api/release), propose la nouvelle version, puis télécharge l'installateur,
/// vérifie son empreinte SHA-256 (publiée par le site) et le lance en mode silencieux. Rien n'est installé sans clic de l'utilisateur ;
/// un fichier dont l'empreinte ne correspond pas n'est jamais lancé.
/// </summary>
public sealed class UpdateService
{
    private const long MaxInstallerBytes = 800L * 1024 * 1024;
    private static readonly HttpClient Http = CreateClient();

    private readonly StoreConfig _config;
    private int _busy;

    public UpdateService(StoreConfig config) => _config = config;

    /// <summary>Version installée (numéro de la compilation).</summary>
    public static string CurrentVersion => LicenseFactory.AppVersion;

    /// <summary>Dernière version plus récente que celle installée, sinon null.</summary>
    public UpdateInfo? Available { get; private set; }
    /// <summary>Levé (n'importe quel thread) quand une nouvelle version est trouvée.</summary>
    public event Action? AvailableChanged;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Pulsar/" + LicenseFactory.AppVersion);
        return c;
    }

    /// <summary>Un seul installateur public (Démo au départ, Premium avec une clé). Une version sans clé publique reste sur l'installateur Démo.</summary>
    private string EditionQuery => _config.IsConfigured ? "" : "?edition=demo";

    /// <summary>Interroge le site. Silencieux : sans internet ou sans site configuré, ne fait rien.</summary>
    public async Task CheckAsync(CancellationToken ct = default)
    {
        if (!_config.SiteAvailable) return;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            var json = await Http.GetStringAsync(_config.Url("/api/release" + EditionQuery), cts.Token).ConfigureAwait(false);
            var info = UpdateLogic.ParseRelease(json);
            var found = info is not null && UpdateLogic.IsNewer(CurrentVersion, info.Version) ? info : null;
            if (found?.Version == Available?.Version) return;
            Available = found;
            if (found is not null) AvailableChanged?.Invoke();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            App.Log("Vérification de mise à jour : " + ex.Message);
        }
    }

    public sealed class UpdateException : Exception { public UpdateException(string message) : base(message) { } }

    /// <summary>Télécharge l'installateur, contrôle l'empreinte et le lance. Lève <see cref="UpdateException"/> (message déjà prêt pour l'utilisateur).</summary>
    /// <returns>Vrai si l'installateur a été lancé (PULSAR doit alors se fermer).</returns>
    public async Task<bool> DownloadAndInstallAsync(UpdateInfo info, IProgress<double> progress, CancellationToken ct = default)
    {
        if (info.Sha256.Length != 64) throw new UpdateException("Empreinte du fichier inconnue : utilisez la page de téléchargement du site.");
        if (Interlocked.Exchange(ref _busy, 1) == 1) return false;
        string? file = null;
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "PulsarUpdate");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.EnumerateFiles(dir, "PulsarSetup-*.exe")) { try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            file = Path.Combine(dir, $"PulsarSetup-{info.Version}.exe");

            try
            {
                using var res = await Http.GetAsync(_config.Url("/api/download" + EditionQuery), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                res.EnsureSuccessStatusCode();
                var total = res.Content.Headers.ContentLength ?? info.SizeBytes;
                if (total > MaxInstallerBytes) throw new UpdateException("Le fichier téléchargé n'est pas valide.");
                await using var src = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                var buffer = new byte[81920];
                long done = 0; int n;
                while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    done += n;
                    if (done > MaxInstallerBytes) throw new UpdateException("Le fichier téléchargé n'est pas valide.");
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    if (total > 0) progress.Report(Math.Min(1.0, (double)done / total));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
            {
                App.Log("Téléchargement de la mise à jour : " + ex.Message);
                throw new UpdateException("Le téléchargement a échoué. Vérifiez votre connexion puis réessayez.");
            }

            string actual;
            await using (var check = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(check, ct).ConfigureAwait(false)).ToLowerInvariant();
            if (!UpdateLogic.HashMatches(info.Sha256, actual))
            {
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                App.Log($"Mise à jour : empreinte différente (attendue {info.Sha256}, reçue {actual}).");
                throw new UpdateException("Le fichier téléchargé ne correspond pas à l'empreinte publiée (version peut-être en cours de publication). Réessayez dans quelques minutes.");
            }

            try
            {
                // Windows peut demander l'autorisation (contrôle de compte) : si l'utilisateur refuse, PULSAR reste ouvert.
                Process.Start(new ProcessStartInfo(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS") { UseShellExecute = true });
                return true;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                App.Log("Lancement de l'installateur : " + ex.Message);
                throw new UpdateException("L'installation a été annulée ou refusée par Windows.");
            }
        }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }
}
