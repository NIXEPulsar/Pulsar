using System.Collections.ObjectModel;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Licensing;
using Pulsar.Core.Optimization;

namespace Pulsar.App.ViewModels;

public sealed class OptimizationItemViewModel : ViewModelBase
{
    private bool _isSelected;

    public OptimizationItemViewModel(IOptimization o, InspectionResult r, IReadOnlyList<OptionChoice>? choices = null, bool locked = false)
    {
        IsLocked = locked;
        if (choices is { Count: > 0 })
            foreach (var c in choices) Choices.Add(new ChoiceItemViewModel(c));
        Optimization = o;
        Result = r;
        Title = o.Title;
        Description = o.Description;
        Consequences = o.Consequences;
        Justification = o.Justification;
        ReversibleText = o.IsReversible ? "Réversible" : "Non réversible";
        StatusText = r.AlreadyApplied ? "Déjà appliquée" : r.IsRecommended ? "Recommandée" : "Optionnelle / non nécessaire";
        Reason = r.Reason;
        CanSelect = !r.AlreadyApplied && !locked;
        IsRecommended = r.IsRecommended && !r.AlreadyApplied;
    }

    public IOptimization Optimization { get; }
    public InspectionResult Result { get; }
    /// <summary>Rangement lisible des réglages : Performances, Confort (affichage) ou Confidentialité.</summary>
    public string Category => CategoryOf(Optimization.Id);
    public static string CategoryOf(string id) =>
        id.StartsWith("visual.", StringComparison.Ordinal) ? "Confort"
        : id is "system.tips-suggestions" ? "Confidentialité"
        : "Performances";
    public string Title { get; }
    public string Description { get; }
    public string Consequences { get; }
    public string Justification { get; }
    public string ReversibleText { get; }
    public string StatusText { get; }
    public string Reason { get; }
    public bool CanSelect { get; }
    /// <summary>Version Démo : le réglage est visible et expliqué, mais son application demande PULSAR Premium.</summary>
    public bool IsLocked { get; }
    public bool IsRecommended { get; }
    public bool IsApplied => Result.AlreadyApplied;
    /// <summary>Interrupteur de la carte : allumé si le réglage est déjà en place ou coché pour être appliqué.</summary>
    public bool IsOn { get => Result.AlreadyApplied || _isSelected; set { if (CanSelect) IsSelected = value; } }
    /// <summary>Infobulle (ⓘ) : ce que PULSAR change, pourquoi, et si c'est réversible. Les détails restent disponibles, sans encombrer la carte.</summary>
    public string InfoText => string.Join("\n\n", new[] { Reason, Consequences, Justification, ReversibleText }.Where(x => !string.IsNullOrWhiteSpace(x)));
    public bool IsSelected
    {
        get => _isSelected;
        set { if (Set(ref _isSelected, value)) { OnPropertyChanged(nameof(ShowChoices)); OnPropertyChanged(nameof(IsOn)); } }
    }

    /// <summary>Éléments à cocher à l'intérieur de l'optimisation (applications à fermer, programmes de démarrage…).</summary>
    public ObservableCollection<ChoiceItemViewModel> Choices { get; } = new();
    public bool HasChoices => Choices.Count > 0;
    public bool ShowChoices => IsSelected && HasChoices;
}

public sealed class ChoiceItemViewModel : ViewModelBase
{
    private bool _isSelected;
    public ChoiceItemViewModel(OptionChoice c) { Key = c.Key; Label = c.Label; Detail = c.Detail; _isSelected = c.SelectedByDefault; }
    public string Key { get; }
    public string Label { get; }
    public string Detail { get; }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

public sealed class ReportEntryViewModel
{
    public ReportEntryViewModel(JournalEntry e)
    {
        Title = e.Title;
        StatusText = e.Status switch
        {
            OperationStatus.Applied => "Appliquée et vérifiée",
            OperationStatus.VerifyFailed => "Appliquée, mais l'état réel ne correspond pas : à contrôler",
            OperationStatus.Failed => "Échec",
            OperationStatus.SkippedNoBackup => "Non appliquée : sauvegarde impossible",
            OperationStatus.Restored => "Restaurée",
            _ => e.Status.ToString()
        };
        IsProblem = e.Status is not (OperationStatus.Applied or OperationStatus.Restored);
        Error = e.Error;
    }
    public string Title { get; }
    public string StatusText { get; }
    public bool IsProblem { get; }
    public string? Error { get; }
}

public enum BoostStage { Analyzing, Ready, Working, Done }

/// <summary>Un groupe de réglages sous un titre (« Performances », « Confort »…), affiché en cartes.</summary>
public sealed class BoostTabViewModel : ViewModelBase
{
    private bool _isSelected;
    public BoostTabViewModel(string name, Action<string> select) { Name = name; SelectCommand = new RelayCommand(_ => select(name)); }
    public string Name { get; }
    public ICommand SelectCommand { get; }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

public sealed class OptimizationCategoryViewModel
{
    public OptimizationCategoryViewModel(string name, IEnumerable<OptimizationItemViewModel> items) { Name = name; Items = items.ToList(); }
    public string Name { get; }
    public IReadOnlyList<OptimizationItemViewModel> Items { get; }
}

public sealed class PulsarBoostViewModel : PageViewModel
{
    private readonly PulsarContext _ctx;
    private BoostStage _stage = BoostStage.Analyzing;
    private string _message = "";
    private bool _isBusy, _analyzedOnce, _createRestorePoint;
    private double _progressValue;
    private string _progressTitle = "", _progressPhase = "", _progressCounter = "";
    private int _selectedCount;

    public PulsarBoostViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        Fps = new FpsCheckViewModel(ctx);
        UpgradeCommand = new RelayCommand(_ => _ctx.NavigateTo?.Invoke(PulsarContext.StoreTitle));
        // Activation d'une licence pendant que la page est ouverte : les réglages se déverrouillent sans redémarrer.
        ctx.License.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            OnPropertyChanged(nameof(IsDemo)); Fps.RefreshLicense();
            if (_analyzedOnce && !_isBusy && (_analyzedPremium != ctx.License.IsPremium)) _ = AnalyzeAsync();
        }));
        Profile = new ChoiceGroup(Pulsar.Core.Optimization.OptimizationProfiles.All.Select(p => (p.Name, (object)p.Key)),
            Pulsar.Core.Optimization.OptimizationProfiles.Get(ctx.Settings.Current.OptimizationProfile).Key);
        Profile.Changed += v =>
        {
            ctx.Settings.Current.OptimizationProfile = (string)v;
            try { ctx.Settings.Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Réglages : " + ex.Message); }
            OnPropertyChanged(nameof(ProfileSummary)); OnPropertyChanged(nameof(ProfileTradeoffs));
            ApplyProfileSelection();
        };
        OptimizeCommand = new RelayCommand(_ => _ = OptimizeAsync(), _ => _stage == BoostStage.Ready && !_isBusy && _selectedCount > 0);
        SelectRecommendedCommand = new RelayCommand(_ => { foreach (var i in Items) i.IsSelected = i.CanSelect && i.IsRecommended && !i.HasChoices; });
        SelectNoneCommand = new RelayCommand(_ => { foreach (var i in Items) i.IsSelected = false; });
        NewAnalysisCommand = new RelayCommand(_ => _ = AnalyzeAsync(), _ => !_isBusy);
    }

    /// <summary>Vérification FPS : ce qui, sur ce PC, coûte réellement des images par seconde.</summary>
    public FpsCheckViewModel Fps { get; }

    /// <summary>Version Démo : l'Optimizer montre tout ce qui est possible, mais n'applique que les réglages gratuits.</summary>
    public bool IsDemo => !_ctx.License.IsPremium;
    public ICommand UpgradeCommand { get; }
    private bool _analyzedPremium;

    public ObservableCollection<OptimizationItemViewModel> Items { get; } = new();
    private IReadOnlyList<OptimizationCategoryViewModel> _categories = Array.Empty<OptimizationCategoryViewModel>();
    /// <summary>Les mêmes réglages que « Items », rangés par catégorie pour l'affichage en cartes.</summary>
    public IReadOnlyList<BoostTabViewModel> Tabs { get; private set; } = Array.Empty<BoostTabViewModel>();
    private string _selectedTab = "Performances";
    public bool IsFpsTab => _selectedTab == "FPS";
    public bool ShowCards => !IsFpsTab;
    public OptimizationCategoryViewModel? CurrentCategory => Categories.FirstOrDefault(c => c.Name == _selectedTab) ?? Categories.FirstOrDefault();
    private void SelectTab(string name)
    {
        _selectedTab = name;
        foreach (var t in Tabs) t.IsSelected = t.Name == name;
        OnPropertyChanged(nameof(IsFpsTab)); OnPropertyChanged(nameof(ShowCards)); OnPropertyChanged(nameof(CurrentCategory));
    }
    public IReadOnlyList<OptimizationCategoryViewModel> Categories { get => _categories; private set { if (Set(ref _categories, value)) OnPropertyChanged(nameof(CurrentCategory)); } }

    /// <summary>Équilibré, Gaming, Performance maximale ou Personnalisé : une présélection de cases, jamais une application automatique.</summary>
    public ChoiceGroup Profile { get; }
    private Pulsar.Core.Optimization.OptimizationProfile CurrentProfile => Pulsar.Core.Optimization.OptimizationProfiles.Get((string?)Profile.SelectedValue);
    public string ProfileSummary => CurrentProfile.Summary;
    public string ProfileTradeoffs => CurrentProfile.Tradeoffs;

    /// <summary>Coche les réglages du profil (hors réglages à choix, qui restent à la main). « Personnalisé » ne touche à rien.</summary>
    private void ApplyProfileSelection()
    {
        var profile = CurrentProfile;
        if (profile.Key == Pulsar.Core.Optimization.OptimizationProfiles.Custom) return;
        foreach (var i in Items)
            i.IsSelected = i.CanSelect && !i.HasChoices && profile.Includes(i.Optimization.Id, i.IsRecommended);
    }
    public ObservableCollection<ReportEntryViewModel> Report { get; } = new();
    public ObservableCollection<string> Summary { get; } = new();

    public ICommand OptimizeCommand { get; }
    public ICommand SelectRecommendedCommand { get; }
    public ICommand SelectNoneCommand { get; }
    public ICommand NewAnalysisCommand { get; }

    public BoostStage Stage
    {
        get => _stage;
        private set
        {
            if (!Set(ref _stage, value)) return;
            OnPropertyChanged(nameof(IsAnalyzing)); OnPropertyChanged(nameof(IsReady));
            OnPropertyChanged(nameof(IsWorking)); OnPropertyChanged(nameof(IsDone));
            OnPropertyChanged(nameof(IsNotWorking));
        }
    }
    public bool IsAnalyzing => _stage == BoostStage.Analyzing;
    public bool IsReady => _stage == BoostStage.Ready;
    public bool IsWorking => _stage == BoostStage.Working;
    public bool IsDone => _stage == BoostStage.Done;
    public bool IsNotWorking => _stage != BoostStage.Working;

    public string Message { get => _message; private set => Set(ref _message, value); }
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }
    public bool CreateRestorePoint { get => _createRestorePoint; set => Set(ref _createRestorePoint, value); }
    public double ProgressValue { get => _progressValue; private set => Set(ref _progressValue, value); }
    public string ProgressTitle { get => _progressTitle; private set => Set(ref _progressTitle, value); }
    public string ProgressPhase { get => _progressPhase; private set => Set(ref _progressPhase, value); }
    public string ProgressCounter { get => _progressCounter; private set => Set(ref _progressCounter, value); }
    public string SelectionText => _selectedCount == 0
        ? "Cochez au moins un réglage ci-dessous."
        : Pulsar.Core.Localization.Loc.F("{0} réglage(s) sélectionné(s) : exactement ce qui sera appliqué.", _selectedCount);
    public string BackupInfo => "Chaque modification est sauvegardée avant d'être appliquée (journal + fichier .reg dans : " + _ctx.BackupDirectory + ").";

    protected override void OnActiveChanged()
    {
        // Analyse automatique à la première visite : l'utilisateur n'a rien à cliquer avant d'optimiser.
        if (IsActive && !_analyzedOnce && !_isBusy) { _ = AnalyzeAsync(); _ = Fps.CheckAsync(); }
    }

    private void RecountSelection()
    {
        _selectedCount = Items.Count(i => i.IsSelected && i.CanSelect);
        OnPropertyChanged(nameof(SelectionText));
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task AnalyzeAsync()
    {
        IsBusy = true;
        _analyzedOnce = true;
        _analyzedPremium = _ctx.License.IsPremium;
        Stage = BoostStage.Analyzing;
        Message = "";
        try
        {
            var (results, choices) = await Task.Run(async () =>
            {
                // Les réglages réseau (« network.* ») se proposent dans la page Network, pas ici.
                var res = (await _ctx.Engine.AnalyzeAsync()).Where(r => !r.Optimization.Id.StartsWith("network.", StringComparison.Ordinal) && !r.Optimization.Id.StartsWith("display.", StringComparison.Ordinal) && !r.Optimization.Id.StartsWith("peripherals.", StringComparison.Ordinal) && !r.Optimization.Id.StartsWith("cleanup.", StringComparison.Ordinal)).ToList();
                var ch = new Dictionary<string, IReadOnlyList<OptionChoice>>();
                foreach (var (o, _) in res)
                    if (o is IChoiceOptimization c) { try { ch[o.Id] = c.GetChoices(); } catch (Exception ex) { App.Log("Choix " + o.Id + " : " + ex.Message); } }
                return (res, ch);
            });
            foreach (var old in Items) old.PropertyChanged -= OnItemChanged;
            Items.Clear();
            foreach (var (opt, res) in results.OrderByDescending(r => r.Result.IsRecommended && !r.Result.AlreadyApplied)
                                              .ThenBy(r => r.Result.AlreadyApplied))
            {
                var item = new OptimizationItemViewModel(opt, res, choices.GetValueOrDefault(opt.Id), locked: !_analyzedPremium && !DemoLimits.IsOptimizationFree(opt.Id));
                item.IsSelected = item.CanSelect && item.IsRecommended && !item.HasChoices; // les choix à faire soi-même restent décochés
                item.PropertyChanged += OnItemChanged;
                foreach (var c in item.Choices) c.PropertyChanged += OnItemChanged;
                Items.Add(item);
            }
            Categories = new[] { "Performances", "Confort", "Confidentialité" }
                .Select(n => new OptimizationCategoryViewModel(n, Items.Where(i => i.Category == n))).Where(c => c.Items.Count > 0).ToList();
            Tabs = Categories.Select(c => c.Name).Append("FPS").Select(n => new BoostTabViewModel(n, SelectTab)).ToList();
            if (_selectedTab != "FPS" && Categories.All(c => c.Name != _selectedTab)) _selectedTab = Categories.FirstOrDefault()?.Name ?? "FPS";
            SelectTab(_selectedTab);
            OnPropertyChanged(nameof(Tabs));
            _ctx.OptimizerSummary.Set(Items.Count(i => i.Result.AlreadyApplied), Items.Count(i => i.IsRecommended));
            ApplyProfileSelection();   // « Personnalisé » (par défaut) garde la présélection recommandée ci-dessus
            RecountSelection();
            var recommended = Items.Count(i => i.IsRecommended);
            var lockedCount = Items.Count(i => i.IsLocked && i.IsRecommended);
            Message = !_analyzedPremium && lockedCount > 0
                ? Pulsar.Core.Localization.Loc.F("Version démo : {0} réglage(s) recommandé(s) sur ce PC. Quatre réglages légers sont gratuits ; les {1} autre(s), qui changent vraiment les performances, demandent PULSAR Premium.", recommended, lockedCount)
                : recommended == 0
                ? "Votre PC est déjà bien réglé : rien d'urgent. Vous pouvez tout de même cocher des réglages optionnels."
                : Items.Count(i => i.IsSelected) == recommended
                    ? Pulsar.Core.Localization.Loc.F("{0} optimisation(s) recommandée(s), déjà cochées. Cliquez sur OPTIMISER pour les appliquer.", recommended)
                    : Pulsar.Core.Localization.Loc.F("{0} optimisation(s) recommandée(s) dont {1} déjà cochée(s) ; les autres demandent votre choix dans la liste. Cliquez sur OPTIMISER pour appliquer la sélection.", recommended, Items.Count(i => i.IsSelected));
            Stage = BoostStage.Ready;
        }
        catch (Exception ex)
        {
            App.Log("Analyse Optimizer : " + ex);
            Message = "L'analyse a échoué : " + ex.Message;
            Stage = BoostStage.Ready;
        }
        finally { IsBusy = false; CommandManager.InvalidateRequerySuggested(); }
    }

    private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OptimizationItemViewModel.IsSelected)) RecountSelection();
    }

    private (double? RamBytes, long FreeDisk, int Processes) Snapshot()
    {
        long free = 0;
        try { free = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { }
        var count = 0;
        try { foreach (var p in System.Diagnostics.Process.GetProcesses()) { count++; p.Dispose(); } }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return (_ctx.Monitoring.Latest?.RamUsedBytes.Value, free, count);
    }

    private async Task OptimizeAsync()
    {
        var chosen = new List<IOptimization>();
        var skipped = new List<string>();
        foreach (var item in Items.Where(i => i.IsSelected && i.CanSelect))
        {
            if (!_ctx.License.IsPremium && !DemoLimits.IsOptimizationFree(item.Optimization.Id)) continue;   // version Démo : seuls les réglages gratuits
            if (item.Optimization is IChoiceOptimization co)
            {
                var keys = item.Choices.Where(c => c.IsSelected).Select(c => c.Key).ToList();
                if (keys.Count == 0) { skipped.Add(item.Title); continue; }
                co.SetSelected(keys);
            }
            chosen.Add(item.Optimization);
        }
        if (chosen.Count == 0)
        {
            Message = "Rien à appliquer : cochez au moins un élément dans les listes à choix.";
            return;
        }

        IsBusy = true;
        Stage = BoostStage.Working;
        Message = "";
        ProgressValue = 0; ProgressTitle = "Préparation…"; ProgressPhase = ""; ProgressCounter = "";
        try
        {
            var before = Snapshot();
            var notes = new List<string>();
            if (CreateRestorePoint)
            {
                ProgressTitle = "Création du point de restauration Windows…";
                var rp = await RestorePointService.CreateAsync();
                notes.Add(rp.Message);
            }

            var progress = new Progress<OptimizationProgress>(p =>
            {
                var frac = p.Phase switch { "Sauvegarde" => 0.1, "Application" => 0.45, "Vérification" => 0.8, _ => 1.0 };
                if (p.Phase == "Terminé") { ProgressValue = 1; return; }
                ProgressValue = (p.Index - 1 + frac) / p.Total;
                ProgressTitle = p.Title;
                ProgressPhase = p.Phase;
                ProgressCounter = Pulsar.Core.Localization.Loc.F("Étape {0} sur {1}", p.Index, p.Total);
            });

            // Le jeton de confirmation n'est créé qu'ici : l'utilisateur vient de cliquer sur OPTIMISER avec la liste exacte sous les yeux.
            var confirmation = UserConfirmation.For(chosen);
            var report = await Task.Run(() => _ctx.Engine.ApplyAsync(chosen, confirmation, default, progress, TimeSpan.FromMilliseconds(450)));

            ProgressTitle = "Mesure du résultat…"; ProgressPhase = ""; ProgressCounter = "";
            await Task.Delay(2500); // laisse les capteurs se rafraîchir avant la mesure « après »
            var after = Snapshot();

            Report.Clear();
            foreach (var e in report.Entries) Report.Add(new ReportEntryViewModel(e));
            Summary.Clear();
            Summary.Add(Pulsar.Core.Localization.Loc.F("{0} optimisation(s) appliquée(s) et vérifiée(s), {1} problème(s).", report.AppliedCount, report.ProblemCount));
            if (before.RamBytes is { } rb && after.RamBytes is { } ra)
                Summary.Add(rb - ra > 50e6
                    ? Pulsar.Core.Localization.Loc.F("Mémoire libérée : {0} (utilisée : {1} → {2}).", Pulsar.Core.Analysis.ByteFormat.Format(rb - ra), Pulsar.Core.Analysis.ByteFormat.Format(rb), Pulsar.Core.Analysis.ByteFormat.Format(ra))
                    : Pulsar.Core.Localization.Loc.F("Mémoire utilisée : {0} → {1} (pas de changement notable).", Pulsar.Core.Analysis.ByteFormat.Format(rb), Pulsar.Core.Analysis.ByteFormat.Format(ra)));
            if (after.FreeDisk - before.FreeDisk > 1_000_000)
                Summary.Add(Pulsar.Core.Localization.Loc.F("Espace disque libéré : {0}.", Pulsar.Core.Analysis.ByteFormat.Format(after.FreeDisk - before.FreeDisk)));
            if (before.Processes - after.Processes >= 1)
                Summary.Add(Pulsar.Core.Localization.Loc.F("Processus en cours : {0} → {1}.", before.Processes, after.Processes));
            if (report.Entries.Any(e => e.Status == OperationStatus.Applied && e.OptimizationId is "visual.performance" or "input.mouse-precision"))
                Summary.Add("Les réglages d'affichage et de souris sont pris en compte à la prochaine ouverture de session.");
            foreach (var n in notes) Summary.Add(n);
            foreach (var sk in skipped) Summary.Add(Pulsar.Core.Localization.Loc.F("« {0} » ignorée : aucun élément coché.", sk));
            Summary.Add("Tout est annulable : onglet Security & Recovery. PULSAR ne promet aucun gain de FPS sans mesure : comparez avec Benchmark.");
            Stage = BoostStage.Done;
        }
        catch (Exception ex)
        {
            App.Log("Application des optimisations : " + ex);
            Message = "Erreur : " + ex.Message;
            Stage = BoostStage.Ready;
        }
        finally { IsBusy = false; CommandManager.InvalidateRequerySuggested(); }
    }
}
