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
        Values = monitoring.History(_historyKey).Values(span, 150);
    }

    // ---- Fabriques ----
    public static MetricViewModel CpuLoad() => new("Utilisation", "cpu.load", s => s.CpuLoad.Display("0"), 0, 100, s => s.CpuLoad.Value);
    public static MetricViewModel CpuTemp() => new("Température", "cpu.temp", s => s.CpuTemperature.Display("0"), null, null, s => s.CpuTemperature.Value);
    public static MetricViewModel CpuFreq() => new("Fréquence", "cpu.freq", s => s.CpuFrequency.Display("0"));
    public static MetricViewModel CpuPower() => new("Consommation", "cpu.power", s => s.CpuPower.Display("0.0"));
    public static MetricViewModel GpuLoad() => new("Utilisation", "gpu.load", s => s.GpuLoad.Display("0"), 0, 100, s => s.GpuLoad.Value);
    public static MetricViewModel GpuTemp() => new("Température", "gpu.temp", s => s.GpuTemperature.Display("0"), null, null, s => s.GpuTemperature.Value);
    public static MetricViewModel GpuFreq() => new("Fréquence", "gpu.freq", s => s.GpuFrequency.Display("0"));
    public static MetricViewModel GpuPower() => new("Consommation", "gpu.power", s => s.GpuPower.Display("0.0"));
    public static MetricViewModel Vram() => new("VRAM utilisée", "vram.used",
        s => Pulsar.Core.Analysis.ByteFormat.Format(s.VramUsedBytes.Value));

    public static MetricViewModel Ram() => new("Mémoire utilisée", "ram.percent", s =>
    {
        var pct = MonitoringService.RamPercent(s);
        if (pct is null) return SensorValue.UnavailableText;
        var f = Pulsar.Core.Analysis.ByteFormat.Format(s.RamUsedBytes.Value);
        var total = Pulsar.Core.Analysis.ByteFormat.Format(s.RamUsedBytes.Value + s.RamAvailableBytes.Value);
        return $"{f} / {total} ({pct.Value:0} %)";
    }, 0, 100, s => MonitoringService.RamPercent(s));
}
