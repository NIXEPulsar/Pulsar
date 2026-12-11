using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Benchmarks;

namespace Pulsar.App.ViewModels;

public sealed class HistoryItemViewModel : ViewModelBase
{
    private bool _isBefore, _isAfter;
    public HistoryItemViewModel(BenchmarkResult r)
    {
        Result = r;
        Title = r.Name + (string.IsNullOrWhiteSpace(r.Label) ? "" : " · " + r.Label);
        ScoreText = string.Create(CultureInfo.CurrentCulture, $"{r.Score:0.##} {r.Unit}");
        DateText = r.Timestamp.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        ConditionsText = r.Conditions;
    }
    public BenchmarkResult Result { get; }
    public string Title { get; }
    public string ScoreText { get; }
    public string DateText { get; }
    public string ConditionsText { get; }
    public bool IsBefore { get => _isBefore; set => Set(ref _isBefore, value); }
    public bool IsAfter { get => _isAfter; set => Set(ref _isAfter, value); }
}

public sealed class PerformanceTestViewModel : PageViewModel
{

    private readonly PulsarContext _ctx;
    private IBenchmarkStore? _store;
    private CancellationTokenSource? _cts;
    private bool _busy;
    private string _status = "";
    private string _label = "";
    private string _comparison = "Choisissez un résultat « AVANT » et un résultat « APRÈS » du même test dans l'historique.";
    private HistoryItemViewModel? _before, _after;
    private string _chartTitle = "Aucun historique";
    private IReadOnlyList<double?>? _chartValues;
    private ChoiceGroup _chartChoice = new(Array.Empty<(string, object)>(), null);

    public PerformanceTestViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        RunAllCommand = new RelayCommand(_ => _ = RunAsync(BenchmarkOptions.All), _ => !_busy);
        RunGpuCommand = new RelayCommand(_ => _ = RunAsync(new BenchmarkOptions(false, true, false, false)), _ => !_busy);
        RunCpuCommand = new RelayCommand(_ => _ = RunAsync(new BenchmarkOptions(true, false, false, false)), _ => !_busy);
        RunRamCommand = new RelayCommand(_ => _ = RunAsync(new BenchmarkOptions(false, false, true, false)), _ => !_busy);
        RunStorageCommand = new RelayCommand(_ => _ = RunAsync(new BenchmarkOptions(false, false, false, true)), _ => !_busy);
        CancelCommand = new RelayCommand(_ => _cts?.Cancel(), _ => _busy);
        UpgradeCommand = new RelayCommand(_ => _ctx.NavigateTo?.Invoke(PulsarContext.StoreTitle));
        SetBeforeCommand = new RelayCommand(p => { if (_ctx.License.IsPremium) Mark(p as HistoryItemViewModel, true); });
        SetAfterCommand = new RelayCommand(p => { if (_ctx.License.IsPremium) Mark(p as HistoryItemViewModel, false); });
        DeleteCommand = new RelayCommand(p => Delete(p as HistoryItemViewModel));
        ClearHistoryCommand = new RelayCommand(_ => ClearHistory(), _ => _store is not null && History.Count > 0);
        LabelBeforeCommand = new RelayCommand(_ => Label = "Avant optimisation");
        LabelAfterCommand = new RelayCommand(_ => Label = "Après optimisation");

        _ctx.License.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => OnPropertyChanged(nameof(IsDemo))));
        _ = InitStoreAsync();
    }

    private async Task InitStoreAsync()
    {
        try
        {
            var days = _ctx.Settings.Current.HistoryRetentionDays;
            _store = await Task.Run(() =>
            {
                var st = new SqliteBenchmarkStore(SqliteBenchmarkStore.DefaultPath());
                st.Purge(TimeSpan.FromDays(days), DateTimeOffset.UtcNow);
                return st;
            });
        }
        catch (Exception ex)
        {
            App.Log("Historique SQLite indisponible : " + ex);
            Status = "Historique indisponible (" + ex.Message + ") : les résultats ne seront pas conservés.";
        }
        Reload();
    }

    public ObservableCollection<BenchmarkResult> Current { get; } = new();
    public ObservableCollection<HistoryItemViewModel> History { get; } = new();

    public ICommand RunAllCommand { get; }
    public ICommand RunCpuCommand { get; }
    public ICommand RunGpuCommand { get; }
    public ICommand RunRamCommand { get; }
    public ICommand RunStorageCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand SetBeforeCommand { get; }
    public ICommand SetAfterCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand ClearHistoryCommand { get; }
    public ICommand LabelBeforeCommand { get; }
    public ICommand LabelAfterCommand { get; }

    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Label { get => _label; set => Set(ref _label, value); }
    public string Comparison { get => _comparison; private set => Set(ref _comparison, value); }
    public string ChartTitle { get => _chartTitle; private set => Set(ref _chartTitle, value); }
    public IReadOnlyList<double?>? ChartValues { get => _chartValues; private set => Set(ref _chartValues, value); }
    public ChoiceGroup ChartChoice { get => _chartChoice; private set => Set(ref _chartChoice, value); }

    public string GpuNote => "Test GPU : 3 scènes de calcul graphique (compute shader Direct3D 11) chronométrées image par image sur votre carte. Un adaptateur logiciel n'est jamais noté comme un GPU. Pour les FPS d'un vrai jeu, utilisez le Gaming.";
    public string AdviceNote => "Pour une comparaison avant/après fiable : fermez les autres programmes, branchez le secteur sur un portable, gardez le même plan d'alimentation, et lancez chaque test plusieurs fois. Un écart de quelques pour cent est du bruit de mesure.";

    // ---- Exécution ----
    private string Conditions()
    {
        var p = _ctx.Profile;
        var plan = PowerPlans.List().FirstOrDefault(x => x.IsActive)?.Name ?? "plan inconnu";
        var power = SystemParameters.PowerLineStatus == PowerLineStatus.Offline ? "sur batterie" : "secteur/desktop";
        return $"{p?.Cpu.Model ?? "CPU inconnu"} · {Environment.ProcessorCount} threads · plan : {plan} · {power} · droits admin : {(RestorePointService.IsAdministrator() ? "oui" : "non")}";
    }

    public sealed record StepRow(string Name, string Detail, string Sensors);

    public ObservableCollection<StepRow> Steps { get; } = new();
    private double _progress; private string _stepText = "", _stepInfo = "";
    private string _totalText = "N/A", _totalNote = "Aucun benchmark effectué.", _cpuText = "N/A", _gpuText = "N/A", _ramText = "N/A", _storageText = "N/A", _thermalNote = "";
    private bool _hasReport;
    public double Progress { get => _progress; private set => Set(ref _progress, value); }
    public string StepText { get => _stepText; private set => Set(ref _stepText, value); }
    public string StepInfo { get => _stepInfo; private set => Set(ref _stepInfo, value); }
    public string TotalText { get => _totalText; private set => Set(ref _totalText, value); }
    public string TotalNote { get => _totalNote; private set => Set(ref _totalNote, value); }
    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    public string GpuText { get => _gpuText; private set => Set(ref _gpuText, value); }
    public string RamText { get => _ramText; private set => Set(ref _ramText, value); }
    public string StorageText { get => _storageText; private set => Set(ref _storageText, value); }
    public string ThermalNote { get => _thermalNote; private set => Set(ref _thermalNote, value); }
    public bool HasReport { get => _hasReport; private set => Set(ref _hasReport, value); }
    public string FormulaNote => "Points PULSAR v1 : 5000 points = la référence arbitraire de PULSAR pour chaque test (voir docs/BENCHMARK.md). " +
        "Les points servent à comparer ce PC à lui-même ; ils ne le classent pas par rapport à d'autres PC.";

    private readonly List<CounterAnimator> _counters = new();
    private void Count(double? target, Action<string> set)
    {
        if (target is not { } t) { set("N/A"); return; }
        var a = new CounterAnimator();
        _counters.Add(a);
        a.Run(0, t, v => set(Pts(Math.Round(v))));
    }

    private static string Pts(double? p) => p is { } v ? string.Create(CultureInfo.CurrentCulture, $"{v:N0}") : "N/A";
    private static string Temp(double? t) => t is { } v ? $"{v:0} °C" : "N/A";

    public ICommand UpgradeCommand { get; }
    public bool IsDemo => !_ctx.License.IsPremium;

    /// <summary>Démo : un seul test (CPU) avec son score ; les autres tests, la comparaison avant/après et l'enregistrement demandent Premium.</summary>
    private bool DemoAllows(BenchmarkOptions o)
    {
        if (_ctx.License.IsPremium) return true;
        if (o.Cpu && !o.Gpu && !o.Ram && !o.Storage) return true;
        Status = "En version démo, un seul test est disponible : le test CPU. Les tests GPU, mémoire, stockage, la comparaison avant/après et l'historique demandent PULSAR Premium.";
        return false;
    }

    private async Task RunAsync(BenchmarkOptions options)
    {
        if (!DemoAllows(options)) return;
        IsBusy = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Current.Clear(); Steps.Clear(); HasReport = false; Progress = 0;
        try
        {
            if (_ctx.Profile is null) await _ctx.DetectAsync(); // pour décrire la machine dans les conditions
            var cond = Conditions();
            var label = string.IsNullOrWhiteSpace(Label) ? null : Label.Trim();
            Status = "Benchmark en cours… ne touchez à rien (quelques dizaines de secondes).";
            var runner = new BenchmarkRunner(() => _ctx.Monitoring.Latest);
            var progress = new Progress<BenchmarkProgress>(p =>
            {
                Progress = p.Fraction; StepText = $"Étape {Math.Min(p.Step, p.Total)}/{p.Total} — {p.Name}"; StepInfo = p.Info;
            });
            var report = await runner.RunAsync(options, cond, progress, ct);
            if (SystemParameters.PowerLineStatus == PowerLineStatus.Offline) report.Notes.Add("Sur batterie : les scores seront plus bas que sur secteur.");
            Show(report);
            if (_ctx.License.IsPremium) Save(report, label);
            Status = $"Benchmark terminé : {report.Steps.Count} étape(s)." + (_ctx.License.IsPremium ? "" : " Version démo : ce résultat n'est pas enregistré (Premium : historique et comparaison avant/après).") + (report.Notes.Count > 0 ? " " + string.Join(" ", report.Notes) : "");
        }
        catch (OperationCanceledException) { Status = "Test annulé : aucun résultat partiel n'est enregistré pour le test interrompu."; }
        catch (Exception ex)
        {
            App.Log("Benchmark : " + ex);
            Status = "Erreur pendant le test : " + ex.Message;
        }
        finally
        {
            _cts?.Dispose(); _cts = null;
            IsBusy = false;
            StepText = ""; StepInfo = "";
            Reload();
        }
    }

    private void Show(BenchmarkReport r)
    {
        _counters.Clear();
        foreach (var s in r.Steps)
        {
            var sn = s.Sensors;
            var sensors = sn.Samples == 0 ? "capteurs : N/A"
                : $"CPU {Temp(sn.CpuTempMax)} max · GPU {Temp(sn.GpuTempMax)} max" +
                  (sn.GpuLoadAvg is { } gl ? $" · charge GPU {gl:0} %" : "") + (sn.GpuClockAvgMHz is { } gc ? $" · {gc:0} MHz" : "");
            Steps.Add(new StepRow(s.Name, s.Detail, sensors));
        }
        var total = r.Total;
        // Les compteurs montent jusqu'aux points réellement calculés ; la valeur finale est exactement le résultat.
        Count(total.Points, v => TotalText = v);
        Count(r.CpuPoints, v => CpuText = v); Count(r.GpuPoints, v => GpuText = v);
        Count(r.RamPoints, v => RamText = v); Count(r.StoragePoints, v => StorageText = v);
        TotalNote = total.Points is null ? "Aucun composant mesuré." : (total.Partial ? "Score partiel : au moins un composant n'a pas pu être mesuré. " : "") + total.Formula;
        var gpu = r.GpuName is null ? "GPU : N/A" : $"GPU : {r.GpuName}" + (r.GpuVramBytes > 0 ? $" ({r.GpuVramBytes / 1073741824.0:0.#} Go)" : "");
        var hot = (r.MaxCpuTemp ?? 0) >= 90 || (r.MaxGpuTemp ?? 0) >= 85;
        ThermalNote = $"{gpu} · Température max pendant le test : CPU {Temp(r.MaxCpuTemp)}, GPU {Temp(r.MaxGpuTemp)}" +
            (hot ? " — ATTENTION : température élevée, vérifiez le refroidissement (le score a pu être limité par la chauffe)." : ".");
        HasReport = true;
    }

    private void Save(BenchmarkReport r, string? label)
    {
        var cond = r.Conditions;
        void Add(BenchmarkKind k, string name, double? v, string unit, string param)
        {
            if (v is not { } val || !double.IsFinite(val)) return;
            var res = new BenchmarkResult(Guid.NewGuid(), DateTimeOffset.UtcNow, k, name, Math.Round(val, 2), unit, cond + " · " + param, label);
            Current.Add(res);
            try { _store?.Add(res); } catch (Exception ex) { App.Log("Historique : " + ex.Message); }
        }
        Add(BenchmarkKind.Cpu, "CPU – 1 thread", r.CpuSingleMops, "Mops/s", "charge 4 s");
        Add(BenchmarkKind.Cpu, $"CPU – {Environment.ProcessorCount} threads", r.CpuMultiMops, "Mops/s", "charge 4 s");
        foreach (var g in r.GpuScenes) Add(BenchmarkKind.Gpu, g.Scene.Name, g.MedianFps, "FPS", $"{g.Scene.Width}×{g.Scene.Height}, {g.Scene.Iterations} it., GPU {r.GpuName}");
        Add(BenchmarkKind.Ram, "Mémoire – copie", r.RamCopyGBps, "Go/s", "256 Mo × 7 passes");
        Add(BenchmarkKind.Ram, "Mémoire – lecture", r.RamReadGBps, "Go/s", "256 Mo × 7 passes");
        Add(BenchmarkKind.Ram, "Mémoire – écriture", r.RamWriteGBps, "Go/s", "256 Mo × 7 passes");
        Add(BenchmarkKind.Ram, "Mémoire – latence", r.RamLatencyNs, "ns", "128 Mo");
        Add(BenchmarkKind.Storage, "Stockage – écriture", r.SeqWriteMBps, "Mo/s", "256 Mo séquentiel");
        Add(BenchmarkKind.Storage, "Stockage – lecture", r.SeqReadMBps, "Mo/s", "256 Mo séquentiel");
        Add(BenchmarkKind.Storage, "Stockage – 4 Ko lecture", r.RandReadIops, "IOPS", "4 Ko aléatoire, profondeur 1");
        Add(BenchmarkKind.Storage, "Stockage – 4 Ko écriture", r.RandWriteIops, "IOPS", "4 Ko aléatoire, profondeur 1");
        Add(BenchmarkKind.Cpu, "SCORE CPU", r.CpuPoints, "points", "échelle PULSAR v1");
        Add(BenchmarkKind.Gpu, "SCORE GPU", r.GpuPoints, "points", "échelle PULSAR v1");
        Add(BenchmarkKind.Ram, "SCORE RAM", r.RamPoints, "points", "échelle PULSAR v1");
        Add(BenchmarkKind.Storage, "SCORE STOCKAGE", r.StoragePoints, "points", "échelle PULSAR v1");
        var t = r.Total;
        if (t.Points is { } tp && !t.Partial)
            try
            {
                _store?.Add(new BenchmarkResult(Guid.NewGuid(), DateTimeOffset.UtcNow, BenchmarkKind.Cpu, "SCORE TOTAL", tp, "points", cond + " · échelle PULSAR v1", label));
            }
            catch (Exception ex) { App.Log("Historique : " + ex.Message); }
    }

    // ---- Historique ----
    private void PurgeAndReload()
    {
        try { _store?.Purge(TimeSpan.FromDays(_ctx.Settings.Current.HistoryRetentionDays), DateTimeOffset.UtcNow); }
        catch (Exception ex) { App.Log("Purge de l'historique : " + ex.Message); }
        Reload();
    }

    private void Reload()
    {
        var beforeId = _before?.Result.Id; var afterId = _after?.Result.Id;
        History.Clear();
        _before = _after = null;
        try
        {
            foreach (var r in _store?.List() ?? Array.Empty<BenchmarkResult>())
            {
                var item = new HistoryItemViewModel(r);
                if (r.Id == beforeId) { item.IsBefore = true; _before = item; }
                if (r.Id == afterId) { item.IsAfter = true; _after = item; }
                History.Add(item);
            }
        }
        catch (Exception ex) { App.Log("Lecture de l'historique : " + ex.Message); }
        UpdateComparison();
        RebuildChart();
        CommandManager.InvalidateRequerySuggested();
    }

    private void Mark(HistoryItemViewModel? item, bool before)
    {
        if (item is null) return;
        if (before) { if (_before is not null) _before.IsBefore = false; _before = item; item.IsBefore = true; }
        else { if (_after is not null) _after.IsAfter = false; _after = item; item.IsAfter = true; }
        UpdateComparison();
    }

    private void UpdateComparison()
    {
        if (_before is null || _after is null) { Comparison = "Choisissez un résultat « AVANT » et un résultat « APRÈS » du même test dans l'historique."; return; }
        try
        {
            var c = BenchmarkComparer.Compare(_before.Result, _after.Result);
            var sign = c.DeltaPercent >= 0 ? "+" : "";
            var verdict = Math.Abs(c.DeltaPercent) < 3 ? "écart dans le bruit de mesure : pas de différence démontrée"
                : c.DeltaPercent > 0 ? "amélioration mesurée" : "baisse mesurée";
            Comparison = string.Create(CultureInfo.CurrentCulture,
                $"{_after.Result.Name} : {sign}{c.DeltaPercent:0.0} % ({_before.ScoreText} → {_after.ScoreText}) — {verdict}.") +
                (c.Warning is null ? " Mêmes conditions de test." : " ATTENTION : " + c.Warning);
        }
        catch (ArgumentException ex) { Comparison = "Comparaison impossible : " + ex.Message; }
    }

    private void Delete(HistoryItemViewModel? item)
    {
        if (item is null || _store is null) return;
        try { _store.Delete(item.Result.Id); } catch (Exception ex) { App.Log("Suppression : " + ex.Message); }
        Reload();
    }

    private void ClearHistory()
    {
        if (_store is null || !_ctx.Confirm("Vider l'historique", "Supprimer tous les résultats de benchmark enregistrés ? (Cette action ne touche à aucun autre fichier.)")) return;
        try { _store.Clear(); } catch (Exception ex) { App.Log("Vidage historique : " + ex.Message); }
        Reload();
    }

    private void RebuildChart()
    {
        var names = History.Select(h => h.Result.Name).Distinct().OrderBy(n => n).ToList();
        var selected = _chartChoice.SelectedValue as string;
        if (selected is null || !names.Contains(selected)) selected = names.FirstOrDefault();
        var choice = new ChoiceGroup(names.Select(n => (n, (object)n)), selected);
        choice.Changed += v => ShowChart((string)v, false);
        ChartChoice = choice;
        ShowChart(selected, true);
    }

    private void ShowChart(string? name, bool rebuilt)
    {
        if (name is null) { ChartTitle = "Aucun historique"; ChartValues = null; return; }
        var series = History.Where(h => h.Result.Name == name).OrderBy(h => h.Result.Timestamp).TakeLast(30).Select(h => (double?)h.Result.Score).ToList();
        var unit = History.First(h => h.Result.Name == name).Result.Unit;
        ChartTitle = $"Évolution — {name} ({series.Count} mesure(s), {unit}) — dernier : {series[^1]:0.##}";
        ChartValues = series.Count >= 2 ? series : null;
        if (series.Count < 2) ChartTitle += " — il faut au moins 2 mesures pour tracer une courbe";
    }
}
