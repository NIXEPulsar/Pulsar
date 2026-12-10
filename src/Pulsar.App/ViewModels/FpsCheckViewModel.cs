using System.Collections.ObjectModel;
using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Analysis;
using Pulsar.Core.Localization;
using Pulsar.Core.Optimization;

namespace Pulsar.App.ViewModels;

public sealed class FpsFindingViewModel : ViewModelBase
{
    private bool _fixed;
    public FpsFindingViewModel(FpsFinding f, ICommand fix, Func<bool>? isPremium = null)
    {
        _isPremium = isPremium;
        Finding = f;
        FixCommand = fix;
        Title = f.Title; Found = f.Found; Why = f.Why; Fix = f.Fix;
        ImpactText = FpsAdvisor.ImpactLabel(f.Impact);
        CanFix = f.FixKind == FpsFixKind.Auto;
    }
    public FpsFinding Finding { get; }
    public ICommand FixCommand { get; }
    public string Title { get; }
    public string Found { get; }
    public string Why { get; }
    public string Fix { get; }
    public string ImpactText { get; }
    public bool CanFix { get; }
    public bool IsManual => !CanFix;
    public bool IsFixed { get => _fixed; set { if (Set(ref _fixed, value)) OnPropertyChanged(nameof(ShowFixButton)); } }
    public bool ShowFixButton => CanFix && !_fixed;
    private readonly Func<bool>? _isPremium;
    /// <summary>« Corriger » en Premium, « Corriger (Premium) » en démo : le constat reste gratuit, la correction automatique non.</summary>
    public string FixButtonText => _isPremium is null || _isPremium() ? Loc.T("Corriger") : Loc.T("Corriger (Premium)");
    public void RefreshLicense() => OnPropertyChanged(nameof(FixButtonText));
}

/// <summary>Vérification FPS : lit le PC, affiche seulement ce qui coûte réellement des images par seconde, corrige quand PULSAR sait le faire (confirmation + sauvegarde).</summary>
public sealed class FpsCheckViewModel : ViewModelBase
{
    private readonly PulsarContext _ctx;
    private bool _isBusy, _checkedOnce;
    private string _status = "";

    public FpsCheckViewModel(PulsarContext ctx)
    {
        _ctx = ctx;
        CheckCommand = new RelayCommand(_ => _ = CheckAsync(), _ => !_isBusy);
    }

    public ObservableCollection<FpsFindingViewModel> Findings { get; } = new();
    public ICommand CheckCommand { get; }
    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public bool HasFindings => Findings.Count > 0;
    public bool CheckedOnce { get => _checkedOnce; private set => Set(ref _checkedOnce, value); }

    public void RefreshLicense() { foreach (var f in Findings) f.RefreshLicense(); }

    public async Task CheckAsync()
    {
        IsBusy = true;
        Status = Loc.T("Lecture de votre PC…");
        try
        {
            var inputs = await FpsProbe.ReadAsync(_ctx.Monitoring.Latest);
            var found = FpsAdvisor.Analyze(inputs);
            Findings.Clear();
            foreach (var f in found) Findings.Add(new FpsFindingViewModel(f, new RelayCommand(_ => _ = FixAsync(f)), () => _ctx.License.IsPremium));
            OnPropertyChanged(nameof(HasFindings));
            Status = found.Count == 0
                ? Loc.T("Rien à corriger : PULSAR n'a trouvé aucune configuration qui coûte des FPS. Mesurez avec Benchmark pour connaître vos performances.")
                : Loc.F("{0} point(s) à regarder, du plus important au moins important. Aucun gain n'est promis : mesurez avant et après avec Benchmark.", found.Count);
        }
        catch (Exception ex)
        {
            App.Log("Vérification FPS : " + ex);
            Status = Loc.T("La vérification a échoué : ") + ex.Message;
        }
        finally { IsBusy = false; CheckedOnce = true; }
    }

    private async Task FixAsync(FpsFinding f)
    {
        if (f.FixOptimizationId is null || IsBusy) return;
        if (!_ctx.License.IsPremium)
        {
            Status = Loc.T("La correction automatique est réservée à PULSAR Premium. Vous pouvez aussi faire ce réglage vous-même : ") + f.Fix;
            _ctx.NavigateTo?.Invoke(PulsarContext.StoreTitle);
            return;
        }
        var opt = _ctx.Engine.Catalog.FirstOrDefault(o => o.Id == f.FixOptimizationId);
        if (opt is null) { Status = Loc.T("Cette correction n'est pas disponible sur ce PC."); return; }
        if (!_ctx.Confirm(f.Title, f.Fix + "\n\n" + Loc.T("Continuer ?"))) return;
        IsBusy = true;
        try
        {
            var list = new List<IOptimization> { opt };
            var report = await Task.Run(() => _ctx.Engine.ApplyAsync(list, UserConfirmation.For(list)));
            var ok = report.Entries.All(e => e.Status == OperationStatus.Applied);
            Status = ok ? Loc.T("Correction appliquée et vérifiée. Elle peut être annulée dans Security & Recovery.")
                        : Loc.T("La correction n'a pas pu être vérifiée : ") + (report.Entries.FirstOrDefault(e => e.Status != OperationStatus.Applied)?.Error ?? "");
            if (ok) { var vm = Findings.FirstOrDefault(x => x.Finding == f); if (vm is not null) vm.IsFixed = true; }
        }
        catch (Exception ex)
        {
            App.Log("Correction FPS : " + ex);
            Status = Loc.T("Erreur : ") + ex.Message;
        }
        finally { IsBusy = false; }
    }
}
