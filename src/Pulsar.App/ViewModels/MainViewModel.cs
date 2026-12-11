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
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        ctx.Updates.AvailableChanged += () => dispatcher?.BeginInvoke(new Action(RefreshUpdate));
        InstallUpdateCommand = new RelayCommand(async _ => await InstallUpdateAsync());
        DismissUpdateCommand = new RelayCommand(_ => { _updateDismissed = true; RefreshUpdate(); });
        RefreshUpdate();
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

    // ---- Recherche globale ----
    private string _searchText = "";
    private bool _searchOpen;
    private List<Pulsar.Core.Analysis.SearchEntry>? _searchIndex;
    public System.Collections.ObjectModel.ObservableCollection<Pulsar.Core.Analysis.SearchEntry> SearchResults { get; } = new();
    public bool SearchOpen { get => _searchOpen; set => Set(ref _searchOpen, value); }
    public bool IsSearchEmpty => string.IsNullOrEmpty(_searchText);
    public bool SearchHasNoResult => !IsSearchEmpty && SearchResults.Count == 0 && _searchText.Trim().Length >= 2;
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!Set(ref _searchText, value ?? "")) return;
            OnPropertyChanged(nameof(IsSearchEmpty));
            SearchResults.Clear();
            foreach (var r in Pulsar.Core.Analysis.SearchIndex.Find(_searchText, SearchIndexEntries())) SearchResults.Add(r);
            OnPropertyChanged(nameof(SearchHasNoResult));
            SearchOpen = SearchResults.Count > 0 || SearchHasNoResult;
        }
    }

    /// <summary>Pages, fonctions et tous les réglages connus ; en anglais, le texte traduit est cherché aussi.</summary>
    private List<Pulsar.Core.Analysis.SearchEntry> SearchIndexEntries()
    {
        if (_searchIndex is not null) return _searchIndex;
        static string En(string s) => Pulsar.Core.Localization.Loc.IsEnglish ? " " + Pulsar.Core.Localization.Loc.T(s) : "";
        var list = new List<Pulsar.Core.Analysis.SearchEntry>();
        foreach (var p in Pages) list.Add(new(p.Title, p.Description, p.Title, En(p.Title) + En(p.Description)));
        foreach (var f in Pulsar.Core.Analysis.SearchIndex.Features) list.Add(f with { Keywords = f.Keywords + En(f.Title) + En(f.Detail) });
        foreach (var o in _ctx.Engine.Catalog)
            list.Add(new(o.Title, o.Description, Pulsar.Core.Analysis.SearchIndex.PageFor(o.Id), En(o.Title) + En(o.Description)));
        return _searchIndex = list;
    }

    public ICommand OpenSearchResultCommand => _openSearch ??= new RelayCommand(p =>
    {
        if (p is not Pulsar.Core.Analysis.SearchEntry e) return;
        if (Pages.FirstOrDefault(x => x.Title == e.Page) is { } page)
        {
            if (SimpleMode && page.IsAdvanced) SimpleMode = false;   // la page cherchée doit apparaître dans la barre latérale
            CurrentPage = page;
        }
        SearchOpen = false;
        SearchText = "";
    });
    private ICommand? _openSearch;

    /// <summary>Entrée dans le champ de recherche : ouvre le premier résultat.</summary>
    public void OpenFirstSearchResult() { if (SearchResults.FirstOrDefault() is { } first) OpenSearchResultCommand.Execute(first); }

    public IReadOnlyList<PageViewModel> Pages { get; }
    public IReadOnlyList<PageViewModel> MainPages => Pages.Where(x => !x.IsSecondary && Visible(x)).ToList();
    public IReadOnlyList<PageViewModel> MorePages => Pages.Where(x => x.IsSecondary && Visible(x)).ToList();
    public bool HasMorePages => MorePages.Count > 0;

    private bool Visible(PageViewModel page) => !SimpleMode || !page.IsAdvanced || page.IsSelected;

    /// <summary>Mode simple : la barre latérale ne montre que l'essentiel. Réglage mémorisé, modifiable d'un clic.</summary>
    public bool SimpleMode
    {
        get => _ctx.Settings.Current.SimpleMode;
        set
        {
            if (value == _ctx.Settings.Current.SimpleMode) return;
            _ctx.Settings.Current.SimpleMode = value;
            try { _ctx.Settings.Save(); } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { App.Log("Enregistrement du mode simple : " + ex.Message); }
            // Passage en mode simple depuis une page avancée : retour à l'accueil (sinon la page courante disparaîtrait de la barre).
            if (value && _currentPage.IsAdvanced) CurrentPage = Pages[0];
            RefreshNav();
        }
    }
    public string SimpleModeButtonText => SimpleMode ? "Afficher toutes les fonctions" : "Revenir au mode simple";
    public string SimpleModeHint => SimpleMode ? "Mode simple : l'essentiel seulement." : "Mode avancé : toutes les fonctions.";
    private ICommand? _toggleSimple;
    public ICommand ToggleSimpleModeCommand => _toggleSimple ??= new RelayCommand(_ => SimpleMode = !SimpleMode);

    private void RefreshNav()
    {
        OnPropertyChanged(nameof(SimpleMode)); OnPropertyChanged(nameof(MainPages)); OnPropertyChanged(nameof(MorePages));
        OnPropertyChanged(nameof(HasMorePages)); OnPropertyChanged(nameof(SimpleModeButtonText)); OnPropertyChanged(nameof(SimpleModeHint));
    }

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
            if (SimpleMode && (value.IsAdvanced || previous.IsAdvanced)) RefreshNav();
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

    // ---- Mise à jour dans l'application ----
    private bool _updateDismissed, _updateBusy;
    private string? _updateError;
    private double _updateProgress;
    private bool _installerLaunched;

    public ICommand InstallUpdateCommand { get; }
    public ICommand DismissUpdateCommand { get; }
    private Pulsar.Core.Updates.UpdateInfo? PendingUpdate => _ctx.Updates.Available;
    /// <summary>Bannière visible : une version plus récente existe et l'utilisateur n'a pas choisi « Plus tard » (ou une opération est en cours).</summary>
    public bool HasUpdate => PendingUpdate is not null && (!_updateDismissed || _updateBusy || _installerLaunched);
    public bool UpdateIdle => !_updateBusy && !_installerLaunched;
    public string UpdateText
    {
        get
        {
            if (PendingUpdate is not { } u) return "";
            if (_installerLaunched) return Pulsar.Core.Localization.Loc.T("Installation en cours : PULSAR va se fermer puis se rouvrir tout seul.");
            if (_updateBusy) return Pulsar.Core.Localization.Loc.F("Téléchargement de la mise à jour {0}… {1} %", u.Version, (int)(_updateProgress * 100));
            var text = Pulsar.Core.Localization.Loc.F("Nouvelle version {0} disponible (vous avez la {1}).", u.Version, Services.UpdateService.CurrentVersion);
            return _updateError is null ? text : text + " " + Pulsar.Core.Localization.Loc.T(_updateError);
        }
    }
    public string UpdateButtonText => PendingUpdate?.Sha256.Length == 64
        ? (_updateError is null ? "Installer maintenant" : "Réessayer")
        : "Ouvrir la page de téléchargement";

    private void RefreshUpdate()
    {
        OnPropertyChanged(nameof(HasUpdate)); OnPropertyChanged(nameof(UpdateIdle));
        OnPropertyChanged(nameof(UpdateText)); OnPropertyChanged(nameof(UpdateButtonText));
    }

    private async Task InstallUpdateAsync()
    {
        if (PendingUpdate is not { } info || _updateBusy || _installerLaunched) return;
        if (info.Sha256.Length != 64)
        {
            // Empreinte inconnue : on n'installe rien automatiquement, la page de téléchargement du site s'ouvre.
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_ctx.License.Config.Url("/")) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { App.Log("Ouverture du site : " + ex.Message); }
            return;
        }
        _updateBusy = true; _updateError = null; _updateProgress = 0; RefreshUpdate();
        var progress = new Progress<double>(p => { _updateProgress = p; OnPropertyChanged(nameof(UpdateText)); });
        try
        {
            if (await _ctx.Updates.DownloadAndInstallAsync(info, progress))
            {
                _installerLaunched = true; _updateBusy = false; RefreshUpdate();
                // Laisse l'installateur démarrer, puis ferme PULSAR (il se relance seul à la fin de l'installation).
                await Task.Delay(1500);
                App.Quit();
                return;
            }
        }
        catch (Services.UpdateService.UpdateException ex) { _updateError = ex.Message; }
        catch (Exception ex) { App.Log("Mise à jour : " + ex); _updateError = "La mise à jour a échoué. Réessayez plus tard."; }
        _updateBusy = false; RefreshUpdate();
    }

    private void Notify(string text)
    {
        _lastNotification = DateTimeOffset.Now;
        Notification = text;
    }
}
