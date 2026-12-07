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
    private const int StorageMegabytes = 256, RamMegabytes = 256;
    private static readonly TimeSpan CpuDuration = TimeSpan.FromSeconds(4);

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
        RunAllCommand = new RelayCommand(_ => _ = RunAsync(true, true, true), _ => !_busy);
        RunCpuCommand = new RelayCommand(_ => _ = RunAsync(true, false, false), _ => !_busy);
        RunRamCommand = new RelayCommand(_ => _ = RunAsync(false, true, false), _ => !_busy);
        RunStorageCommand = new RelayCommand(_ => _ = RunAsync(false, false, true), _ => !_busy);
        CancelCommand = new RelayCommand(_ => _cts?.Cancel(), _ => _busy);
        SetBeforeCommand = new RelayCommand(p => Mark(p as HistoryItemViewModel, true));
        SetAfterCommand = new RelayCommand(p => Mark(p as HistoryItemViewModel, false));
        DeleteCommand = new RelayCommand(p => Delete(p as HistoryItemViewModel));
        ClearHistoryCommand = new RelayCommand(_ => ClearHistory(), _ => _store is not null && History.Count > 0);
        LabelBeforeCommand = new RelayCommand(_ => Label = "Avant optimisation");
        LabelAfterCommand = new RelayCommand(_ => Label = "Après optimisation");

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

    public string GpuNote => "Test GPU : non implémenté. Mesurer honnêtement un GPU demande une charge 3D ou de calcul dédiée ; PULSAR n'affiche pas de score GPU inventé. Utilisez les FPS réels du Gaming Center.";
    public string AdviceNote => "Pour une comparaison avant/après fiable : fermez les autres programmes, branchez le secteur sur un portable, gardez le même plan d'alimentation, et lancez chaque test plusieurs fois. Un écart de quelques pour cent est du bruit de mesure.";

    // ---- Exécution ----
    private string Conditions()
    {
        var p = _ctx.Profile;
        var plan = PowerPlans.List().FirstOrDefault(x => x.IsActive)?.Name ?? "plan inconnu";
        var power = SystemParameters.PowerLineStatus == PowerLineStatus.Offline ? "sur batterie" : "secteur/desktop";
        return $"{p?.Cpu.Model ?? "CPU inconnu"} · {Environment.ProcessorCount} threads · plan : {plan} · {power} · droits admin : {(RestorePointService.IsAdministrator() ? "oui" : "non")}";
    }

    private async Task RunAsync(bool cpu, bool ram, bool storage)
    {
        IsBusy = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Current.Clear();
        var notes = new List<string>();
        try
        {
            if (_ctx.Profile is null) await _ctx.DetectAsync(); // pour décrire la machine dans les conditions
            var cond = Conditions();
            var label = string.IsNullOrWhiteSpace(Label) ? null : Label.Trim();
            if (SystemParameters.PowerLineStatus == PowerLineStatus.Offline)
                notes.Add("Sur batterie : les scores seront plus bas que sur secteur.");

            async Task Do(string name, BenchmarkKind kind, string unit, string param, Func<double> run)
            {
                Status = $"Test en cours : {name}… (ne touchez à rien pendant quelques secondes)";
                var score = await Task.Run(run, ct);
                var r = new BenchmarkResult(Guid.NewGuid(), DateTimeOffset.UtcNow, kind, name, Math.Round(score, 2), unit, cond + " · " + param, label);
                Current.Add(r);
                try { _store?.Add(r); }
                catch (Exception ex) { App.Log("Historique : " + ex.Message); notes.Add("Résultat non enregistré dans l'historique."); }
            }

            if (cpu)
            {
                await Do("CPU – 1 thread", BenchmarkKind.Cpu, "Mops/s", $"charge {CpuDuration.TotalSeconds:0} s", () => Workloads.CpuMopsPerSecond(1, CpuDuration, ct));
                await Do($"CPU – {Environment.ProcessorCount} threads", BenchmarkKind.Cpu, "Mops/s", $"charge {CpuDuration.TotalSeconds:0} s", () => Workloads.CpuMopsPerSecond(Environment.ProcessorCount, CpuDuration, ct));
            }
            if (ram)
                await Do("Mémoire – copie", BenchmarkKind.Ram, "Go/s", $"{RamMegabytes} Mo × 7 passes", () => Workloads.RamCopyGBps(RamMegabytes, 7, ct));
            if (storage)
            {
                var dir = Path.Combine(Path.GetTempPath(), "PulsarBench");
                var free = new DriveInfo(Path.GetPathRoot(dir)!).AvailableFreeSpace;
                if (free < 1024L * 1024 * 1024)
                    notes.Add("Test de stockage ignoré : moins de 1 Go libre sur le disque des fichiers temporaires.");
                else
                {
                    Workloads.StorageSpeed? speed = null;
                    var runCt = ct;
                    await Do("Stockage – écriture", BenchmarkKind.Storage, "Mo/s", $"{StorageMegabytes} Mo séquentiel", () =>
                    {
                        speed = Workloads.StorageSequential(dir, StorageMegabytes, runCt);
                        return speed.WriteMBps;
                    });
                    if (speed is not null)
                    {
                        var r = new BenchmarkResult(Guid.NewGuid(), DateTimeOffset.UtcNow, BenchmarkKind.Storage, "Stockage – lecture", Math.Round(speed.ReadMBps, 2), "Mo/s",
                            cond + $" · {StorageMegabytes} Mo séquentiel", label);
                        Current.Add(r);
                        try { _store?.Add(r); } catch (Exception ex) { App.Log("Historique : " + ex.Message); }
                        if (!speed.BypassedSystemCache) notes.Add("Le cache système n'a pas pu être contourné : le score de lecture peut être surévalué.");
                    }
                }
            }
            Status = (Current.Count == 0 ? "Aucun test exécuté." : $"{Current.Count} mesure(s) terminée(s).") + (notes.Count > 0 ? " " + string.Join(" ", notes) : "");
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
            Reload();
        }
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
