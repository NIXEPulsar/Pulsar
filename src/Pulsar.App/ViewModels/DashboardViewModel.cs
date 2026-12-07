using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Analysis;
using Pulsar.Core.Models;

namespace Pulsar.App.ViewModels;

public sealed class DiskRowViewModel
{
    public DiskRowViewModel(DiskInfo d)
    {
        Name = d.Name;
        var kind = d.Kind switch { DiskKind.Ssd => "SSD", DiskKind.Hdd => "HDD", _ => "Type non détecté" };
        Detail = $"{kind} · {ByteFormat.Format(d.TotalBytes)} · libre : {ByteFormat.Format(d.FreeBytes)}" +
                 (d.SmartStatus is null ? "" : " · " + d.SmartStatus);
        UsedRatio = d.TotalBytes is > 0 && d.UsedBytes is { } u ? (double)u / d.TotalBytes.Value : 0;
        HasRatio = d.TotalBytes is > 0 && d.UsedBytes is not null;
    }
    public string Name { get; }
    public string Detail { get; }
    public double UsedRatio { get; }
    public bool HasRatio { get; }
}

public sealed class FindingViewModel
{
    public FindingViewModel(Finding f)
    {
        Title = f.Title; Detail = f.Detail; Recommendation = f.Recommendation;
        SeverityText = f.Severity switch { FindingSeverity.Critical => "CRITIQUE", FindingSeverity.Warning => "ATTENTION", _ => "INFO" };
        IsProblem = f.Severity >= FindingSeverity.Warning;
    }
    public string Title { get; }
    public string Detail { get; }
    public string Recommendation { get; }
    public string SeverityText { get; }
    public bool IsProblem { get; }
}

public sealed class DashboardViewModel : PageViewModel
{
    private readonly PulsarContext _ctx;
    private string _cpuName = "Détection en cours…";
    private string _gpuName = "Détection en cours…";
    private string _ramText = "Détection en cours…";
    private string _boardText = "Détection en cours…";
    private string _osText = "Détection en cours…";
    private string? _detectionError;
    private string _statusText = "Aucune analyse effectuée. Cliquez sur « ANALYSER MON PC ».";
    private string _checksText = "";
    private bool _isAnalyzing;

    public DashboardViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        CpuLoad = MetricViewModel.CpuLoad();
        CpuTemp = MetricViewModel.CpuTemp();
        GpuLoad = MetricViewModel.GpuLoad();
        GpuTemp = MetricViewModel.GpuTemp();
        Ram = MetricViewModel.Ram();
        Metrics = new[] { CpuLoad, CpuTemp, GpuLoad, GpuTemp, Ram };

        AnalyzeCommand = new RelayCommand(_ => RunAnalysis(), _ => !_isAnalyzing);
        RefreshCommand = new RelayCommand(_ => _ = DetectAsync(force: true));

        ctx.Monitoring.Updated += OnSensors;
        _ = DetectAsync(force: false);
    }

    public MetricViewModel CpuLoad { get; }
    public MetricViewModel CpuTemp { get; }
    public MetricViewModel GpuLoad { get; }
    public MetricViewModel GpuTemp { get; }
    public MetricViewModel Ram { get; }
    private IReadOnlyList<MetricViewModel> Metrics { get; }

    public ObservableCollection<DiskRowViewModel> Disks { get; } = new();
    public ObservableCollection<FindingViewModel> Findings { get; } = new();

    public string CpuName { get => _cpuName; private set => Set(ref _cpuName, value); }
    public string GpuName { get => _gpuName; private set => Set(ref _gpuName, value); }
    public string RamText { get => _ramText; private set => Set(ref _ramText, value); }
    public string BoardText { get => _boardText; private set => Set(ref _boardText, value); }
    public string OsText { get => _osText; private set => Set(ref _osText, value); }
    public string? DetectionError { get => _detectionError; private set { Set(ref _detectionError, value); } }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string ChecksText { get => _checksText; private set => Set(ref _checksText, value); }

    /// <summary>FPS : alimenté par le Gaming Center (PresentMon). Aucune valeur n'est affichée hors session de jeu.</summary>
    public string FpsText => "Aucune session de jeu détectée";

    /// <summary>Texte court du pourcentage de RAM pour la jauge (le détail Go figure dans la carte Mémoire).</summary>
    public string RamPercentText => double.IsFinite(Ram.Number) ? $"{Ram.Number:0} %" : SensorValue.UnavailableText;

    public ICommand AnalyzeCommand { get; }
    public ICommand RefreshCommand { get; }

    private void OnSensors(SensorSnapshot s)
    {
        if (!IsActive) return;
        foreach (var m in Metrics) m.Update(_ctx.Monitoring, s, TimeSpan.FromMinutes(1));
        OnPropertyChanged(nameof(RamPercentText));
    }

    protected override void OnActiveChanged()
    {
        if (IsActive && _ctx.Monitoring.Latest is { } s) OnSensors(s);
    }

    private async Task DetectAsync(bool force)
    {
        try
        {
            var p = await _ctx.DetectAsync(force);
            Apply(p);
            DetectionError = null;

            // Premier lancement : analyse automatique, une seule fois, après une première mesure.
            if (!_ctx.Settings.Current.FirstRunCompleted)
            {
                _ctx.Settings.Current.FirstRunCompleted = true;
                _ctx.Settings.Save();
                await Task.Delay(2500);
                RunAnalysis();
            }
        }
        catch (Exception ex)
        {
            App.Log("Détection matérielle : " + ex);
            DetectionError = "La détection matérielle a échoué : " + ex.Message;
        }
    }

    private void Apply(PcProfile p)
    {
        var na = SensorValue.UnavailableText;
        CpuName = p.Cpu.Model is null ? na :
            $"{p.Cpu.Model}" + (p.Cpu.Cores is { } c && p.Cpu.Threads is { } t ? $" — {c} cœurs / {t} threads" : "") +
            (p.Cpu.MaxFrequencyMhz is { } f ? $" — {f / 1000.0:0.0#} GHz max" : "");
        GpuName = p.Gpus.Count == 0 ? na : string.Join("\n", p.Gpus.Select(g =>
            $"{g.Model ?? na}" + (g.VramTotalBytes is { } v ? $" — {ByteFormat.Format(v)} VRAM" : "") +
            (g.DriverVersion is { } d ? $" — pilote {d}" : "")));
        RamText = p.Ram.TotalBytes is null ? na :
            $"{ByteFormat.Format(p.Ram.TotalBytes)}" +
            (p.Ram.FrequencyMhz is { } mhz ? $" à {mhz:0} MHz" : "") +
            (p.Ram.ModuleCount is { } n ? $" — {n} barrette(s)" : "") +
            (p.Ram.ChannelConfiguration is { } ch ? $" — {ch}" : "");
        BoardText = p.Motherboard.Model is null ? na :
            $"{p.Motherboard.Manufacturer} {p.Motherboard.Model}" +
            (p.Motherboard.BiosVersion is { } b ? $" — BIOS {b}" : "") +
            (p.Motherboard.BiosDate is { } bd ? $" ({bd.ToString("d", CultureInfo.CurrentCulture)})" : "");
        OsText = $"{p.Os.Version ?? na} — {p.Os.Architecture}";

        Disks.Clear();
        foreach (var d in p.Disks) Disks.Add(new DiskRowViewModel(d));
    }

    private void RunAnalysis()
    {
        if (_ctx.Profile is not { } profile)
        {
            StatusText = "La détection du matériel n'est pas terminée : réessayez dans un instant.";
            return;
        }
        var report = PcAnalyzer.Analyze(profile, _ctx.Monitoring.Latest);
        Findings.Clear();
        foreach (var f in report.Findings.OrderByDescending(f => f.Severity)) Findings.Add(new FindingViewModel(f));

        StatusText = report.WarningCount == 0
            ? $"Aucun problème détecté parmi les {report.ChecksPerformed.Count} vérifications effectuées."
            : $"{report.WarningCount} point(s) à examiner (sur {report.ChecksPerformed.Count} vérifications).";
        ChecksText = "Vérifications effectuées : " + string.Join(" · ", report.ChecksPerformed) +
                     ". PULSAR n'affiche aucun score global : il serait arbitraire.";
    }
}
