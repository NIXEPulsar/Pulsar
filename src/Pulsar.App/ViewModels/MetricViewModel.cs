using Pulsar.App.Services;
using Pulsar.Core.Models;

namespace Pulsar.App.ViewModels;

/// <summary>Une mesure affichée : valeur textuelle courante + courbe d'historique. Jamais de valeur inventée.</summary>
public sealed class MetricViewModel : ViewModelBase
{
    private readonly Func<SensorSnapshot, string> _text;
    private readonly string _historyKey;
    private string _valueText = SensorValue.UnavailableText;
    private IReadOnlyList<double?>? _values;
    private readonly Func<SensorSnapshot, double?>? _number;
    private double _number_ = double.NaN;

    public MetricViewModel(string label, string historyKey, Func<SensorSnapshot, string> text,
        double? min = null, double? max = null, Func<SensorSnapshot, double?>? number = null)
    {
        _number = number;
        Label = label;
        _historyKey = historyKey;
        _text = text;
        Min = min;
        Max = max;
    }

    public string Label { get; }
    public double? Min { get; }
    public double? Max { get; }
    public double MinBound => Min ?? double.NaN;
    public double MaxBound => Max ?? double.NaN;
    /// <summary>Valeur numérique courante pour les jauges ; NaN = non disponible (la jauge reste vide).</summary>
    public double Number { get => _number_; private set => Set(ref _number_, value); }
    public string ValueText { get => _valueText; private set => Set(ref _valueText, value); }
    public IReadOnlyList<double?>? Values { get => _values; private set => Set(ref _values, value); }

    public void Update(MonitoringService monitoring, SensorSnapshot snapshot, TimeSpan span)
    {
        ValueText = _text(snapshot);
        Number = _number?.Invoke(snapshot) ?? double.NaN;
        // Tampon local (thread interface) : la courbe ne dépend pas d'un autre composant.
        var now = snapshot.Timestamp;
        _local.Add((now, _number?.Invoke(snapshot) ?? ParseFallback(snapshot)));
        while (_local.Count > 4000) _local.RemoveAt(0);
        var from = now - span;
        var window = _local.Where(p => p.Time >= from).Select(p => p.Value).ToList();
        if (window.Count > 150)
        {
            var step = window.Count / 150.0;
            window = Enumerable.Range(0, 150).Select(i => window[(int)(i * step)]).ToList();
        }
        // L'historique partagé (rempli dès le démarrage, même page fermée) est préféré quand il contient une vraie courbe.
        var shared = monitoring.History(_historyKey).Values(span, 150);
        Values = shared.Count(v => v.HasValue) >= 2 ? shared : window.ToArray();
        if (!_logged && _local.Count == 1)
        {
            _logged = true;
            App.Log($"Courbe {_historyKey}: {_local.Count} point local, {monitoring.History(_historyKey).Count} dans l'historique, valeurs réelles: {_local.Count(p => p.Value.HasValue)}");
        }
    }

    private readonly List<(DateTimeOffset Time, double? Value)> _local = new();
    private bool _logged;

    // Mesures sans valeur numérique propre (fréquence, puissance, VRAM) : on lit la série partagée.
    private double? ParseFallback(SensorSnapshot s) => _fallback?.Invoke(s);
    private Func<SensorSnapshot, double?>? _fallback;
    public MetricViewModel WithSeries(Func<SensorSnapshot, double?> series) { _fallback = series; return this; }

    // ---- Fabriques ----
    public static MetricViewModel CpuLoad() => new("Utilisation", "cpu.load", s => s.CpuLoad.Display("0"), 0, 100, s => s.CpuLoad.Value);
    public static MetricViewModel CpuTemp() => new("Température", "cpu.temp", s => s.CpuTemperature.Display("0"), null, null, s => s.CpuTemperature.Value);
    public static MetricViewModel CpuFreq() => new MetricViewModel("Fréquence", "cpu.freq", s => s.CpuFrequency.Display("0")).WithSeries(s => s.CpuFrequency.Value);
    public static MetricViewModel CpuPower() => new MetricViewModel("Consommation", "cpu.power", s => s.CpuPower.Display("0.0")).WithSeries(s => s.CpuPower.Value);
    public static MetricViewModel GpuLoad() => new("Utilisation", "gpu.load", s => s.GpuLoad.Display("0"), 0, 100, s => s.GpuLoad.Value);
    public static MetricViewModel GpuTemp() => new("Température", "gpu.temp", s => s.GpuTemperature.Display("0"), null, null, s => s.GpuTemperature.Value);
    public static MetricViewModel GpuFreq() => new MetricViewModel("Fréquence", "gpu.freq", s => s.GpuFrequency.Display("0")).WithSeries(s => s.GpuFrequency.Value);
    public static MetricViewModel GpuPower() => new MetricViewModel("Consommation", "gpu.power", s => s.GpuPower.Display("0.0")).WithSeries(s => s.GpuPower.Value);
    public static MetricViewModel Vram() => new MetricViewModel("VRAM utilisée", "vram.used",
        s => Pulsar.Core.Analysis.ByteFormat.Format(s.VramUsedBytes.Value)).WithSeries(s => s.VramUsedBytes.Value);

    public static MetricViewModel Ram() => new("Mémoire utilisée", "ram.percent", s =>
    {
        var pct = MonitoringService.RamPercent(s);
        if (pct is null) return SensorValue.UnavailableText;
        var f = Pulsar.Core.Analysis.ByteFormat.Format(s.RamUsedBytes.Value);
        var total = Pulsar.Core.Analysis.ByteFormat.Format(s.RamUsedBytes.Value + s.RamAvailableBytes.Value);
        return $"{f} / {total} ({pct.Value:0} %)";
    }, 0, 100, s => MonitoringService.RamPercent(s));
}
