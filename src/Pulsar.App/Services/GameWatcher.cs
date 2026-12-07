using System.Diagnostics;
using System.Windows.Threading;
using Pulsar.Core.Gaming;

namespace Pulsar.App.Services;

/// <summary>
/// Surveille (si un réglage automatique est activé) le démarrage et l'arrêt d'un jeu connu.
/// Lecture seule : seuls les noms de processus sont consultés, hors du thread d'interface, toutes les 4 s.
/// </summary>
public sealed class GameWatcher : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<int, string> _seen = new();
    private bool _busy;

    public event Action<KnownGame, string>? GameStarted;
    public event Action<string>? GameExited;

    public GameWatcher(Dispatcher dispatcher)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        _timer.Tick += async (_, _) => await CheckAsync();
    }

    public bool Enabled
    {
        get => _timer.IsEnabled;
        set { if (value) { if (!_timer.IsEnabled) { _timer.Start(); _ = CheckAsync(); } } else { _timer.Stop(); _seen.Clear(); } }
    }

    private async Task CheckAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var found = await Task.Run(() =>
            {
                var list = new List<(int Pid, KnownGame Game, string Name)>();
                foreach (var p in Process.GetProcesses())
                {
                    try { if (KnownGames.ByProcess(p.ProcessName) is { } g) list.Add((p.Id, g, p.ProcessName)); }
                    catch (InvalidOperationException) { }
                    finally { p.Dispose(); }
                }
                return list;
            });
            var alive = found.Select(f => f.Pid).ToHashSet();
            foreach (var gone in _seen.Where(kv => !alive.Contains(kv.Key)).ToList())
            {
                _seen.Remove(gone.Key);
                GameExited?.Invoke(gone.Value);
            }
            foreach (var (pid, game, name) in found)
                if (_seen.TryAdd(pid, name)) { GameStarted?.Invoke(game, name); break; } // un jeu à la fois
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            App.Log("Surveillance des jeux : " + ex.Message);
        }
        finally { _busy = false; }
    }

    public void Dispose() => _timer.Stop();
}
