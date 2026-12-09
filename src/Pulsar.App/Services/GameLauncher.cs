using System.Diagnostics;
using Pulsar.Core.Gaming;

namespace Pulsar.App.Services;

/// <summary>
/// Lancement d'un jeu depuis la bibliothèque. Chaîne : identification, profil, état du PC, Mode Gaming (confirmé par l'utilisateur),
/// overlay, lancement, mesure des FPS, puis restauration à la fermeture du jeu.
/// Règle absolue : une étape qui échoue est signalée mais ne bloque JAMAIS le lancement du jeu.
/// </summary>
public sealed class GameLauncher
{
    private readonly PulsarContext _ctx;
    private readonly GameLibraryService _library;
    private bool _busy;

    public GameLauncher(PulsarContext ctx, GameLibraryService library) { _ctx = ctx; _library = library; }

    public bool IsBusy => _busy;

    /// <summary>Texte de l'état du PC avant lancement (valeurs réellement lues, sinon « N/A »).</summary>
    public static string PcStatus()
    {
        var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        var ram = NativeMethods.GlobalMemoryStatusEx(ref mem)
            ? $"RAM libre : {mem.ullAvailPhys / 1073741824.0:0.0} Go sur {mem.ullTotalPhys / 1073741824.0:0.0} Go"
            : "RAM libre : N/A";
        string plan;
        try { plan = "Plan d'alimentation : " + (PowerPlans.List().FirstOrDefault(p => p.IsActive)?.Name ?? "N/A"); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { plan = "Plan d'alimentation : N/A"; }
        return ram + " · " + plan;
    }

    public async Task<string> LaunchAsync(DetectedGame game, bool optimize, Action<string> step)
    {
        if (_busy) return "Un lancement est déjà en cours.";
        if (!game.Installed && string.IsNullOrEmpty(game.LaunchUri) && string.IsNullOrEmpty(game.ExePath))
            return "Ce jeu est introuvable : rien à lancer.";
        _busy = true;
        Guid? gamingSession = null;
        try
        {
            var flags = _library.Data.FlagsOf(game.Id);
            var profile = _library.Data.ProfileOf(game.Id);
            if (optimize)
            {
                step($"Profil « {GameProfiles.Label(profile)} » chargé.");
                step(PcStatus());
                if (flags.PrepareWindows)
                {
                    step("Analyse rapide et préparation de Windows (vous validez avant toute modification)…");
                    try
                    {
                        var msg = await _ctx.GamingMode.PrepareAsync(game.Name);
                        gamingSession = _ctx.GamingMode.LastSession;
                        step(msg);
                    }
                    catch (Exception ex) { App.Log("Lancement : préparation échouée : " + ex.Message); step("Préparation impossible, le jeu se lance quand même."); }
                }
                else step("Ce profil ne modifie rien dans Windows.");
                if (flags.ShowOverlay)
                {
                    try { _ctx.Overlay.GameName = game.Name; if (!_ctx.Overlay.IsVisible) _ctx.Overlay.Show(); step("Overlay activé."); }
                    catch (Exception ex) { App.Log("Lancement : overlay : " + ex.Message); step("Overlay indisponible, le jeu se lance quand même."); }
                }
            }
            else step("Lancement direct, sans optimisation.");

            step("Lancement du jeu…");
            if (!Start(game, out var err)) return "Impossible de lancer le jeu : " + err;
            _library.Data.LastLaunch[game.Id] = DateTimeOffset.Now;
            _library.Save();

            _ = FollowAsync(game, optimize && flags.MeasureFps, gamingSession, flags.ShowOverlay && optimize, optimize && GameProfiles.RaisesPriority(profile));
            return optimize && flags.MeasureFps
                ? "Jeu lancé. La mesure des FPS démarrera dès que le jeu affichera des images."
                : "Jeu lancé.";
        }
        catch (Exception ex)
        {
            App.Log("Lancement : " + ex);
            return "Le lancement a échoué : " + ex.Message;
        }
        finally { _busy = false; }
    }

    /// <summary>Priorité « Élevée » pour le processus du jeu. Elle disparaît avec le processus : rien à restaurer. Un jeu protégé par un anti-triche peut refuser : on le note, sans insister.</summary>
    private static void RaisePriority(int pid, string name)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.PriorityClass is ProcessPriorityClass.High or ProcessPriorityClass.RealTime) return;
            p.PriorityClass = ProcessPriorityClass.High;
            App.Log($"Priorité élevée donnée à {name} (pid {pid}).");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        { App.Log($"Priorité du jeu inchangée ({name}) : " + ex.Message); }
    }

    private static bool Start(DetectedGame g, out string error)
    {
        error = "";
        try
        {
            // Lanceur officiel (Steam, Epic, Ubisoft) en priorité : le jeu démarre comme depuis la plateforme, avec son anti-triche.
            var target = !string.IsNullOrEmpty(g.LaunchUri) ? g.LaunchUri : g.ExePath;
            if (string.IsNullOrEmpty(target)) { error = "aucun exécutable connu (ouvrez le jeu depuis sa plateforme)."; return false; }
            var psi = new ProcessStartInfo(target) { UseShellExecute = true };
            if (g.LaunchUri is null && g.InstallDirectory is { Length: > 0 } wd && Directory.Exists(wd)) psi.WorkingDirectory = Path.GetDirectoryName(g.ExePath) ?? wd;
            using var _ = Process.Start(psi);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Attend l'apparition du jeu (3 min max), lance la mesure, puis restaure tout à sa fermeture.</summary>
    private async Task FollowAsync(DetectedGame game, bool measure, Guid? gamingSession, bool overlayWasOurs, bool raisePriority = false)
    {
        try
        {
            RunningGame? run = null;
            var deadline = DateTime.UtcNow.AddMinutes(3);
            while (DateTime.UtcNow < deadline && run is null)
            {
                await Task.Delay(3000);
                run = (await Task.Run(() => GameDetectionService.FindRunning(new[] { game }))).FirstOrDefault();
            }
            if (run is null) { App.Log("Lancement : le processus du jeu n'a pas été vu (le jeu a peut-être été annulé)."); return; }
            App.Log($"Lancement : jeu détecté ({run.ProcessName}, pid {run.ProcessId}).");
            if (raisePriority) RaisePriority(run.ProcessId, run.ProcessName);
            if (measure && !_ctx.Fps.IsRunning)
            {
                _ctx.Overlay.GameName = game.Name;
                if (!await _ctx.Fps.StartAsync(run.ProcessName)) App.Log("Mesure FPS impossible : " + _ctx.Fps.Status);
            }
            while (true)
            {
                await Task.Delay(4000);
                var alive = (await Task.Run(() => GameDetectionService.FindRunning(new[] { game }))).Any(r => r.ProcessId == run.ProcessId);
                if (!alive) break;
            }
            App.Log("Lancement : le jeu est fermé, restauration.");
            if (_ctx.Fps.IsRunning && string.Equals(_ctx.Fps.TargetProcess, run.ProcessName, StringComparison.OrdinalIgnoreCase)) _ctx.Fps.Stop();
            if (overlayWasOurs && _ctx.Overlay.IsVisible) _ctx.Overlay.Hide();
            if (gamingSession is not null) App.Log("Mode Gaming restauré : " + await _ctx.GamingMode.UndoAsync());
        }
        catch (Exception ex) { App.Log("Suivi du jeu : " + ex); }
    }
}
