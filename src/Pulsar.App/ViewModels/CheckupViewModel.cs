using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Analysis;
using Pulsar.Core.Licensing;
using Pulsar.Core.Localization;
using Pulsar.Core.Optimization;

namespace Pulsar.App.ViewModels;

/// <summary>
/// Check-up : le nettoyage régulier (fichiers temporaires, caches, rapports de plantage) en cartes à cocher, un seul bouton.
/// Utilise les mêmes nettoyages vérifiés que le moteur d'optimisation : confirmés avant exécution, journalisés dans Security &amp; Recovery.
/// En démo, seul le nettoyage des fichiers temporaires est appliquable.
/// </summary>
public sealed class CheckupViewModel : PageViewModel
{
    private readonly PulsarContext _ctx;
    private bool _busy, _analyzed;
    private string _message = "";

    public CheckupViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        RunCommand = new RelayCommand(_ => _ = RunAsync(), _ => !_busy && Items.Any(i => i.IsSelected && i.CanSelect));
        RescanCommand = new RelayCommand(_ => _ = AnalyzeAsync(), _ => !_busy);
        UpgradeCommand = new RelayCommand(_ => _ctx.NavigateTo?.Invoke(PulsarContext.StoreTitle));
        ctx.License.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            OnPropertyChanged(nameof(IsDemo));
            if (_analyzed && !_busy) _ = AnalyzeAsync();
        }));
    }

    public ObservableCollection<OptimizationItemViewModel> Items { get; } = new();
    public ICommand RunCommand { get; }
    public ICommand RescanCommand { get; }
    public ICommand UpgradeCommand { get; }
    public bool IsDemo => !_ctx.License.IsPremium;
    public string Message { get => _message; private set => Set(ref _message, value); }
    public string SelectionText => Loc.F("{0} nettoyage(s) sélectionné(s)", Items.Count(i => i.IsSelected && i.CanSelect));
    public bool IsEmpty => Items.Count == 0 && _analyzed && !_busy;

    protected override void OnActiveChanged()
    {
        if (IsActive && !_analyzed && !_busy) _ = AnalyzeAsync();
    }

    private async Task AnalyzeAsync()
    {
        _busy = true; _analyzed = true;
        Message = Loc.T("Analyse de ce qui peut être nettoyé…");
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var results = await Task.Run(() => _ctx.Engine.AnalyzeAsync());
            var premium = _ctx.License.IsPremium;
            foreach (var old in Items) old.PropertyChanged -= OnItemChanged;
            Items.Clear();
            foreach (var (opt, res) in results.Where(r => r.Optimization.Id.StartsWith("cleanup.", StringComparison.Ordinal)))
            {
                var item = new OptimizationItemViewModel(opt, res, null, locked: !premium && !DemoLimits.IsCleanupFree(opt.Id));
                item.IsSelected = item.CanSelect && item.IsRecommended;
                item.PropertyChanged += OnItemChanged;
                Items.Add(item);
            }
            var todo = Items.Count(i => i.IsRecommended);
            Message = todo == 0 ? Loc.T("Rien d'utile à nettoyer pour le moment.")
                : !premium ? Loc.F("{0} nettoyage(s) possible(s). En version démo, seuls les fichiers temporaires et les rapports de plantage sont gratuits.", todo)
                : Loc.F("{0} nettoyage(s) possible(s), déjà cochés. Cliquez sur LANCER LE CHECK-UP.", todo);
        }
        catch (Exception ex)
        {
            App.Log("Check-up : " + ex);
            Message = Loc.T("L'analyse a échoué : ") + ex.Message;
        }
        finally
        {
            _busy = false;
            OnPropertyChanged(nameof(SelectionText)); OnPropertyChanged(nameof(IsEmpty));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OptimizationItemViewModel.IsSelected)) return;
        OnPropertyChanged(nameof(SelectionText));
        CommandManager.InvalidateRequerySuggested();
    }

    private static long FreeSpace()
    {
        try { return new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return 0; }
    }

    private async Task RunAsync()
    {
        var chosen = Items.Where(i => i.IsSelected && i.CanSelect).Select(i => i.Optimization).ToList();
        if (chosen.Count == 0) return;
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var before = FreeSpace();
            var progress = new Progress<OptimizationProgress>(p =>
            {
                if (p.Phase != "Terminé") Message = Loc.F("Nettoyage {0}/{1} : {2}", p.Index, p.Total, p.Title);
            });
            var report = await Task.Run(() => _ctx.Engine.ApplyAsync(chosen, UserConfirmation.For(chosen), default, progress, TimeSpan.FromMilliseconds(300)));
            var freed = Math.Max(0, FreeSpace() - before);
            Message = Loc.F("Check-up terminé : {0} nettoyage(s) effectué(s), {1} problème(s).", report.AppliedCount, report.ProblemCount)
                      + (freed > 1_000_000 ? " " + Loc.F("Espace libéré : {0}.", ByteFormat.Format(freed)) : "");
        }
        catch (Exception ex)
        {
            App.Log("Check-up (application) : " + ex);
            Message = Loc.T("Erreur : ") + ex.Message;
        }
        finally
        {
            _busy = false;
            _ = AnalyzeAfterRunAsync();
        }
    }

    private async Task AnalyzeAfterRunAsync()
    {
        var keep = Message;
        await AnalyzeAsync();
        Message = keep;
    }
}
