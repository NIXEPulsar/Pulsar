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
        ExportCommand = new RelayCommand(_ => ExportReport());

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

    private string _scoreText = "", _scoreLabel = "", _scoreDetail = "";
    private bool _hasScore;
    public string ScoreText { get => _scoreText; private set => Set(ref _scoreText, value); }
    public string ScoreLabel { get => _scoreLabel; private set => Set(ref _scoreLabel, value); }
    public string ScoreDetail { get => _scoreDetail; private set => Set(ref _scoreDetail, value); }
    public bool HasScore { get => _hasScore; private set { if (Set(ref _hasScore, value)) OnPropertyChanged(nameof(ScoreVisibility)); } }
    public System.Windows.Visibility ScoreVisibility => _hasScore ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    /// <summary>FPS : alimenté par le Gaming Center (PresentMon). Aucune valeur n'est affichée hors session de jeu.</summary>
    public string FpsText => "Aucune session de jeu détectée";

    /// <summary>Texte court du pourcentage de RAM pour la jauge (le détail Go figure dans la carte Mémoire).</summary>
    public string RamPercentText => double.IsFinite(Ram.Number) ? $"{Ram.Number:0} %" : SensorValue.UnavailableText;

    public ICommand AnalyzeCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ExportCommand { get; }

    /// <summary>Rapport HTML autonome (matériel, constats, derniers tests) à joindre à une demande d'aide ou à garder.</summary>
    private void ExportReport()
    {
        try
        {
            static string e(string? x) => System.Net.WebUtility.HtmlEncode(x ?? "");
            string T(string? x) => e(Pulsar.Core.Localization.Loc.T(x ?? ""));
            var sb = new System.Text.StringBuilder();
            sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>PULSAR</title><style>")
              .Append("body{font-family:Segoe UI,Arial,sans-serif;background:#0b0f14;color:#e8eef5;margin:32px;max-width:860px}")
              .Append("h1{color:#22d3ee}h2{border-bottom:1px solid #263241;padding-bottom:4px;margin-top:28px}")
              .Append("td,th{padding:4px 12px 4px 0;text-align:left;vertical-align:top}.w{color:#fbbf24}.c{color:#f87171}.m{color:#8b98a9}</style></head><body>");
            sb.Append("<h1>PULSAR — ").Append(T("Rapport du PC")).Append("</h1><p class=m>").Append(DateTimeOffset.Now.ToString("f", Pulsar.Core.Localization.Loc.Culture)).Append("</p>");
            sb.Append("<h2>").Append(T("Matériel détaillé")).Append("</h2><table>");
            void Row(string k, string v) => sb.Append("<tr><th>").Append(T(k)).Append("</th><td>").Append(T(v).Replace("\n", "<br>")).Append("</td></tr>");
            Row("Processeur", CpuName); Row("Carte graphique", GpuName); Row("Mémoire (RAM)", RamText);
            Row("Carte mère", BoardText); Row("Système", OsText);
            foreach (var d in Disks) Row("Disque physique", d.Name + " — " + d.Detail);
            sb.Append("</table>");
            sb.Append("<h2>").Append(T("Constats")).Append("</h2>");
            if (Findings.Count == 0) sb.Append("<p class=m>").Append(T(StatusText)).Append("</p>");
            foreach (var f in Findings)
                sb.Append("<p><b class=").Append(f.SeverityText == "CRITIQUE" ? "c" : f.IsProblem ? "w" : "m").Append(">").Append(T(f.SeverityText)).Append("</b> ")
                  .Append(T(f.Title)).Append("<br><span class=m>").Append(T(f.Detail)).Append(" ").Append(T(f.Recommendation)).Append("</span></p>");
            try
            {
                var results = new SqliteBenchmarkStore(SqliteBenchmarkStore.DefaultPath()).List().Take(15).ToList();
                sb.Append("<h2>").Append(T("Historique")).Append("</h2>");
                if (results.Count == 0) sb.Append("<p class=m>").Append(T("Aucun historique")).Append("</p>");
                else
                {
                    sb.Append("<table>");
                    foreach (var r in results)
                        sb.Append("<tr><td class=m>").Append(r.Timestamp.LocalDateTime.ToString("g", Pulsar.Core.Localization.Loc.Culture)).Append("</td><td>")
                          .Append(T(r.Name)).Append("</td><td>").Append(r.Score.ToString("0.##", Pulsar.Core.Localization.Loc.Culture)).Append(' ').Append(e(r.Unit))
                          .Append("</td><td class=m>").Append(e(r.Label ?? "")).Append("</td></tr>");
                    sb.Append("</table>");
                }
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException) { App.Log("Rapport : historique illisible : " + ex.Message); }
            sb.Append("<p class=m>").Append(T("Le score est indicatif : chaque retrait est affiché ci-dessus.")).Append("</p></body></html>");

            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PULSAR");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"rapport-{DateTime.Now:yyyyMMdd-HHmm}.html");
            File.WriteAllText(path, sb.ToString(), new System.Text.UTF8Encoding(false));
            StatusText = Pulsar.Core.Localization.Loc.F("Rapport enregistré : {0}", path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            App.Log("Export du rapport : " + ex.Message);
            StatusText = "Impossible d'exporter le rapport : " + ex.Message;
        }
    }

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

        var score = HealthScore.Compute(report);
        ScoreText = score.Score.ToString(Pulsar.Core.Localization.Loc.Culture);
        var T = Pulsar.Core.Localization.Loc.T;
        ScoreLabel = T(score.Label);
        ScoreDetail = (score.Deductions.Count == 0
                ? T("Aucun retrait : tous les points vérifiés sont bons.")
                : T("Calcul : 100 − ") + string.Join(" − ", score.Deductions.Select(d => $"{d.Points} ({T(d.Title)})"))) +
            (score.NotEvaluated > 0 ? " · " + Pulsar.Core.Localization.Loc.F("{0} vérification(s) non évaluable(s), sans retrait.", score.NotEvaluated) : "");
        HasScore = true;
        StatusText = score.Deductions.Count == 0
            ? $"Aucun problème détecté parmi les {report.ChecksPerformed.Count} vérifications effectuées."
            : $"{score.Deductions.Count} point(s) à examiner (sur {report.ChecksPerformed.Count} vérifications).";
        ChecksText = "Vérifications effectuées : " + string.Join(" · ", report.ChecksPerformed) +
                     ". Le score est indicatif : chaque retrait est affiché ci-dessus.";
    }
}
