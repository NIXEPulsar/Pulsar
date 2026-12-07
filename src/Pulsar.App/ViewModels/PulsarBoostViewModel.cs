using System.Collections.ObjectModel;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Optimization;

namespace Pulsar.App.ViewModels;

public sealed class OptimizationItemViewModel : ViewModelBase
{
    private bool _isSelected;

    public OptimizationItemViewModel(IOptimization o, InspectionResult r)
    {
        Optimization = o;
        Result = r;
        Title = o.Title;
        Description = o.Description;
        Consequences = o.Consequences;
        Justification = o.Justification;
        ReversibleText = o.IsReversible ? "Réversible" : "Non réversible";
        StatusText = r.AlreadyApplied ? "Déjà appliquée" : r.IsRecommended ? "Recommandée" : "Optionnelle / non nécessaire";
        Reason = r.Reason;
        CanSelect = !r.AlreadyApplied;
        IsRecommended = r.IsRecommended && !r.AlreadyApplied;
    }

    public IOptimization Optimization { get; }
    public InspectionResult Result { get; }
    public string Title { get; }
    public string Description { get; }
    public string Consequences { get; }
    public string Justification { get; }
    public string ReversibleText { get; }
    public string StatusText { get; }
    public string Reason { get; }
    public bool CanSelect { get; }
    public bool IsRecommended { get; }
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

public enum BoostStage { Idle, Analyzed, Confirming, Done }

public sealed class PulsarBoostViewModel : PageViewModel
{
    private readonly PulsarContext _ctx;
    private BoostStage _stage = BoostStage.Idle;
    private string _message = "";
    private bool _isBusy;

    public PulsarBoostViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        RestorePointChoice = new ChoiceGroup(new (string, object)[] { ("Oui", true), ("Non", false) }, false);

        AnalyzeCommand = new RelayCommand(_ => _ = AnalyzeAsync(), _ => !_isBusy);
        OptimizeRecommendedCommand = new RelayCommand(_ => PrepareRecommended(), _ => !_isBusy && Items.Count > 0);
        ReviewSelectionCommand = new RelayCommand(_ => PrepareSelection(), _ => !_isBusy && Items.Count > 0);
        ConfirmCommand = new RelayCommand(_ => _ = ApplyAsync(), _ => !_isBusy);
        CancelCommand = new RelayCommand(_ => { Stage = BoostStage.Analyzed; Message = "Aucune modification n'a été faite."; });
        NewAnalysisCommand = new RelayCommand(_ => _ = AnalyzeAsync(), _ => !_isBusy);
    }

    public ObservableCollection<OptimizationItemViewModel> Items { get; } = new();
    public ObservableCollection<OptimizationItemViewModel> Pending { get; } = new();
    public ObservableCollection<ReportEntryViewModel> Report { get; } = new();
    public ChoiceGroup RestorePointChoice { get; }

    public ICommand AnalyzeCommand { get; }
    public ICommand OptimizeRecommendedCommand { get; }
    public ICommand ReviewSelectionCommand { get; }
    public ICommand ConfirmCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand NewAnalysisCommand { get; }

    public BoostStage Stage
    {
        get => _stage;
        private set
        {
            if (!Set(ref _stage, value)) return;
            OnPropertyChanged(nameof(IsIdle)); OnPropertyChanged(nameof(IsAnalyzed));
            OnPropertyChanged(nameof(IsConfirming)); OnPropertyChanged(nameof(IsDone));
        }
    }
    public bool IsIdle => _stage == BoostStage.Idle;
    public bool IsAnalyzed => _stage == BoostStage.Analyzed;
    public bool IsConfirming => _stage == BoostStage.Confirming;
    public bool IsDone => _stage == BoostStage.Done;

    public string Message { get => _message; private set => Set(ref _message, value); }
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }
    public string BackupInfo => "Chaque modification est sauvegardée avant d'être appliquée (journal + fichier .reg dans : " + _ctx.BackupDirectory + ").";

    private async Task AnalyzeAsync()
    {
        IsBusy = true;
        Message = "Analyse en cours…";
        try
        {
            var results = await Task.Run(() => _ctx.Engine.AnalyzeAsync());
            Items.Clear();
            foreach (var (opt, res) in results.OrderByDescending(r => r.Result.IsRecommended && !r.Result.AlreadyApplied))
            {
                var item = new OptimizationItemViewModel(opt, res);
                item.IsSelected = false;
                Items.Add(item);
            }
            var recommended = Items.Count(i => i.IsRecommended);
            Message = recommended == 0
                ? "Aucune optimisation recommandée : votre configuration est déjà adaptée. Vous pouvez tout de même choisir manuellement."
                : $"{recommended} optimisation(s) recommandée(s). Rien n'est modifié sans votre validation.";
            Stage = BoostStage.Analyzed;
        }
        catch (Exception ex)
        {
            App.Log("Analyse Pulsar Boost : " + ex);
            Message = "L'analyse a échoué : " + ex.Message;
        }
        finally { IsBusy = false; }
    }

    private void PrepareRecommended()
    {
        foreach (var i in Items) i.IsSelected = i.IsRecommended;
        PrepareSelection();
    }

    private void PrepareSelection()
    {
        var selected = Items.Where(i => i.IsSelected && i.CanSelect).ToList();
        if (selected.Count == 0)
        {
            Message = "Aucune optimisation sélectionnée.";
            return;
        }
        Pending.Clear();
        foreach (var s in selected) Pending.Add(s);
        Message = "";
        Stage = BoostStage.Confirming;
    }

    private async Task ApplyAsync()
    {
        IsBusy = true;
        try
        {
            var notes = new List<string>();
            if ((bool)(RestorePointChoice.SelectedValue ?? false))
            {
                var rp = await RestorePointService.CreateAsync();
                notes.Add(rp.Message);
            }

            var chosen = Pending.Select(p => p.Optimization).ToList();
            // Le jeton de confirmation n'est créé qu'ici, après le clic explicite sur « Confirmer et appliquer ».
            var confirmation = UserConfirmation.For(chosen);
            var report = await Task.Run(() => _ctx.Engine.ApplyAsync(chosen, confirmation));

            Report.Clear();
            foreach (var e in report.Entries) Report.Add(new ReportEntryViewModel(e));
            notes.Add($"{report.AppliedCount} optimisation(s) appliquée(s) et vérifiée(s), {report.ProblemCount} problème(s).");
            notes.Add("Pour mesurer l'effet réel, utilisez Performance Test avant/après : PULSAR ne promet aucun gain de FPS sans mesure.");
            Message = string.Join(" ", notes);
            Stage = BoostStage.Done;
        }
        catch (Exception ex)
        {
            App.Log("Application des optimisations : " + ex);
            Message = "Erreur : " + ex.Message;
            Stage = BoostStage.Analyzed;
        }
        finally { IsBusy = false; }
    }
}
