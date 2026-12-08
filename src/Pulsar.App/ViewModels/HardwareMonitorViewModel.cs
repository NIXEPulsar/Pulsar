using System.Collections.ObjectModel;
using Pulsar.App.Services;
using Pulsar.Core.Models;

namespace Pulsar.App.ViewModels;

public sealed class StorageTempViewModel : ViewModelBase
{
    private string _text = SensorValue.UnavailableText;
    public StorageTempViewModel(string name) => Name = name;
    public string Name { get; }
    public string Text { get => _text; set => Set(ref _text, value); }
}

public sealed class ComponentCardViewModel : ViewModelBase
{
    private string _subtitle = "Détection en cours…";
    public ComponentCardViewModel(string title, IReadOnlyList<MetricViewModel> metrics) { Title = title; Metrics = metrics; }
    public string Title { get; }
    public string Subtitle { get => _subtitle; set => Set(ref _subtitle, value); }
    public IReadOnlyList<MetricViewModel> Metrics { get; }
}

public sealed class HardwareMonitorViewModel : PageViewModel
{
    private static readonly (string Label, TimeSpan Span)[] Periods =
    {
        ("1 min", TimeSpan.FromMinutes(1)), ("5 min", TimeSpan.FromMinutes(5)),
        ("15 min", TimeSpan.FromMinutes(15)), ("1 h", TimeSpan.FromHours(1)),
    };

    private readonly PulsarContext _ctx;
    private TimeSpan _span = TimeSpan.FromMinutes(1);
    private string _sensorNote;

    public HardwareMonitorViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        _sensorNote = ctx.SensorNote ?? "";

        Cpu = new ComponentCardViewModel("Processeur", new[]
            { MetricViewModel.CpuLoad(), MetricViewModel.CpuTemp(), MetricViewModel.CpuFreq(), MetricViewModel.CpuPower() });
        Gpu = new ComponentCardViewModel("Carte graphique", new[]
            { MetricViewModel.GpuLoad(), MetricViewModel.GpuTemp(), MetricViewModel.GpuFreq(), MetricViewModel.GpuPower(), MetricViewModel.Vram() });
        Ram = new ComponentCardViewModel("Mémoire (RAM)", new[] { MetricViewModel.Ram() });
        Cards = new[] { Cpu, Gpu, Ram };

        Period = new ChoiceGroup(Periods.Select(p => (p.Label, (object)p.Span)), _span);
        Period.Changed += v => { _span = (TimeSpan)v; if (_ctx.Monitoring.Latest is { } s) Refresh(s); };

        Refresh_ = new ChoiceGroup(new (string, object)[]
            { ("0,25 s", 250), ("0,5 s", 500), ("1 s", 1000), ("2 s", 2000), ("5 s", 5000) },
            ctx.Settings.Current.RefreshIntervalMs);
        Refresh_.Changed += v =>
        {
            ctx.Settings.Current.RefreshIntervalMs = (int)v;
            TrySave();
        };

        ctx.Monitoring.Updated += s => { if (IsActive) Refresh(s); };
        ctx.ProfileChanged += ApplyProfile;
        if (ctx.Profile is not null) ApplyProfile();
        else _ = ctx.DetectAsync();
    }

    public ComponentCardViewModel Cpu { get; }
    public ComponentCardViewModel Gpu { get; }
    public ComponentCardViewModel Ram { get; }
    public IReadOnlyList<ComponentCardViewModel> Cards { get; }
    public ObservableCollection<StorageTempViewModel> StorageTemps { get; } = new();
    public ObservableCollection<StorageTempViewModel> Fans { get; } = new();
    private string _fanNote = "";
    public string FanNote { get => _fanNote; set => Set(ref _fanNote, value); }
    public ObservableCollection<DiskRowViewModel> Disks { get; } = new();
    public ChoiceGroup Period { get; }
    /// <summary>Sélecteur de fréquence d'actualisation (réglage partagé avec la page Settings).</summary>
    public ChoiceGroup Refresh_ { get; }
    private string _liveText = "En attente de la première mesure…", _coverage = "";
    /// <summary>Fraîcheur réelle de la dernière mesure (heure de l'échantillon) : prouve que le suivi est vivant.</summary>
    public string LiveText { get => _liveText; private set => Set(ref _liveText, value); }
    /// <summary>Quels capteurs répondent réellement sur ce PC.</summary>
    public string Coverage { get => _coverage; private set => Set(ref _coverage, value); }
    public string SensorNote { get => _sensorNote; private set => Set(ref _sensorNote, value); }

    protected override void OnActiveChanged()
    {
        if (IsActive) Refresh_.SetSilently(_ctx.Settings.Current.RefreshIntervalMs);
        if (IsActive && _ctx.Monitoring.Latest is { } s) Refresh(s);
    }

    private void ApplyProfile()
    {
        var p = _ctx.Profile;
        if (p is null) return;
        Cpu.Subtitle = p.Cpu.Model ?? SensorValue.UnavailableText;
        Gpu.Subtitle = p.Gpus.Count == 0 ? SensorValue.UnavailableText : string.Join(" / ", p.Gpus.Select(g => g.Model ?? SensorValue.UnavailableText));
        Ram.Subtitle = Pulsar.Core.Analysis.ByteFormat.Format(p.Ram.TotalBytes) +
                       (p.Ram.FrequencyMhz is { } f ? $" à {f:0} MHz" : "");
        Disks.Clear();
        foreach (var d in p.Disks) Disks.Add(new DiskRowViewModel(d));
    }

    private void Refresh(SensorSnapshot s)
    {
        SensorNote = _ctx.SensorNote ?? "";
        LiveText = $"● En direct · dernière mesure {s.Timestamp.LocalDateTime:HH:mm:ss} · actualisation {_ctx.Settings.Current.RefreshIntervalMs / 1000.0:0.##} s";
        string Ok(string n, bool b) => (b ? "✔ " : "✘ ") + n;
        Coverage = string.Join("   ", Ok("CPU charge", s.CpuLoad.Value.HasValue), Ok("CPU temp.", s.CpuTemperature.Value.HasValue),
            Ok("CPU fréq.", s.CpuFrequency.Value.HasValue), Ok("GPU charge", s.GpuLoad.Value.HasValue), Ok("GPU temp.", s.GpuTemperature.Value.HasValue),
            Ok("GPU fréq.", s.GpuFrequency.Value.HasValue), Ok("RAM", s.RamUsedBytes.Value.HasValue), Ok("VRAM", s.VramUsedBytes.Value.HasValue));
        foreach (var card in Cards)
            foreach (var m in card.Metrics) m.Update(_ctx.Monitoring, s, _span);

        if (s.Storage is { } storage)
        {
            foreach (var r in storage)
            {
                var row = StorageTemps.FirstOrDefault(x => x.Name == r.Name);
                if (row is null) { row = new StorageTempViewModel(r.Name); StorageTemps.Add(row); }
                row.Text = r.Temperature.Display("0");
            }
        }

        if (s.Fans is { Count: > 0 } fans)
        {
            foreach (var f in fans)
            {
                var row = Fans.FirstOrDefault(x => x.Name == f.Name);
                if (row is null) { row = new StorageTempViewModel(f.Name); Fans.Add(row); }
                row.Text = f.Rpm.Display("0");
            }
            FanNote = "";
        }
        else FanNote = "Ventilateurs : non disponible (aucun capteur lisible sur ce PC ; certaines cartes mères exigent de lancer PULSAR en administrateur).";
    }

    private void TrySave()
    {
        try { _ctx.Settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Enregistrement des réglages : " + ex.Message); }
    }
}
