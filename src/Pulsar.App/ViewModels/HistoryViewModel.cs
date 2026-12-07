using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Benchmarks;
using Pulsar.Core.Gaming;
using Pulsar.Core.Optimization;

namespace Pulsar.App.ViewModels;

public sealed class SessionRowViewModel : ViewModelBase
{
    private bool _selected;
    public SessionRowViewModel(GameSessionRecord r)
    {
        Record = r;
        var d = TimeSpan.FromSeconds(r.DurationSeconds);
        Title = $"{r.Game} · {r.StartedAt.LocalDateTime.ToString("g", CultureInfo.CurrentCulture)}";
        Summary = $"{r.AverageFps:0} FPS en moyenne · 1% low {r.OnePercentLowFps:0} · {(int)d.TotalMinutes} min" +
                  (r.MaxCpuTemp is { } c ? $" · CPU max {c:0} °C" : "") + (r.MaxGpuTemp is { } g ? $" · GPU max {g:0} °C" : "");
    }
    public GameSessionRecord Record { get; }
    public string Title { get; }
    public string Summary { get; }
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
}

public sealed class HistoryViewModel : PageViewModel
{
    private readonly PulsarContext _ctx;
    private IReadOnlyList<GameSessionRecord> _all = Array.Empty<GameSessionRecord>();
    private IReadOnlyList<BenchmarkResult> _bench = Array.Empty<BenchmarkResult>();
    private ChoiceGroup _periodChoice;
    private SessionRowViewModel? _selected;
    private string _status = "", _report = "Sélectionnez une session pour voir son rapport.", _dailyTitle = "", _benchTitle = "", _timelineTitle = "";
    private IReadOnlyList<double?>? _dailyValues, _benchValues, _timelineValues;
    private bool _loading;

    public HistoryViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        _periodChoice = new ChoiceGroup(new (string, object)[]
            { ("7 jours", HistoryPeriod.Days7), ("30 jours", HistoryPeriod.Days30), ("90 jours", HistoryPeriod.Days90), ("Tout", HistoryPeriod.All) }, HistoryPeriod.Days30);
        _periodChoice.Changed += _ => Rebuild();
        SelectCommand = new RelayCommand(p => Select(p as SessionRowViewModel));
        ExportCsvCommand = new RelayCommand(_ => ExportCsv(), _ => Sessions.Count > 0);
        ExportReportCommand = new RelayCommand(_ => ExportReport(), _ => _selected is not null);
        ExportAllCommand = new RelayCommand(_ => ExportAll(), _ => !_loading);
        DeleteSessionCommand = new RelayCommand(_ => DeleteSession(), _ => _selected is not null);
        ClearCommand = new RelayCommand(_ => Clear(), _ => !_loading);
        RefreshCommand = new RelayCommand(_ => _ = LoadAsync(), _ => !_loading);
    }

    public ChoiceGroup PeriodChoice => _periodChoice;
    public ObservableCollection<SessionRowViewModel> Sessions { get; } = new();
    public ObservableCollection<string> GameRows { get; } = new();
    public ObservableCollection<string> BenchRows { get; } = new();
    public ObservableCollection<string> CompareRows { get; } = new();
    public ObservableCollection<string> OptimizationRows { get; } = new();

    public ICommand SelectCommand { get; }
    public ICommand ExportCsvCommand { get; }
    public ICommand ExportReportCommand { get; }
    public ICommand ExportAllCommand { get; }
    public ICommand DeleteSessionCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand RefreshCommand { get; }

    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Report { get => _report; private set => Set(ref _report, value); }
    public string DailyTitle { get => _dailyTitle; private set => Set(ref _dailyTitle, value); }
    public string BenchTitle { get => _benchTitle; private set => Set(ref _benchTitle, value); }
    public string TimelineTitle { get => _timelineTitle; private set => Set(ref _timelineTitle, value); }
    public IReadOnlyList<double?>? DailyValues { get => _dailyValues; private set => Set(ref _dailyValues, value); }
    public IReadOnlyList<double?>? BenchValues { get => _benchValues; private set => Set(ref _benchValues, value); }
    public IReadOnlyList<double?>? TimelineValues { get => _timelineValues; private set => Set(ref _timelineValues, value); }
    public bool HasSelection => _selected is not null;

    protected override void OnActiveChanged()
    {
        if (IsActive) _ = LoadAsync();
    }

    private IReadOnlyList<JournalEntry> _journal = Array.Empty<JournalEntry>();

    private async Task LoadAsync()
    {
        _loading = true; CommandManager.InvalidateRequerySuggested();
        try
        {
            var (sessions, bench) = await Task.Run(() =>
            {
                try
                {
                    var st = new SqliteBenchmarkStore(SqliteBenchmarkStore.DefaultPath());
                    return (st.ListSessions(5000), st.List());
                }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
                {
                    App.Log("Historique : " + ex.Message);
                    return (Array.Empty<GameSessionRecord>() as IReadOnlyList<GameSessionRecord>, Array.Empty<BenchmarkResult>() as IReadOnlyList<BenchmarkResult>);
                }
            });
            _all = sessions; _bench = bench;
            try { _journal = (await _ctx.Journal.ReadAllAsync()).Where(e => e.Status == OperationStatus.Applied).OrderByDescending(e => e.Timestamp).ToList(); }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) { App.Log("Journal : " + ex.Message); _journal = Array.Empty<JournalEntry>(); }
            Rebuild();
        }
        finally { _loading = false; CommandManager.InvalidateRequerySuggested(); }
    }

    private HistoryPeriod Period => _periodChoice.SelectedValue is HistoryPeriod p ? p : HistoryPeriod.Days30;

    private void Rebuild()
    {
        var keep = _selected?.Record.Id;
        var sessions = HistoryAnalytics.Filter(_all, Period, DateTimeOffset.Now);
        Sessions.Clear();
        foreach (var s in sessions.OrderByDescending(s => s.StartedAt)) Sessions.Add(new SessionRowViewModel(s));
        _selected = null; OnPropertyChanged(nameof(HasSelection));
        Select(Sessions.FirstOrDefault(s => s.Record.Id == keep));

        GameRows.Clear();
        foreach (var g in HistoryAnalytics.PerGame(sessions))
            GameRows.Add($"{g.Game} · {g.Sessions} session(s) · {g.TotalHours:0.0} h · {g.AverageFps:0} FPS en moyenne · pire 1% low {g.WorstOnePercentLow:0}" +
                         (g.MaxCpuTemp is { } c ? $" · CPU max {c:0} °C" : "") + (g.MaxGpuTemp is { } t ? $" · GPU max {t:0} °C" : ""));
        if (GameRows.Count == 0) GameRows.Add("Aucune session sur cette période : mesurez un jeu pour alimenter l'historique.");

        var daily = HistoryAnalytics.DailyAverageFps(sessions);
        DailyValues = daily.Count >= 2 ? daily.Select(d => (double?)d.Fps).ToList() : null;
        DailyTitle = daily.Count == 0 ? "Aucune donnée sur la période"
            : daily.Count == 1 ? $"FPS moyen le {daily[0].Day:d} : {daily[0].Fps:0} (il faut au moins 2 jours pour tracer une courbe)"
            : $"FPS moyen par jour — {daily.Count} jour(s), de {daily.Min(d => d.Fps):0} à {daily.Max(d => d.Fps):0}";

        var from = Period switch { HistoryPeriod.Days7 => 7, HistoryPeriod.Days30 => 30, HistoryPeriod.Days90 => 90, _ => int.MaxValue };
        var bench = _bench.Where(b => from == int.MaxValue || (DateTimeOffset.UtcNow - b.Timestamp).TotalDays <= from).ToList();
        BenchRows.Clear();
        foreach (var b in bench.OrderByDescending(b => b.Timestamp).Take(30))
            BenchRows.Add($"{b.Timestamp.LocalDateTime.ToString("g", CultureInfo.CurrentCulture)} · {b.Name} · {b.Score:0.##} {b.Unit}" + (string.IsNullOrWhiteSpace(b.Label) ? "" : " · " + b.Label));
        if (BenchRows.Count == 0) BenchRows.Add("Aucun benchmark sur cette période.");
        var totals = bench.Where(b => b.Name == "SCORE TOTAL").OrderBy(b => b.Timestamp).Select(b => (double?)b.Score).ToList();
        BenchValues = totals.Count >= 2 ? totals : null;
        BenchTitle = totals.Count == 0 ? "Aucun score total enregistré (il faut un passage complet « TOUT TESTER »)"
            : $"Score total — {totals.Count} passage(s), dernier : {totals[^1]:N0} points" + (totals.Count < 2 ? " (il faut au moins 2 passages pour tracer une courbe)" : "");

        CompareRows.Clear();
        foreach (var p in BeforeAfter.Pairs(bench))
        {
            var sign = p.Comparison.DeltaPercent >= 0 ? "+" : "";
            CompareRows.Add($"{p.After.Name} : {p.Before.Score:0.##} → {p.After.Score:0.##} {p.After.Unit} ({sign}{p.Comparison.DeltaPercent:0.0} %)" +
                            (Math.Abs(p.Comparison.DeltaPercent) < 3 ? " — dans le bruit de mesure" : "") +
                            (p.Comparison.Warning is null ? "" : " — conditions différentes, comparaison peu fiable"));
        }
        if (CompareRows.Count == 0) CompareRows.Add("Aucune paire avant/après : lancez un test avec l'étiquette « Avant optimisation », optimisez, puis relancez avec « Après optimisation ».");

        OptimizationRows.Clear();
        foreach (var e in _journal.Where(e => from == int.MaxValue || (DateTimeOffset.UtcNow - e.Timestamp).TotalDays <= from).Take(40))
            OptimizationRows.Add($"{e.Timestamp.LocalDateTime.ToString("g", CultureInfo.CurrentCulture)} · {e.Title}");
        if (OptimizationRows.Count == 0) OptimizationRows.Add("Aucune optimisation appliquée sur cette période.");

        Status = $"{sessions.Count} session(s) et {bench.Count} résultat(s) de benchmark sur la période.";
    }

    private void Select(SessionRowViewModel? row)
    {
        if (_selected is not null) _selected.IsSelected = false;
        _selected = row;
        if (row is not null) row.IsSelected = true;
        OnPropertyChanged(nameof(HasSelection));
        if (row is null) { Report = "Sélectionnez une session pour voir son rapport."; TimelineValues = null; TimelineTitle = ""; return; }
        var rec = row.Record;
        Report = HistoryAnalytics.SessionReport(rec, null);
        TimelineValues = null; TimelineTitle = "Chargement de la courbe…";
        Task.Run(() =>
        {
            try { return new SqliteBenchmarkStore(SqliteBenchmarkStore.DefaultPath()).GetTimeline(rec.Id); }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException) { return null; }
        }).ContinueWith(t => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_selected?.Record.Id != rec.Id) return; // une autre session a été choisie entre-temps
            var tl = t.Result;
            Report = HistoryAnalytics.SessionReport(rec, tl);
            if (tl is { Length: >= 2 }) { TimelineValues = tl.Select(v => (double?)v).ToList(); TimelineTitle = $"Évolution des FPS pendant la partie — de {tl.Min():0} à {tl.Max():0} FPS"; }
            else { TimelineValues = null; TimelineTitle = "Courbe non enregistrée pour cette session (aucune donnée inventée)."; }
        })));
    }

    // ---- Export et suppression ----
    private static string? PickSave(string title, string fileName, string filter)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = title, FileName = fileName, Filter = filter };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    private void Write(string path, string content, string what)
    {
        try { File.WriteAllText(path, content, new UTF8Encoding(true)); Status = $"{what} exporté : {path}"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Export : " + ex.Message); Status = "Export impossible : " + ex.Message; }
    }

    private void ExportCsv()
    {
        var path = PickSave("Exporter les sessions (CSV)", $"pulsar-sessions-{DateTime.Now:yyyyMMdd}.csv", "CSV (*.csv)|*.csv");
        if (path is not null) Write(path, HistoryAnalytics.ToCsv(Sessions.Select(s => s.Record).OrderBy(s => s.StartedAt)), "CSV");
    }

    private void ExportReport()
    {
        if (_selected is null) return;
        var path = PickSave("Exporter le rapport de session", $"pulsar-rapport-{_selected.Record.Game}-{_selected.Record.StartedAt:yyyyMMdd-HHmm}.txt".Replace(' ', '-'), "Texte (*.txt)|*.txt");
        if (path is not null) Write(path, Report, "Rapport");
    }

    private void ExportAll()
    {
        var path = PickSave("Exporter tout l'historique", $"pulsar-historique-{DateTime.Now:yyyyMMdd}.md", "Markdown (*.md)|*.md");
        if (path is null) return;
        var sb = new StringBuilder("# Historique PULSAR\n\n");
        sb.AppendLine($"Période : {Period} · généré le {DateTime.Now:g}\n");
        sb.AppendLine("## Jeux\n"); foreach (var r in GameRows) sb.AppendLine("- " + r);
        sb.AppendLine("\n## Sessions\n"); foreach (var s in Sessions) sb.AppendLine($"- {s.Title} — {s.Summary}");
        sb.AppendLine("\n## Benchmarks\n"); foreach (var r in BenchRows) sb.AppendLine("- " + r);
        sb.AppendLine("\n## Comparaisons avant/après\n"); foreach (var r in CompareRows) sb.AppendLine("- " + r);
        sb.AppendLine("\n## Optimisations appliquées\n"); foreach (var r in OptimizationRows) sb.AppendLine("- " + r);
        Write(path, sb.ToString(), "Historique");
    }

    private void DeleteSession()
    {
        if (_selected is not { } row) return;
        if (!_ctx.Confirm("Supprimer la session", $"Supprimer la session « {row.Title} » ?\n(Seule cette entrée de l'historique est supprimée.)")) return;
        var id = row.Record.Id;
        Task.Run(() =>
        {
            try { new SqliteBenchmarkStore(SqliteBenchmarkStore.DefaultPath()).DeleteSession(id); }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException) { App.Log("Suppression : " + ex.Message); }
        }).ContinueWith(_ => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => _ = LoadAsync())));
    }

    private void Clear()
    {
        if (!_ctx.Confirm("Supprimer l'historique",
                "Supprimer toutes les sessions de jeu et tous les résultats de benchmark ?\n\nLe journal des optimisations n'est PAS supprimé : il sert à restaurer vos réglages (Security & Recovery).")) return;
        Task.Run(() =>
        {
            try
            {
                var st = new SqliteBenchmarkStore(SqliteBenchmarkStore.DefaultPath());
                st.ClearSessions();
                st.Clear();
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException) { App.Log("Vidage de l'historique : " + ex.Message); }
        }).ContinueWith(_ => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => _ = LoadAsync())));
    }
}
