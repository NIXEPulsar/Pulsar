using System.Windows.Input;
using Pulsar.App.Services;
using Pulsar.Core.Analysis;

namespace Pulsar.App.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private readonly PulsarContext _ctx;
    private PageViewModel _currentPage;
    private string? _notification;
    private DateTimeOffset _lastNotification = DateTimeOffset.MinValue;

    public MainViewModel(PulsarContext ctx)
    {
        _ctx = ctx;
        Pages = PageCatalog.CreateAll(ctx);
        _currentPage = Pages[0];
        _currentPage.IsSelected = true;
        _displayPage = _currentPage;
        UpdateDisplay();
        // Licence activée, retirée ou expirée : les pages Premium se verrouillent ou se déverrouillent aussitôt.
        var ui = System.Windows.Application.Current?.Dispatcher;
        ctx.License.Changed += () => { if (ui is not null) ui.BeginInvoke(new Action(UpdateDisplay)); };

        NavigateCommand = new RelayCommand(p => { if (p is PageViewModel page) CurrentPage = page; });
        ctx.NavigateTo = title => { if (Pages.FirstOrDefault(x => x.Title == title) is { } page) CurrentPage = page; };
        ctx.AutoModesChanged += () => { OnPropertyChanged(nameof(GamingModeAuto)); OnPropertyChanged(nameof(GamingModeText)); OnPropertyChanged(nameof(AutoFpsText)); };
        DismissNotificationCommand = new RelayCommand(_ => Notification = null);
        OpenStoreCommand = new RelayCommand(_ => ctx.NavigateTo?.Invoke(PulsarContext.StoreTitle));
        ctx.License.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => { OnPropertyChanged(nameof(PlanText)); OnPropertyChanged(nameof(AccountTip)); }));
        ctx.Monitoring.Updated += s =>
        {
            if (!ctx.Settings.Current.NotificationsEnabled) return;
            if (DateTimeOffset.Now - _lastNotification < TimeSpan.FromMinutes(5)) return;
            if (s.CpuTemperature.Value is { } c && c >= PcAnalyzer.CpuTempWarningC)
                Notify($"Processeur très chaud : {c:0} °C. Vérifiez le refroidissement.");
            else if (s.GpuTemperature.Value is { } g && g >= PcAnalyzer.GpuTempWarningC)
                Notify($"Carte graphique très chaude : {g:0} °C. Vérifiez la ventilation.");
        };
    }

    public IReadOnlyList<PageViewModel> Pages { get; }
    public IReadOnlyList<PageViewModel> MainPages => Pages.Where(x => !x.IsSecondary).ToList();
    public IReadOnlyList<PageViewModel> MorePages => Pages.Where(x => x.IsSecondary).ToList();

    public PageViewModel CurrentPage
    {
        get => _currentPage;
        private set
        {
            var previous = _currentPage;
            if (!Set(ref _currentPage, value)) return;
            previous.IsSelected = false;
            previous.IsActive = false;
            value.IsSelected = true;
            UpdateDisplay();
        }
    }

    private PageViewModel _displayPage;
    /// <summary>Page affichée : la page courante, ou sa fiche « fonction Premium » tant qu'aucune licence valide n'est active.</summary>
    public PageViewModel DisplayPage { get => _displayPage; private set => Set(ref _displayPage, value); }

    private void UpdateDisplay()
    {
        var page = _currentPage;
        var locked = page.RequiresPremium && !_ctx.License.IsPremium;
        // Une page verrouillée ne travaille pas en arrière-plan (aucune lecture, aucun chargement).
        page.IsActive = !locked;
        DisplayPage = locked ? new LockedPageViewModel(page, _ctx) : page;
    }

    public string? Notification
    {
        get => _notification;
        private set { if (Set(ref _notification, value)) OnPropertyChanged(nameof(HasNotification)); }
    }
    public bool HasNotification => _notification is not null;

    /// <summary>Interrupteur de la barre latérale : prépare Windows (avec confirmation) à la détection d'un jeu.</summary>
    public bool GamingModeAuto
    {
        get => _ctx.EffectiveAutoGamingMode;
        set { if (value != _ctx.EffectiveAutoGamingMode) _ctx.SetAutoGamingMode(value); }
    }
    public string GamingModeText => GamingModeAuto ? "Actif" : "Inactif";
    public string AutoFpsText => _ctx.EffectiveAutoFps ? "FPS en jeu : ON" : "FPS en jeu : OFF";

    public ICommand NavigateCommand { get; }
    public ICommand OpenStoreCommand { get; }
    /// <summary>Compte affiché en bas de la barre latérale : initiale, nom (avant le @) et formule (Démo / Premium).</summary>
    public string AccountName { get { var e = App.Account?.Email; return string.IsNullOrEmpty(e) ? Pulsar.Core.Localization.Loc.T("Invité") : e.Split('@')[0]; } }
    public string AccountInitial => AccountName.Length > 0 ? AccountName[..1].ToUpperInvariant() : "?";
    public string PlanText => Pulsar.Core.Localization.Loc.T(_ctx.License.IsPremium ? "Premium" : "Démo");
    public string AccountTip => AccountName + " · " + PlanText;
    public ICommand DismissNotificationCommand { get; }

    private void Notify(string text)
    {
        _lastNotification = DateTimeOffset.Now;
        Notification = text;
    }
}
