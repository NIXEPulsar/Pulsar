using System.Windows.Threading;
using Pulsar.Core.Metrics;
using Pulsar.Core.Models;

namespace Pulsar.App.Services;

/// <summary>
/// Boucle de mesure unique, partagée par toutes les pages (aucune page ne lit les capteurs elle-même).
/// Léger : un seul thread de fond, intervalle réglable, ralenti automatiquement quand la fenêtre est réduite.
/// </summary>
public sealed class MonitoringService : IDisposable
{
    private readonly ISensorMonitor _monitor;
    private readonly Dispatcher _dispatcher;
    private readonly Func<int> _intervalMs;
    private readonly Func<bool> _isBackground;
    private readonly Dictionary<string, SampleHistory> _histories = new();
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    /// <summary>Déclenché sur le thread de l'interface après chaque mesure.</summary>
    public event Action<SensorSnapshot>? Updated;

    public SensorSnapshot? Latest { get; private set; }

    private static readonly (string Key, Func<SensorSnapshot, double?> Select)[] Series =
    {
        ("cpu.load", s => s.CpuLoad.Value), ("cpu.temp", s => s.CpuTemperature.Value),
        ("cpu.freq", s => s.CpuFrequency.Value), ("cpu.power", s => s.CpuPower.Value),
        ("gpu.load", s => s.GpuLoad.Value), ("gpu.temp", s => s.GpuTemperature.Value),
        ("gpu.freq", s => s.GpuFrequency.Value), ("gpu.power", s => s.GpuPower.Value),
        ("ram.percent", s => RamPercent(s)), ("vram.used", s => s.VramUsedBytes.Value),
    };

    public static double? RamPercent(SensorSnapshot s) =>
        s.RamUsedBytes.Value is { } u && s.RamAvailableBytes.Value is { } a && u + a > 0 ? u / (u + a) * 100.0 : null;

    public MonitoringService(ISensorMonitor monitor, Dispatcher dispatcher, Func<int> intervalMs, Func<bool> isBackground)
    {
        _monitor = monitor;
        _dispatcher = dispatcher;
        _intervalMs = intervalMs;
        _isBackground = isBackground;
        foreach (var (key, _) in Series) _histories[key] = new SampleHistory(TimeSpan.FromHours(1), 15_000);
    }

    public SampleHistory History(string key) => _histories[key];

    public void Start() => _loop ??= Task.Run(LoopAsync);

    private async Task LoopAsync()
    {
        var ct = _cts.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var snapshot = _monitor.Read();
                foreach (var (key, select) in Series) _histories[key].Add(snapshot.Timestamp, select(snapshot));
                Latest = snapshot;
                _ = _dispatcher.BeginInvoke(new Action(() => Updated?.Invoke(snapshot)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                App.Log("Mesure des capteurs : " + ex.Message);
            }

            try
            {
                int interval;
                try { interval = Math.Max(250, _intervalMs()) * (_isBackground() ? 4 : 1); }
                catch (Exception ex) { App.Log("Intervalle des capteurs : " + ex.Message); interval = 1000; } // la boucle ne doit jamais s'arrêter
                await Task.Delay(interval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _loop?.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { /* annulation attendue */ }
        _monitor.Dispose();
        _cts.Dispose();
    }
}
