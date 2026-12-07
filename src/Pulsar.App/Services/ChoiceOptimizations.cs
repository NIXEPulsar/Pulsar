using System.Diagnostics;
using System.Text.Json;
using Pulsar.Core.Analysis;
using Pulsar.Core.Gaming;
using Pulsar.Core.Optimization;

namespace Pulsar.App.Services;

/// <summary>Un élément à cocher à l'intérieur d'une optimisation (une application à fermer, un programme de démarrage…).</summary>
public sealed record OptionChoice(string Key, string Label, string Detail, bool SelectedByDefault);

/// <summary>Optimisation dont l'utilisateur choisit les éléments concernés avant l'application.</summary>
public interface IChoiceOptimization : IOptimization
{
    IReadOnlyList<OptionChoice> GetChoices();
    void SetSelected(IEnumerable<string> keys);
}

/// <summary>
/// Ferme, au choix de l'utilisateur, des applications ouvertes qui consomment de la mémoire.
/// Garde-fous : seules les applications à fenêtre visible de la session sont proposées, jamais un composant Windows,
/// un jeu connu ou PULSAR ; la fermeture est demandée poliment (la fenêtre peut proposer d'enregistrer) et
/// aucun processus n'est jamais tué de force.
/// </summary>
public sealed class CloseAppsOptimization : IChoiceOptimization
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "winlogon", "csrss", "svchost", "taskmgr", "pulsar", "searchhost", "searchapp", "shellexperiencehost",
        "startmenuexperiencehost", "textinputhost", "applicationframehost", "sihost", "ctfmon", "runtimebroker", "systemsettings",
        "lockapp", "securityhealthsystray", "msmpeng", "widgets", "idle", "system", "devenv", "obs64", "obs32",
    };

    private HashSet<string> _selected = new();
    private int _closed;

    public string Id => "apps.close-background";
    public string Title => "Fermer des applications ouvertes inutiles";
    public string Description => "Libère de la mémoire et du processeur en fermant les applications que vous cochez ci-dessous.";
    public string Consequences => "Les applications cochées reçoivent une demande de fermeture normale : elles peuvent vous proposer d'enregistrer leur travail. " +
                                  "Rien n'est fermé de force. À relancer vous-même au besoin.";
    public string Justification => "Les applications ouvertes (navigateurs, lanceurs, messageries) occupent de la mémoire vive et du processeur pendant un jeu.";
    public bool RequiresAdministrator => false;
    public bool IsReversible => false;

    public static IReadOnlyList<(int Pid, string Name, string Title, long Bytes)> FindCandidates()
    {
        var list = new List<(int, string, string, long)>();
        var me = Environment.ProcessId;
        var session = Process.GetCurrentProcess().SessionId;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == me || p.SessionId != session || p.MainWindowHandle == IntPtr.Zero) continue;
                var title = p.MainWindowTitle;
                if (string.IsNullOrWhiteSpace(title) || Protected.Contains(p.ProcessName) || KnownGames.ByProcess(p.ProcessName) is not null) continue;
                list.Add((p.Id, p.ProcessName, title, p.WorkingSet64));
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            finally { p.Dispose(); }
        }
        return list.OrderByDescending(c => c.Item4).Take(12).ToList();
    }

    // La clé d'un choix est « pid:nom » : on ne ferme jamais un autre processus que celui qui a été affiché.
    public IReadOnlyList<OptionChoice> GetChoices() =>
        FindCandidates().Select(c => new OptionChoice($"{c.Pid}:{c.Name}", $"{c.Name}  —  {ByteFormat.Format(c.Bytes)}",
            c.Title.Length > 70 ? c.Title[..70] + "…" : c.Title, false)).ToList();

    public void SetSelected(IEnumerable<string> keys) => _selected = new HashSet<string>(keys, StringComparer.Ordinal);

    public Task<InspectionResult> InspectAsync(CancellationToken ct)
    {
        var c = FindCandidates();
        var total = c.Sum(x => x.Bytes);
        return Task.FromResult(c.Count > 0 && total >= 400L * 1024 * 1024
            ? InspectionResult.Recommended($"{c.Count} application(s) ouverte(s) utilisent {ByteFormat.Format(total)} de mémoire : à vous de choisir lesquelles fermer.")
            : InspectionResult.NotNeeded(c.Count == 0 ? "Aucune application ouverte à fermer." : $"Peu de mémoire utilisée par les applications ouvertes ({ByteFormat.Format(total)})."));
    }

    public Task<string> CaptureBackupAsync(CancellationToken ct) =>
        Task.FromResult(JsonSerializer.Serialize(new { Closing = _selected.ToArray(), Note = "Applications fermées : à relancer manuellement." }));

    public async Task ApplyAsync(CancellationToken ct)
    {
        _closed = 0;
        var asked = new List<int>();
        foreach (var key in _selected)
        {
            var sep = key.IndexOf(':');
            if (sep < 0 || !int.TryParse(key[..sep], out var pid)) continue;
            var name = key[(sep + 1)..];
            try
            {
                using var p = Process.GetProcessById(pid);
                // Le nom doit toujours correspondre : le PID a pu être réutilisé par un autre programme.
                if (!p.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase) || Protected.Contains(name)) continue;
                if (p.CloseMainWindow()) asked.Add(pid);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        var deadline = DateTime.UtcNow.AddSeconds(6);
        while (asked.Count > 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(300, ct).ConfigureAwait(false);
            asked.RemoveAll(pid => { try { using var p = Process.GetProcessById(pid); return p.HasExited; } catch (ArgumentException) { return true; } });
            if (asked.Count == 0) break;
        }
        _closed = _selected.Count - asked.Count;
    }

    public Task<bool> VerifyAsync(CancellationToken ct) => Task.FromResult(_selected.Count == 0 || _closed > 0);

    public Task RestoreAsync(string backup, CancellationToken ct) =>
        throw new InvalidOperationException("Les applications fermées ne peuvent pas être rouvertes automatiquement.");
}

/// <summary>
/// Désactive, au choix, des programmes qui se lancent au démarrage de Windows. Même mécanisme que le Gestionnaire des tâches
/// (HKCU, StartupApproved) : rien n'est supprimé, aucun droit administrateur, entièrement réversible.
/// </summary>
public sealed class StartupAppsOptimization : IChoiceOptimization
{
    private HashSet<string> _selected = new();

    public string Id => "startup.disable-apps";
    public string Title => "Accélérer le démarrage de Windows";
    public string Description => "Empêche les programmes que vous cochez de se lancer à l'ouverture de session.";
    public string Consequences => "Ces programmes ne démarreront plus avec Windows (vous pouvez toujours les lancer à la main). Aucun programme n'est supprimé ; réversible.";
    public string Justification => "Moins de programmes au démarrage = démarrage plus rapide et moins de mémoire occupée en permanence. Réglage HKCU StartupApproved, identique au Gestionnaire des tâches.";
    public bool RequiresAdministrator => false;
    public bool IsReversible => true;

    private static List<StartupItem> Candidates() =>
        StartupManager.List().Where(i => i.Enabled && !i.IsProtected).ToList();

    private static string KeyOf(StartupItem i) => $"{(int)i.Source}|{i.Name}";

    public IReadOnlyList<OptionChoice> GetChoices() =>
        Candidates().Select(i => new OptionChoice(KeyOf(i), i.Name, i.Command.Length > 80 ? i.Command[..80] + "…" : i.Command, false)).ToList();

    public void SetSelected(IEnumerable<string> keys) => _selected = new HashSet<string>(keys, StringComparer.Ordinal);

    public Task<InspectionResult> InspectAsync(CancellationToken ct)
    {
        var n = Candidates().Count;
        return Task.FromResult(n >= 5
            ? InspectionResult.Recommended($"{n} programmes se lancent au démarrage : cochez ceux dont vous n'avez pas besoin.")
            : InspectionResult.NotNeeded(n == 0 ? "Aucun programme de démarrage modifiable." : $"{n} programme(s) au démarrage : peu d'effet attendu."));
    }

    public Task<string> CaptureBackupAsync(CancellationToken ct) =>
        Task.FromResult(JsonSerializer.Serialize(_selected.ToArray()));

    private IEnumerable<StartupItem> Selected() => StartupManager.List().Where(i => _selected.Contains(KeyOf(i)) && !i.IsProtected);

    public Task ApplyAsync(CancellationToken ct)
    {
        foreach (var i in Selected()) StartupManager.SetEnabled(i, false);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync(CancellationToken ct) =>
        Task.FromResult(_selected.Count == 0 || StartupManager.List().Where(i => _selected.Contains(KeyOf(i))).All(i => !i.Enabled));

    public Task RestoreAsync(string backup, CancellationToken ct)
    {
        var keys = JsonSerializer.Deserialize<string[]>(backup) ?? Array.Empty<string>();
        foreach (var i in StartupManager.List().Where(i => keys.Contains(KeyOf(i)) && !i.IsProtected)) StartupManager.SetEnabled(i, true);
        return Task.CompletedTask;
    }
}
