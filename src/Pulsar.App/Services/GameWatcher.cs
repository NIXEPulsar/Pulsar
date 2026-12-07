using System.Diagnostics;
using System.Windows.Threading;
using Pulsar.Core.Gaming;

namespace Pulsar.App.Services;

/// <summary>
/// Surveille (si le réglage est activé) le démarrage d'un jeu connu et propose alors le Mode Gaming.
/// Lecture seule : seuls les noms de processus sont consultés, hors du thread d'interface, toutes les 10 s.
/// </summary>
public sealed class GameWatcher : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly HashSet<int> _seen = new();
    private bool _busy;

    public event Action<KnownGame>? GameStarted;

    public GameWatcher(Dispatcher dispatcher)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += async (_, _) => await CheckAsync();
    }

    public bool Enabled
    {
        get => _timer.IsEnabled;
        set { if (value) _timer.Start(); else { _timer.Stop(); _seen.Clear(); } }
    }

    private async Task CheckAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var found = await Task.Run(() =>
            {
                var list = new List<(int Pid, KnownGame Game)>();
                foreach (var p in Process.GetProcesses())
                {
                    try { if (KnownGames.ByProcess(p.ProcessName) is { } g) list.Add((p.Id, g)); }
                    catch (InvalidOperationException) { }
                    finally { p.Dispose(); }
                }
                return list;
            });
            var alive = found.Select(f => f.Pid).ToHashSet();
            _seen.RemoveWhere(pid => !alive.Contains(pid));
            foreach (var (pid, game) in found)
                if (_seen.Add(pid)) { GameStarted?.Invoke(game); break; } // une proposition à la fois
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            App.Log("Surveillance des jeux : " + ex.Message);
        }
        finally { _busy = false; }
    }

    public void Dispose() => _timer.Stop();
}
