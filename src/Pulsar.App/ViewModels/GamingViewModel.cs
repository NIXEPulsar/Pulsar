using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Windows.Input;
using System.Windows.Threading;
using Pulsar.App.Services;
using Pulsar.Core.Analysis;
using Pulsar.Core.Gaming;
using Pulsar.Core.Models;
using Pulsar.Core.Optimization;
using Pulsar.Core.Settings;

namespace Pulsar.App.ViewModels;

public sealed class GameItemViewModel : ViewModelBase
{
    private RunningGame? _running;

    private System.Windows.Media.ImageSource? _cover;
    private bool _favorite;
    private GameProfileKind _profile;
    private DateTimeOffset? _last;

    public GameItemViewModel(DetectedGame game, LibraryUserData? data = null)
    {
        Game = game;
        if (data is not null) SyncFrom(data);
    }

    public void SyncFrom(LibraryUserData data)
    {
        _favorite = data.Favorites.Contains(Game.Id);
        _profile = data.ProfileOf(Game.Id);
        _last = data.LastLaunchOf(Game.Id);
        OnPropertyChanged(nameof(IsFavorite)); OnPropertyChanged(nameof(Star)); OnPropertyChanged(nameof(ProfileLabel)); OnPropertyChanged(nameof(LastLaunchText));
    }

    public bool IsFavorite => _favorite;
    public string Star => _favorite ? "★" : "☆";
    public string ProfileLabel => GameProfiles.Label(_profile);
    public string LastLaunchText => _last is { } d ? "Dernier lancement : " + d.LocalDateTime.ToString("g") : "Jamais lancé depuis PULSAR";
    public string Initial => string.IsNullOrEmpty(Game.Name) ? "?" : Game.Name[..1].ToUpperInvariant();
    public string InstallPath => Game.InstallDirectory ?? "Chemin inconnu";
    public bool HasCover => _cover is not null;
    public bool NoCover => _cover is null;
    public System.Windows.Media.ImageSource? Cover { get => _cover; private set { if (Set(ref _cover, value)) { OnPropertyChanged(nameof(HasCover)); OnPropertyChanged(nameof(NoCover)); } } }

    /// <summary>Jaquette : cache local d'abord, sinon téléchargement d'une image publique ; aucune jaquette inventée sinon (initiale affichée).</summary>
    public async Task LoadCoverAsync()
    {
        try
        {
            var f = GameLibraryService.CachedCover(Game.Id) ?? await GameLibraryService.FetchCoverAsync(Game.Id, Game.CoverUrl, Game.Name);
            if (f is null) return;
            var bi = new System.Windows.Media.Imaging.BitmapImage();
            bi.BeginInit();
            bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bi.DecodePixelWidth = 340;
            bi.UriSource = new Uri(f);
            bi.EndInit();
            bi.Freeze();
            Cover = bi;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or UriFormatException or System.Runtime.InteropServices.COMException)
        {
            App.Log("Jaquette illisible pour " + Game.Name + " : " + ex.Message);
        }
    }

    public DetectedGame Game { get; }
    public string Name => Game.Name;
    public RunningGame? Running
    {
        get => _running;
        set { if (Set(ref _running, value)) { OnPropertyChanged(nameof(IsRunning)); OnPropertyChanged(nameof(StatusText)); } }
    }
    public bool IsRunning => _running is not null;
    public string StatusText => IsRunning ? "En cours" : Game.Installed ? "Installé" : "Introuvable";
    public string SourceText => Game.Installed ? Game.Source : "Profil PULSAR";
    public string Advice => KnownGames.All.FirstOrDefault(k => k.Id == Game.Id)?.Advice
                            ?? "Profil générique : PULSAR mesure ce jeu sans aucune modification de ses fichiers.";
}

/// <summary>Une carte « option de performance » de la page d'un jeu : ce que PULSAR fera à chaque lancement.</summary>
public sealed class ProfileCardViewModel : ViewModelBase
{
    private bool _selected;
    public ProfileCardViewModel(GameProfileKind kind, string title, string description, IReadOnlyList<string> lines, bool selected)
    { Kind = kind; Title = title; Description = description; Lines = lines; _selected = selected; }
    public GameProfileKind Kind { get; }
    public string Title { get; }
    public string Description { get; }
    public IReadOnlyList<string> Lines { get; }
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
}

public sealed class GamingViewModel : PageViewModel
{
    private readonly PulsarContext _ctx;
    private readonly DispatcherTimer _runningTimer;
    private GameItemViewModel? _selected;
    private bool _scanned, _scanning, _moveMode, _busy;
    private IReadOnlyList<DetectedGame> _all = Array.Empty<DetectedGame>();
    private string _search = "";
    private ChoiceGroup _filterChoice = null!, _sortChoice = null!, _gameProfileChoice = null!;
    private bool _launching;
    private string _launchText = "";
    private string _scanNote = "";
    private string _fpsStatus;
    private string _message = "";
    private ChoiceGroup _gameOverlayChoice;
    private string _fpsText = "N/A", _frametimeText = "N/A", _lowText = "N/A", _maxText = "N/A", _sessionText = "Aucune mesure.";
    private string _cpuText = "N/A", _gpuText = "N/A", _ramText = "N/A", _vramText = "N/A";

    public GamingViewModel(PulsarContext ctx, string title, string icon, string description)
        : base(title, icon, description, ImplementationState.Implemented)
    {
        _ctx = ctx;
        _fpsStatus = ctx.Fps.Status;
        _gameOverlayChoice = new ChoiceGroup(Array.Empty<(string, object)>(), null);

        PrepareGamingModeCommand = new RelayCommand(_ => _ = RunGamingModeAsync(prepare: true), _ => !_busy);
        UndoGamingModeCommand = new RelayCommand(_ => _ = RunGamingModeAsync(prepare: false), _ => !_busy);
        BottleneckCommand = new RelayCommand(_ => AnalyzeBottleneck());
        ClearSessionsCommand = new RelayCommand(_ => ClearSessions());
        SelfTestCommand = new RelayCommand(_ => _ = SelfTestAsync(), _ => !_selfTesting && !_ctx.Fps.IsRunning);
        CopyDiagnosticCommand = new RelayCommand(_ => CopyDiagnostic());
        RefreshOtherCommand = new RelayCommand(_ => _ = RefreshOtherAsync());
        MeasureOtherCommand = new RelayCommand(_ => _ = MeasureOtherAsync(), _ => _otherChoice.SelectedValue is string && !_busy);
        ScanCommand = new RelayCommand(_ => _ = ScanAsync(), _ => !_scanning);
        OpenGameCommand = new RelayCommand(p => { if (p is GameItemViewModel g) { SelectedGame = g; IsDetailOpen = true; } });
        BackCommand = new RelayCommand(_ => IsDetailOpen = false);
        ChooseCoverCommand = new RelayCommand(_ => _ = ChooseCoverAsync(), _ => SelectedGame is not null);
        SelectProfileCommand = new RelayCommand(p => { if (p is not ProfileCardViewModel c) return; if (!RequirePremium("Les profils de performance")) return; _gameProfileChoice.Select(c.Kind); });
        UpgradeCommand = new RelayCommand(_ => _ctx.NavigateTo?.Invoke(PulsarContext.StoreTitle));
        _ctx.License.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => OnPropertyChanged(nameof(IsDemo))));
        _ctx.OverlayTrialExpired += OnTrialExpired;
        ToggleFavoriteCommand = new RelayCommand(p => ToggleFavorite(p as GameItemViewModel ?? SelectedGame));
        RemoveGameCommand = new RelayCommand(_ => RemoveSelected(), _ => SelectedGame is not null);
        AddManualCommand = new RelayCommand(_ => AddManual());
        LaunchCommand = new RelayCommand(_ => _ = LaunchAsync(optimize: true), _ => SelectedGame is { } g && CanLaunch(g) && !_launching);
        LaunchDirectCommand = new RelayCommand(_ => _ = LaunchAsync(optimize: false), _ => SelectedGame is { } g && CanLaunch(g) && !_launching);
        _filterChoice = new ChoiceGroup(new (string, object)[] { ("Tous", LibraryFilter.All), ("Installés", LibraryFilter.Installed), ("Favoris", LibraryFilter.Favorites), ("Introuvables", LibraryFilter.NotFound) }, LibraryFilter.All);
        _filterChoice.Changed += _ => ApplyView();
        _sortChoice = new ChoiceGroup(new (string, object)[] { ("A → Z", LibrarySort.Name), ("Dernier lancement", LibrarySort.LastLaunch) }, LibrarySort.Name);
        _sortChoice.Changed += _ => ApplyView();
        MeasureCommand = new RelayCommand(_ => _ = MeasureAsync(), _ => SelectedGame?.IsRunning == true && !_busy);
        StopCommand = new RelayCommand(_ => StopMeasure(), _ => _ctx.Fps.IsRunning);
        ToggleOverlayCommand = new RelayCommand(_ => _ctx.Overlay.Toggle());
        MoveModeCommand = new RelayCommand(_ => { MoveMode = !MoveMode; });
        ResetPositionCommand = new RelayCommand(_ => _ctx.Overlay.ResetPosition());
        GpuPreferenceCommand = new RelayCommand(_ => _ = ApplyGpuPreferenceAsync(), _ => SelectedGame is not null && !_busy);
        NewProfileCommand = new RelayCommand(_ => NewProfile());
        DeleteProfileCommand = new RelayCommand(_ => DeleteProfile(), _ => _ctx.Settings.Current.OverlayProfiles.Count > 1);
        OpacityUpCommand = new RelayCommand(_ => Edit(p => p.Opacity += 0.1));
        OpacityDownCommand = new RelayCommand(_ => Edit(p => p.Opacity -= 0.1));
        ScaleUpCommand = new RelayCommand(_ => Edit(p => p.Scale += 0.1));
        ScaleDownCommand = new RelayCommand(_ => Edit(p => p.Scale -= 0.1));

        RebuildProfileChoices();

        _ctx.Fps.Updated += OnFps;
        _ctx.Fps.Stopped += SaveSession;
        _ctx.Fps.DiagnosisChanged += OnDiagnosis;
        OnDiagnosis(_ctx.Fps.Diagnosis);
        _ctx.Fps.Started += () => { BeginSession(_ctx.Overlay.GameName ?? _ctx.Fps.TargetProcess ?? "", _ctx.Fps.TargetProcess ?? ""); _runningTimer.Start(); };
        LoadSessions();
        _ctx.Fps.StatusChanged += s => { FpsStatus = s; };
        _ctx.Overlay.VisibilityChanged += () => { OnPropertyChanged(nameof(OverlayVisible)); OnPropertyChanged(nameof(OverlayButtonText)); };
        _ctx.Overlay.HotkeyStatusChanged += s => OnPropertyChanged(nameof(HotkeyStatus));
        _ctx.Monitoring.Updated += OnSensors;

        _runningTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _runningTimer.Tick += (_, _) => RefreshRunning();
    }

    public ObservableCollection<GameItemViewModel> Games { get; } = new();
    public ObservableCollection<string> LaunchSteps { get; } = new();
    public ICommand ToggleFavoriteCommand { get; }
    public ICommand OpenGameCommand { get; }
    public ICommand BackCommand { get; }
    public ICommand ChooseCoverCommand { get; }

    private async Task ChooseCoverAsync()
    {
        if (SelectedGame is not { } g) return;
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choisir une image pour ce jeu", Filter = "Image (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dlg.ShowDialog() != true) return;
        if (!GameLibraryService.SetCustomCover(g.Game.Id, dlg.FileName)) { Message = "Image refusée : choisissez un fichier PNG, JPG ou BMP de moins de 20 Mo."; return; }
        await g.LoadCoverAsync();
        Message = $"Image de « {g.Name} » mise à jour.";
    }
    public ICommand SelectProfileCommand { get; }
    public ObservableCollection<ProfileCardViewModel> ProfileCards { get; } = new();

    private bool _detailOpen;
    /// <summary>Vrai : la page d'un jeu est ouverte ; faux : la bibliothèque (grille de jaquettes) est affichée.</summary>
    public bool IsDetailOpen { get => _detailOpen; set { if (Set(ref _detailOpen, value)) OnPropertyChanged(nameof(IsLibraryOpen)); } }
    public bool IsLibraryOpen => !_detailOpen;
    public bool HasNoGames => Games.Count == 0;
    public string LibraryCountText => Games.Count == 1 ? Pulsar.Core.Localization.Loc.T("1 jeu") : Pulsar.Core.Localization.Loc.F("{0} jeux", Games.Count);
    public ICommand RemoveGameCommand { get; }
    public ICommand AddManualCommand { get; }
    public ICommand LaunchCommand { get; }
    public ICommand LaunchDirectCommand { get; }
    public ChoiceGroup FilterChoice => _filterChoice;
    public ChoiceGroup SortChoice => _sortChoice;
    public ChoiceGroup GameProfileChoice => _gameProfileChoice;
    public string GameProfileHelp => SelectedGame is { } g ? GameProfiles.Describe(_ctx.Library.Data.ProfileOf(g.Game.Id)) : "";
    public string LaunchText { get => _launchText; private set => Set(ref _launchText, value); }
    public bool IsLaunching => _launching;
    public string PcStatusText => GameLauncher.PcStatus();
    public string SearchText
    {
        get => _search;
        set { if (Set(ref _search, value)) ApplyView(); }
    }

    private static bool CanLaunch(GameItemViewModel g) => g.Game.Installed && (g.Game.LaunchUri is not null || g.Game.ExePath is not null) && !g.IsRunning;

    /// <summary>Reconstruit la liste affichée : fusion avec les ajouts manuels, retrait des jeux masqués, recherche, filtre, tri, favoris en tête.</summary>
    private void ApplyView()
    {
        var data = _ctx.Library.Data;
        var merged = GameLibrary.Merge(_all, data, File.Exists);
        var view = GameLibrary.Apply(merged, data, _search,
            _filterChoice.SelectedValue is LibraryFilter f ? f : LibraryFilter.All,
            _sortChoice.SelectedValue is LibrarySort so ? so : LibrarySort.Name);
        var keep = _selected?.Game.Id;
        var old = Games.ToDictionary(g => g.Game.Id);
        Games.Clear();
        foreach (var g in view)
        {
            if (old.TryGetValue(g.Id, out var item)) { item.SyncFrom(data); Games.Add(item); }
            else { var n = new GameItemViewModel(g, data); Games.Add(n); _ = n.LoadCoverAsync(); }
        }
        SelectedGame = Games.FirstOrDefault(g => g.Game.Id == keep) ?? Games.FirstOrDefault(g => g.Game.Installed) ?? Games.FirstOrDefault();
        if (_detailOpen && (keep is null || SelectedGame?.Game.Id != keep)) IsDetailOpen = false;
        OnPropertyChanged(nameof(HasNoGames)); OnPropertyChanged(nameof(LibraryCountText));
        RefreshRunning();
    }

    private void ToggleFavorite(GameItemViewModel? g)
    {
        if (g is null) return;
        var fav = _ctx.Library.Data.Favorites;
        if (!fav.Remove(g.Game.Id)) fav.Add(g.Game.Id);
        _ctx.Library.Save();
        ApplyView();
    }

    private void RemoveSelected()
    {
        if (SelectedGame is not { } g) return;
        if (!_ctx.Confirm("Retirer de la bibliothèque",
                $"Retirer « {g.Name} » de la bibliothèque PULSAR ?\n\nLe jeu n'est PAS désinstallé et aucun fichier n'est supprimé."))
            return;
        _ctx.Library.Data.Hidden.Add(g.Game.Id);
        _ctx.Library.Data.Manual.RemoveAll(m => LibraryUserData.ManualId(m.ExePath) == g.Game.Id);
        _ctx.Library.Save();
        IsDetailOpen = false;
        ApplyView();
        Message = $"« {g.Name} » retiré de la bibliothèque (le jeu reste installé).";
    }

    private void AddManual()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choisir l'exécutable du jeu", Filter = "Programme (*.exe)|*.exe" };
        if (dlg.ShowDialog() != true) return;
        var exe = dlg.FileName;
        var name = Path.GetFileNameWithoutExtension(exe);
        var data = _ctx.Library.Data;
        data.Manual.RemoveAll(m => m.ExePath.Equals(exe, StringComparison.OrdinalIgnoreCase));
        data.Manual.Add(new ManualGame(name, exe));
        data.Hidden.Remove(LibraryUserData.ManualId(exe));
        _ctx.Library.Save();
        ApplyView();
        Message = $"« {name} » ajouté à la bibliothèque.";
    }

    private void RebuildGameProfileChoice()
    {
        var current = SelectedGame is { } g ? _ctx.Library.Data.ProfileOf(g.Game.Id) : GameProfileKind.Balanced;
        _gameProfileChoice = new ChoiceGroup(new (string, object)[]
        {
            ("Performance", GameProfileKind.Performance), ("Équilibré", GameProfileKind.Balanced),
            ("Qualité", GameProfileKind.Quality), ("Personnalisé", GameProfileKind.Custom),
        }, current);
        _gameProfileChoice.Changed += v =>
        {
            if (SelectedGame is not { } sel || v is not GameProfileKind k) return;
            _ctx.Library.Data.Profiles[sel.Game.Id] = k;
            _ctx.Library.Save();
            sel.SyncFrom(_ctx.Library.Data);
            foreach (var c in ProfileCards) c.IsSelected = c.Kind == k;
            OnPropertyChanged(nameof(GameProfileHelp));
            OnPropertyChanged(nameof(CustomVisible));
        };
        RebuildProfileCards(current);
        OnPropertyChanged(nameof(GameProfileChoice)); OnPropertyChanged(nameof(GameProfileHelp)); OnPropertyChanged(nameof(CustomVisible));
        OnPropertyChanged(nameof(CustomPrepare)); OnPropertyChanged(nameof(CustomOverlay)); OnPropertyChanged(nameof(CustomFps));
    }

    private void RebuildProfileCards(GameProfileKind current)
    {
        static string Line(bool on, string what) => (on ? "✓ " : "– ") + what;
        IReadOnlyList<string> Lines(GameProfileKind k)
        {
            if (k == GameProfileKind.Custom) return new[] { "Vous choisissez chaque option ci-dessous" };
            var f = GameProfiles.For(k, null);
            return new[] { Line(f.PrepareWindows, f.PrepareWindows ? "Mode Gaming (confirmé, annulable)" : "Windows reste inchangé"),
                           Line(f.ShowOverlay, f.ShowOverlay ? "Overlay affiché" : "Pas d'overlay"),
                           Line(f.MeasureFps, f.MeasureFps ? "Mesure des FPS" : "Pas de mesure des FPS"),
                           Line(GameProfiles.RaisesPriority(k), GameProfiles.RaisesPriority(k) ? "Priorité élevée du jeu pendant la partie" : "Priorité du jeu inchangée") };
        }
        ProfileCards.Clear();
        foreach (var (k, title) in new[] { (GameProfileKind.Performance, "Performance maximale"), (GameProfileKind.Balanced, "Équilibré"),
                                           (GameProfileKind.Quality, "Qualité graphique"), (GameProfileKind.Custom, "Personnalisé") })
            ProfileCards.Add(new ProfileCardViewModel(k, title, GameProfiles.Describe(k), Lines(k), k == current));
    }

    public bool CustomVisible => SelectedGame is { } g && _ctx.Library.Data.ProfileOf(g.Game.Id) == GameProfileKind.Custom;
    private ProfileFlags CustomNow => SelectedGame is { } g ? _ctx.Library.Data.FlagsOf(g.Game.Id) : new(false, false, true);
    private void SetCustom(Func<ProfileFlags, ProfileFlags> f)
    {
        if (SelectedGame is not { } g) return;
        _ctx.Library.Data.CustomFlags[g.Game.Id] = f(CustomNow);
        _ctx.Library.Save();
    }
    public bool CustomPrepare { get => CustomNow.PrepareWindows; set { SetCustom(c => c with { PrepareWindows = value }); OnPropertyChanged(); } }
    public bool CustomOverlay { get => CustomNow.ShowOverlay; set { SetCustom(c => c with { ShowOverlay = value }); OnPropertyChanged(); } }
    public bool CustomFps { get => CustomNow.MeasureFps; set { SetCustom(c => c with { MeasureFps = value }); OnPropertyChanged(); } }

    public bool IsDemo => !_ctx.License.IsPremium;
    public ICommand UpgradeCommand { get; }

    /// <summary>En démo : explique ce qui est réservé à Premium (message + page boutique) et refuse. Retourne vrai si Premium.</summary>
    private bool RequirePremium(string what)
    {
        if (_ctx.License.IsPremium) return true;
        Message = Pulsar.Core.Localization.Loc.F("{0} sont réservés à PULSAR Premium. Vous pouvez lancer le jeu sans optimisation.", what);
        return false;
    }

    private void OnTrialExpired()
    {
        Message = "Les 10 minutes d'essai de la mesure FPS et de l'overlay sont terminées. PULSAR Premium les débloque sans limite.";
        StopMeasure();
    }

    private async Task LaunchAsync(bool optimize)
    {
        if (SelectedGame is not { } g) return;
        if (optimize && !RequirePremium("Le lancement optimisé et les profils")) return;
        _launching = true; OnPropertyChanged(nameof(IsLaunching));
        LaunchSteps.Clear();
        LaunchText = "Lancement en cours…";
        try
        {
            LaunchText = await _ctx.Launcher.LaunchAsync(g.Game, optimize, s => LaunchSteps.Add(s));
            ApplyView();
        }
        finally { _launching = false; OnPropertyChanged(nameof(IsLaunching)); CommandManager.InvalidateRequerySuggested(); }
    }
    public ChoiceGroup ProfileChoice { get; private set; } = null!;
    public ChoiceGroup PositionChoice { get; private set; } = null!;
    public ChoiceGroup ColorChoice { get; private set; } = null!;

    public ICommand ScanCommand { get; }
    public ICommand MeasureCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand ToggleOverlayCommand { get; }
    public ICommand MoveModeCommand { get; }
    public ICommand ResetPositionCommand { get; }
    public ICommand GpuPreferenceCommand { get; }
    public ICommand NewProfileCommand { get; }
    public ICommand DeleteProfileCommand { get; }
    public ICommand OpacityUpCommand { get; }
    public ICommand OpacityDownCommand { get; }
    public ICommand ScaleUpCommand { get; }
    public ICommand ScaleDownCommand { get; }

    public GameItemViewModel? SelectedGame
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            OnPropertyChanged(nameof(HasSelection));
            RebuildGameProfileChoice();
            RebuildGameOverlayChoice();
            RefreshAdvice();
        }
    }
    public bool HasSelection => _selected is not null;

    public string ScanNote { get => _scanNote; private set => Set(ref _scanNote, value); }
    private string _minFpsText = "N/A", _pointOneText = "N/A (≥ 1000 images requises)";
    public string MinFpsText { get => _minFpsText; private set => Set(ref _minFpsText, value); }
    public string PointOneText { get => _pointOneText; private set => Set(ref _pointOneText, value); }
    public string FpsStatus { get => _fpsStatus; private set => Set(ref _fpsStatus, value); }
    public string Message { get => _message; private set => Set(ref _message, value); }
    public bool IsScanning => _scanning;
    public string AdminNote => "La mesure des FPS utilise les événements Windows (ETW) et demande l'autorisation administrateur (UAC) à chaque démarrage de mesure. Aucune DLL n'est injectée dans le jeu.";
    public string PresentMonNote => PresentMonTool.IsEmbedded
        ? $"Outil de mesure : PresentMon {PresentMonTool.Version} (Intel, licence MIT), vérifié par empreinte SHA-256."
        : "Outil de mesure FPS (PresentMon) absent de cette compilation : les FPS sont « Non disponibles ».";
    public string OverlayLimitNote => "Limite : l'overlay est une fenêtre indépendante ; elle n'apparaît pas par-dessus un jeu en plein écran exclusif. Utilisez le mode fenêtré sans bordure.";

    // ---- Mesure d'un programme quelconque (jeu non reconnu, émulateur, lanceur...) ----
    private string? _otherTarget;
    private ChoiceGroup _otherChoice = new(Array.Empty<(string, object)>(), null);
    private string _otherNote = "Aucun programme listé : cliquez sur « Actualiser la liste » avec votre jeu ouvert.";
    public ICommand RefreshOtherCommand { get; }
    public ICommand MeasureOtherCommand { get; }
    public ChoiceGroup OtherChoice { get => _otherChoice; private set => Set(ref _otherChoice, value); }
    public string OtherNote { get => _otherNote; private set => Set(ref _otherNote, value); }

    private async Task RefreshOtherAsync()
    {
        var names = await Task.Run(() =>
        {
            var list = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in System.Diagnostics.Process.GetProcesses())
            {
                try
                {
                    if (p.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(p.MainWindowTitle)) continue;
                    var exe = p.ProcessName + ".exe";
                    if (p.Id == Environment.ProcessId || !FpsCaptureService.IsValidProcessName(exe)) continue;
                    if (GameDetectionService.IsProtectedSystemProcess(exe)) continue;
                    list.Add(exe);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                finally { p.Dispose(); }
            }
            return list.ToList();
        });
        OtherChoice = new ChoiceGroup(names.Select(n => (n, (object)n)), null);
        OtherChoice.Changed += _ => CommandManager.InvalidateRequerySuggested();
        OtherNote = names.Count == 0 ? "Aucun programme avec fenêtre trouvé." : "Choisissez le programme à mesurer puis cliquez sur « Mesurer ce programme ».";
    }

    private async Task MeasureOtherAsync()
    {
        if (_otherChoice.SelectedValue is not string exe) return;
        _busy = true;
        try
        {
            if (await _ctx.Fps.StartAsync(exe))
            {
                _otherTarget = exe;
                _ctx.Overlay.GameName = exe;
                BeginSession(exe, exe);
                SessionText = "Mesure démarrée : les statistiques de session s'affichent dès les premières images.";
                Message = $"Mesure FPS de {exe} lancée. Affichez l'overlay avec le bouton ou le raccourci {_ctx.Settings.Current.OverlayHotkey}.";
                _runningTimer.Start();
            }
            else Message = _ctx.Fps.Status;
        }
        finally { _busy = false; CommandManager.InvalidateRequerySuggested(); }
    }

    public ChoiceGroup GameOverlayChoice { get => _gameOverlayChoice; private set => Set(ref _gameOverlayChoice, value); }

    public string FpsText { get => _fpsText; private set => Set(ref _fpsText, value); }
    public string FrametimeText { get => _frametimeText; private set => Set(ref _frametimeText, value); }
    public string LowText { get => _lowText; private set => Set(ref _lowText, value); }
    public string MaxText { get => _maxText; private set => Set(ref _maxText, value); }
    public string SessionText { get => _sessionText; private set => Set(ref _sessionText, value); }
    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    public string GpuText { get => _gpuText; private set => Set(ref _gpuText, value); }
    public string RamText { get => _ramText; private set => Set(ref _ramText, value); }
    public string VramText { get => _vramText; private set => Set(ref _vramText, value); }

    // ---- Overlay ----
    public bool OverlayVisible => _ctx.Overlay.IsVisible;
    public string OverlayButtonText => _ctx.Overlay.IsVisible ? "Masquer l'overlay" : "Afficher l'overlay";
    public string HotkeyStatus => _ctx.Overlay.HotkeyStatus;
    public bool MoveMode
    {
        get => _moveMode;
        private set { if (Set(ref _moveMode, value)) { _ctx.Overlay.SetMoveMode(value); OnPropertyChanged(nameof(MoveModeText)); OnPropertyChanged(nameof(OverlayVisible)); OnPropertyChanged(nameof(OverlayButtonText)); } }
    }
    public string MoveModeText => _moveMode ? "Terminer le déplacement" : "Déplacer l'overlay";
    public string OpacityText => $"Opacité {ActiveProfile.Opacity * 100:0} %";
    public string ScaleText => $"Taille {ActiveProfile.Scale * 100:0} %";

    private OverlayProfile ActiveProfile => _ctx.Overlay.ActiveProfile;

    public bool ShowFps { get => ActiveProfile.ShowFps; set => Edit(p => p.ShowFps = value); }
    public bool ShowFrametime { get => ActiveProfile.ShowFrametime; set => Edit(p => p.ShowFrametime = value); }
    public bool ShowLow { get => ActiveProfile.ShowOnePercentLow; set => Edit(p => p.ShowOnePercentLow = value); }
    public bool ShowCpu { get => ActiveProfile.ShowCpu; set => Edit(p => p.ShowCpu = value); }
    public bool ShowGpu { get => ActiveProfile.ShowGpu; set => Edit(p => p.ShowGpu = value); }
    public bool ShowRam { get => ActiveProfile.ShowRam; set => Edit(p => p.ShowRam = value); }
    public bool ShowVram { get => ActiveProfile.ShowVram; set => Edit(p => p.ShowVram = value); }
    public bool ShowBackground { get => ActiveProfile.ShowBackground; set => Edit(p => p.ShowBackground = value); }
    public bool ShowAvgFps { get => ActiveProfile.ShowAvgFps; set => Edit(p => p.ShowAvgFps = value); }
    public bool ShowMinFps { get => ActiveProfile.ShowMinFps; set => Edit(p => p.ShowMinFps = value); }
    public bool ShowPointOneLow { get => ActiveProfile.ShowPointOneLow; set => Edit(p => p.ShowPointOneLow = value); }
    public bool ShowCpuFreq { get => ActiveProfile.ShowCpuFreq; set => Edit(p => p.ShowCpuFreq = value); }
    public bool ShowGpuFreq { get => ActiveProfile.ShowGpuFreq; set => Edit(p => p.ShowGpuFreq = value); }
    public bool ShowSession { get => ActiveProfile.ShowSession; set => Edit(p => p.ShowSession = value); }

    private ChoiceGroup? _layoutChoice;
    public ChoiceGroup LayoutChoice
    {
        get
        {
            if (_layoutChoice is not null) return _layoutChoice;
            _layoutChoice = new ChoiceGroup(new (string, object)[]
            {
                ("Verticale", OverlayProfile.LayoutVertical), ("Horizontale", OverlayProfile.LayoutHorizontal), ("Minimale (FPS)", OverlayProfile.LayoutMinimal),
            }, ActiveProfile.Layout);
            _layoutChoice.Changed += v => Edit(p => p.Layout = (string)v);
            return _layoutChoice;
        }
    }

    private System.Windows.UIElement? _preview;
    /// <summary>Aperçu : même rendu que l'overlay en jeu, avec les capteurs réels du moment. Les FPS affichent N/A tant qu'aucune mesure n'est active.</summary>
    public System.Windows.UIElement? OverlayPreview { get => _preview; private set => Set(ref _preview, value); }
    public string OverlayPreviewNote => "Aperçu en direct : valeurs réelles des capteurs ; les FPS n'apparaissent que pendant une mesure (sinon N/A).";
    private void RefreshPreview() =>
        OverlayPreview = OverlayRenderer.Build(ActiveProfile, _ctx.Monitoring.Latest, _ctx.Overlay.LastFps, _ctx.Overlay.GameName, _ctx.Overlay.SessionElapsed);

    public string OverlayMethodText
    {
        get
        {
            var rtss = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "RivaTuner Statistics Server", "RTSS.exe"));
            return "Méthode utilisée : fenêtre transparente toujours au-dessus (sans injection dans le jeu) + mesure des FPS par PresentMon (événements Windows ETW). " +
                   (rtss ? "RTSS est installé sur ce PC mais PULSAR ne l'utilise pas : cette intégration n'est pas implémentée (RTSS ne peut pas être redistribué sans l'accord de son auteur). " : "") +
                   "Plein écran exclusif : l'overlay peut être masqué par Windows, passez le jeu en mode fenêtré sans bordure.";
        }
    }

    private void Edit(Action<OverlayProfile> change)
    {
        change(ActiveProfile);
        ActiveProfile.Normalize();
        Save();
        _ctx.Overlay.Refresh();
        foreach (var n in new[] { nameof(ShowFps), nameof(ShowFrametime), nameof(ShowLow), nameof(ShowCpu), nameof(ShowGpu),
                                  nameof(ShowRam), nameof(ShowVram), nameof(ShowBackground), nameof(OpacityText), nameof(ScaleText),
                                  nameof(ShowAvgFps), nameof(ShowMinFps), nameof(ShowPointOneLow), nameof(ShowCpuFreq), nameof(ShowGpuFreq), nameof(ShowSession) })
            OnPropertyChanged(n);
        RefreshPreview();
    }

    private void Save()
    {
        try { _ctx.Settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.Log("Enregistrement des réglages : " + ex.Message);
            Message = "Impossible d'enregistrer les réglages : " + ex.Message;
        }
    }

    private void RebuildProfileChoices()
    {
        var s = _ctx.Settings.Current;
        ProfileChoice = new ChoiceGroup(s.OverlayProfiles.Select(p => (p.Name, (object)p.Name)), s.ActiveOverlayProfile);
        ProfileChoice.Changed += v =>
        {
            s.ActiveOverlayProfile = (string)v;
            Save();
            _ctx.Overlay.Refresh();
            RefreshProfileBindings();
        };
        PositionChoice = new ChoiceGroup(new (string, object)[]
            { ("Haut gauche", "TopLeft"), ("Haut droite", "TopRight"), ("Bas gauche", "BottomLeft"), ("Bas droite", "BottomRight") },
            ActiveProfile.Position);
        PositionChoice.Changed += v => { Edit(p => { p.Position = (string)v; p.Left = null; p.Top = null; }); };
        ColorChoice = new ChoiceGroup(new (string, object)[]
            { ("Cyan", "#00E5FF"), ("Vert", "#39FF88"), ("Orange", "#FFB454"), ("Rouge", "#FF5C6C"), ("Blanc", "#FFFFFF") },
            ActiveProfile.AccentColor);
        ColorChoice.Changed += v => Edit(p => p.AccentColor = (string)v);
        OnPropertyChanged(nameof(ProfileChoice)); OnPropertyChanged(nameof(PositionChoice)); OnPropertyChanged(nameof(ColorChoice));
        RebuildGameOverlayChoice();
    }

    private void RefreshProfileBindings()
    {
        PositionChoice.SetSilently(ActiveProfile.Position);
        ColorChoice.SetSilently(ActiveProfile.AccentColor);
        _layoutChoice = null; OnPropertyChanged(nameof(LayoutChoice));
        Edit(_ => { });
    }

    private void NewProfile()
    {
        var s = _ctx.Settings.Current;
        var n = 2;
        while (s.OverlayProfiles.Any(p => p.Name == $"Profil {n}")) n++;
        var copy = new OverlayProfile
        {
            Name = $"Profil {n}", Opacity = ActiveProfile.Opacity, Scale = ActiveProfile.Scale, ShowBackground = ActiveProfile.ShowBackground,
            AccentColor = ActiveProfile.AccentColor, Position = ActiveProfile.Position, ShowFps = ActiveProfile.ShowFps,
            ShowFrametime = ActiveProfile.ShowFrametime, ShowOnePercentLow = ActiveProfile.ShowOnePercentLow, ShowCpu = ActiveProfile.ShowCpu,
            ShowGpu = ActiveProfile.ShowGpu, ShowRam = ActiveProfile.ShowRam, ShowVram = ActiveProfile.ShowVram,
            Layout = ActiveProfile.Layout, ShowAvgFps = ActiveProfile.ShowAvgFps, ShowMinFps = ActiveProfile.ShowMinFps, ShowPointOneLow = ActiveProfile.ShowPointOneLow,
            ShowCpuFreq = ActiveProfile.ShowCpuFreq, ShowGpuFreq = ActiveProfile.ShowGpuFreq, ShowSession = ActiveProfile.ShowSession,
        };
        s.OverlayProfiles.Add(copy);
        s.ActiveOverlayProfile = copy.Name;
        Save();
        RebuildProfileChoices();
        _ctx.Overlay.Refresh();
        Edit(_ => { });
        Message = $"Profil « {copy.Name} » créé à partir du profil précédent.";
    }

    private void DeleteProfile()
    {
        var s = _ctx.Settings.Current;
        if (s.OverlayProfiles.Count <= 1) return;
        if (!_ctx.Confirm("Supprimer le profil", $"Supprimer le profil d'overlay « {s.ActiveOverlayProfile} » ?")) return;
        var name = s.ActiveOverlayProfile;
        s.OverlayProfiles.RemoveAll(p => p.Name == name);
        foreach (var g in s.GameProfiles.Where(g => g.OverlayProfile == name)) g.OverlayProfile = null;
        s.ActiveOverlayProfile = s.OverlayProfiles[0].Name;
        Save();
        RebuildProfileChoices();
        _ctx.Overlay.Refresh();
        Edit(_ => { });
        Message = $"Profil « {name} » supprimé.";
    }

    // ---- Profil par jeu ----
    private void RebuildGameOverlayChoice()
    {
        var s = _ctx.Settings.Current;
        var saved = _selected is null ? null : s.GameProfiles.FirstOrDefault(g => g.GameId == _selected.Game.Id)?.OverlayProfile;
        var items = new List<(string, object)> { ("Profil actif", "") };
        items.AddRange(s.OverlayProfiles.Select(p => (p.Name, (object)p.Name)));
        var choice = new ChoiceGroup(items, saved ?? "") { IsEnabled = _selected is not null };
        choice.Changed += v =>
        {
            if (_selected is null) return;
            var gp = s.GameProfiles.FirstOrDefault(g => g.GameId == _selected.Game.Id);
            if (gp is null) { gp = new GameProfile { GameId = _selected.Game.Id, Name = _selected.Name, ExePath = _selected.Game.ExePath }; s.GameProfiles.Add(gp); }
            gp.OverlayProfile = string.IsNullOrEmpty((string)v) ? null : (string)v;
            Save();
            Message = gp.OverlayProfile is null
                ? $"{_selected.Name} : utilise le profil d'overlay actif."
                : $"{_selected.Name} : l'overlay utilisera le profil « {gp.OverlayProfile} » pendant la mesure.";
        };
        GameOverlayChoice = choice;
    }

    // ---- Jeux ----
    protected override void OnActiveChanged()
    {
        if (IsActive)
        {
            if (!_scanned) _ = ScanAsync();
            RefreshRunning();
            _runningTimer.Start();
        }
        else if (!_ctx.Fps.IsRunning) _runningTimer.Stop();
    }

    private async Task ScanAsync()
    {
        _scanning = true; OnPropertyChanged(nameof(IsScanning));
        ScanNote = "Recherche des jeux installés…";
        try
        {
            var scan = await GameDetectionService.ScanInstalledAsync();
            _all = scan.Games;
            _scanned = true;
            var installed = scan.Games.Count(g => g.Installed);
            ScanNote = (installed == 0
                ? "Aucun jeu installé détecté (Steam, Epic Games, Riot, Ubisoft Connect, EA app, Battle.net, Rockstar, FiveM). Les profils Valorant, Fortnite et GTA restent disponibles."
                : $"{installed} jeu(x) installé(s) détecté(s) (Steam, Epic Games, Riot, Ubisoft Connect, EA app, Battle.net, Rockstar, FiveM).") +
                (scan.Notes.Count > 0 ? " " + string.Join(" ", scan.Notes) : "");
            ApplyView();
        }
        catch (Exception ex)
        {
            App.Log("Détection des jeux : " + ex);
            ScanNote = "Détection impossible : " + ex.Message;
        }
        finally { _scanning = false; OnPropertyChanged(nameof(IsScanning)); }
    }

    private bool _refreshing;

    private async void RefreshRunning()
    {
        if (Games.Count == 0 || _refreshing) return;
        _refreshing = true;
        try
        {
            var games = Games.Select(g => g.Game).ToList();
            // L'énumération des processus peut prendre des centaines de ms : jamais sur le thread de l'interface.
            var running = await Task.Run(() => GameDetectionService.FindRunning(games));
            foreach (var g in Games) g.Running = running.FirstOrDefault(r => r.Game.Id == g.Game.Id);
            OnPropertyChanged(nameof(SelectedGame));
            CommandManager.InvalidateRequerySuggested();
            if (_ctx.Fps.IsRunning && _ctx.Fps.TargetProcess is { } target && !string.Equals(target, _otherTarget, StringComparison.OrdinalIgnoreCase) &&
                !running.Any(r => r.ProcessName.Equals(target, StringComparison.OrdinalIgnoreCase)))
            {
                Message = "Le jeu mesuré s'est fermé : mesure arrêtée.";
                _ctx.OverlayTrial.Reset();
                StopMeasure();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            App.Log("Jeux en cours : " + ex.Message);
        }
        finally { _refreshing = false; }
    }

    // ---- Game Optimizer : conseils par jeu ----
    public ObservableCollection<string> AdviceLines { get; } = new();
    public string AdviceTitle { get => _adviceTitle; private set => Set(ref _adviceTitle, value); }
    private string _adviceTitle = "Conseils d'optimisation";

    private void RefreshAdvice()
    {
        AdviceLines.Clear();
        if (SelectedGame is not { } g) return;
        AdviceTitle = Pulsar.Core.Localization.Loc.F("Conseils pour {0}", g.Game.Name);
        foreach (var line in GameAdvice.For(g.Game.Id)) AdviceLines.Add(line);
    }

    // ---- Mode Gaming ----
    private string _gamingModeNote = "Prépare Windows avant de jouer : mode Jeu, capture en arrière-plan, plan d'alimentation. Détail et confirmation avant toute modification.";
    public ICommand PrepareGamingModeCommand { get; }
    public ICommand UndoGamingModeCommand { get; }
    public string GamingModeNote { get => _gamingModeNote; private set => Set(ref _gamingModeNote, value); }

    private async Task RunGamingModeAsync(bool prepare)
    {
        if (prepare && !RequirePremium("Le Mode Gaming")) return;
        _busy = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            GamingModeNote = prepare ? await _ctx.GamingMode.PrepareAsync(SelectedGame?.Game.Name) : await _ctx.GamingMode.UndoAsync();
        }
        finally { _busy = false; CommandManager.InvalidateRequerySuggested(); }
    }

    // ---- Détecteur de goulot d'étranglement ----
    public ObservableCollection<FindingViewModel> BottleneckItems { get; } = new();
    private string _bottleneckNote = "Lancez votre jeu, jouez quelques dizaines de secondes, puis cliquez sur « Analyser » : PULSAR compare la charge du processeur et de la carte graphique mesurée sur les 30 dernières secondes.";
    public ICommand BottleneckCommand { get; }
    public string BottleneckNote { get => _bottleneckNote; private set => Set(ref _bottleneckNote, value); }

    private void AnalyzeBottleneck()
    {
        var span = TimeSpan.FromSeconds(30);
        double? Avg(string key)
        {
            var v = _ctx.Monitoring.History(key).Values(span, 60).Where(x => x.HasValue).Select(x => x!.Value).ToList();
            return v.Count >= 3 ? v.Average() : null;
        }
        double? vramPct = null;
        if (_ctx.Monitoring.Latest?.VramUsedBytes.Value is { } used && _ctx.Profile?.Gpus.FirstOrDefault()?.VramTotalBytes is { } total && total > 0)
            vramPct = used / (double)total * 100;
        var sample = new LoadSample(Avg("cpu.load"), Avg("gpu.load"), Avg("ram.percent"), vramPct, Avg("cpu.temp"), Avg("gpu.temp"));
        BottleneckItems.Clear();
        foreach (var f in BottleneckDetector.Analyze(sample)) BottleneckItems.Add(new FindingViewModel(f));
        BottleneckNote = Pulsar.Core.Localization.Loc.T("Analyse faite sur les 30 dernières secondes de mesures réelles. C'est un indice : un seul cœur saturé n'apparaît pas dans la charge totale.");
    }

    // ---- Historique des sessions (FPS, températures, consommation) ----
    public ObservableCollection<string> SessionRows { get; } = new();
    public ICommand ClearSessionsCommand { get; }
    public ICommand SelfTestCommand { get; }
    public ICommand CopyDiagnosticCommand { get; }

    // ---- Chaîne de mesure FPS : jeu détecté → capture active → images reçues → FPS mesurés ----
    private string _glyphDetected = "○", _glyphCapture = "○", _glyphFrames = "○", _glyphMeasured = "○";
    private string _diagHeadline = "Aucune mesure en cours.", _diagDetail = "", _selfTestText = "";
    private bool _selfTesting;
    public string GlyphDetected { get => _glyphDetected; private set => Set(ref _glyphDetected, value); }
    public string GlyphCapture { get => _glyphCapture; private set => Set(ref _glyphCapture, value); }
    public string GlyphFrames { get => _glyphFrames; private set => Set(ref _glyphFrames, value); }
    public string GlyphMeasured { get => _glyphMeasured; private set => Set(ref _glyphMeasured, value); }
    public string DiagHeadline { get => _diagHeadline; private set => Set(ref _diagHeadline, value); }
    public string DiagDetail { get => _diagDetail; private set => Set(ref _diagDetail, value); }
    public string SelfTestText { get => _selfTestText; private set => Set(ref _selfTestText, value); }
    public ObservableCollection<string> SeenRows { get; } = new();
    public string MethodNote => "Méthode de mesure : PresentMon (événements Windows ETW). Aucune injection dans le jeu, aucun contournement d'anti-triche. " +
                                "En plein écran exclusif, l'affichage d'un overlay peut être limité : utilisez le mode fenêtré sans bordure.";

    private void OnDiagnosis(FpsDiagnosis d)
    {
        var ok = new[] { d.Detected, d.CaptureActive, d.FramesReceived, d.Measured };
        var first = Array.IndexOf(ok, false);
        string G(int i) => ok[i] ? "✓" : i == first && d.Stage != FpsStage.Idle ? (d.Stage == FpsStage.Failed ? "✗" : "…") : "○";
        GlyphDetected = G(0); GlyphCapture = G(1); GlyphFrames = G(2); GlyphMeasured = G(3);
        DiagHeadline = d.Headline;
        DiagDetail = string.Join(" ", new[] { d.Reason, d.Advice }.Where(x => !string.IsNullOrWhiteSpace(x)));
        SeenRows.Clear();
        foreach (var (app, frames) in _ctx.Fps.SeenPrograms.Take(8)) SeenRows.Add($"{app} — {frames} images");
    }

    private async Task SelfTestAsync()
    {
        _selfTesting = true;
        CommandManager.InvalidateRequerySuggested();
        SelfTestText = "Test en cours (environ 30 secondes). Une demande d'autorisation Windows peut apparaître : elle est nécessaire pour lire les événements d'affichage.";
        try
        {
            var result = await FpsSelfTest.RunAsync(_ctx.Fps, m => SelfTestText = m);
            var head = result.Overall switch
            {
                FpsValidator.Verdict.Pass => "✓ La chaîne FPS fonctionne sur ce PC : une source de 60 images/s connue a été mesurée correctement. Si votre jeu n'affiche rien, le problème vient du jeu (nom de processus, mode d'affichage), pas de PULSAR.",
                FpsValidator.Verdict.Fail => "✗ La chaîne FPS ne mesure pas correctement sur ce PC. Copiez le diagnostic et envoyez-le.",
                _ => "… Test non concluant : PULSAR ne peut pas conclure sur ce PC. Aucun FPS n'est affirmé. Copiez le diagnostic.",
            };
            SelfTestText = head + "\n" + string.Join("\n", result.Lines);
        }
        catch (Exception ex)
        {
            App.Log("Banc d'essai FPS : " + ex);
            SelfTestText = "Le test a échoué : " + ex.Message;
        }
        finally { _selfTesting = false; CommandManager.InvalidateRequerySuggested(); }
    }

    private void CopyDiagnostic()
    {
        try
        {
            _ctx.Fps.WriteDiagnosticFile();
            var sb = new StringBuilder();
            if (SelfTestText.Length > 0) sb.AppendLine(SelfTestText).AppendLine();
            if (File.Exists(FpsCaptureService.DiagnosticFile)) sb.AppendLine(File.ReadAllText(FpsCaptureService.DiagnosticFile));
            System.Windows.Clipboard.SetText(sb.ToString());
            Message = "Diagnostic FPS copié dans le presse-papiers. Fichier : " + FpsCaptureService.DiagnosticFile;
        }
        catch (Exception ex) when (ex is IOException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            Message = "Copie impossible : " + ex.Message;
        }
    }
    private SensorAccumulator? _acc;
    private DateTimeOffset _sessionStart;
    private string _sessionGame = "", _sessionProcess = "";

    private void BeginSession(string game, string process)
    {
        _acc = new SensorAccumulator(); _sessionStart = DateTimeOffset.Now; _sessionGame = game; _sessionProcess = process;
    }

    private void SaveSession()
    {
        var acc = _acc; _acc = null;
        var stats = _ctx.Fps.SessionStats();
        if (acc is null || stats is null || stats.FrameCount < 120) return; // sessions trop courtes : pas de statistique fiable
        var rec = new GameSessionRecord(Guid.NewGuid(), _sessionStart, _sessionGame, _sessionProcess,
            (DateTimeOffset.Now - _sessionStart).TotalSeconds, stats.AverageFps, stats.OnePercentLowFps, stats.AverageFrametimeMs,
            stats.MaxFrametimeMs, stats.FrameCount, acc.AvgCpuTemp, acc.MaxCpuTemp, acc.AvgGpuTemp, acc.MaxGpuTemp, acc.AvgCpuPower, acc.AvgGpuPower);
        var timeline = HistoryAnalytics.Timeline(_ctx.Fps.SessionFrames());
        Message = "Session enregistrée : le rapport (facultatif) est dans la page Historique.";
        Task.Run(() =>
        {
            try
            {
                var store = new SqliteBenchmarkStore(SqliteBenchmarkStore.DefaultPath());
                store.AddSession(rec);
                store.AddTimeline(rec.Id, timeline);
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException) { App.Log("Session non enregistrée : " + ex.Message); }
        }).ContinueWith(_ => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(LoadSessions)));
    }

    private void LoadSessions()
    {
        Task.Run(() =>
        {
            try { return new SqliteBenchmarkStore(SqliteBenchmarkStore.DefaultPath()).ListSessions(30); }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException) { App.Log("Historique des sessions : " + ex.Message); return Array.Empty<GameSessionRecord>(); }
        }).ContinueWith(t => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            SessionRows.Clear();
            foreach (var r in t.Result) SessionRows.Add(FormatSession(r));
            if (SessionRows.Count == 0) SessionRows.Add(Pulsar.Core.Localization.Loc.T("Aucune session enregistrée : mesurez un jeu pour alimenter l'historique."));
        })));
    }

    private static string FormatSession(GameSessionRecord r)
    {
        static string L(string f, params object?[] a) => Pulsar.Core.Localization.Loc.F(f, a);
        var culture = Pulsar.Core.Localization.Loc.Culture;
        var text = L("{0} · {1} · {2} FPS en moyenne · 1% low {3} FPS · {4} min",
            r.StartedAt.LocalDateTime.ToString("g", culture), r.Game, r.AverageFps.ToString("0"), r.OnePercentLowFps.ToString("0"), (r.DurationSeconds / 60).ToString("0"));
        if (r.AvgCpuTemp is { } ct) text += L(" · CPU {0} °C (max {1})", ct.ToString("0"), r.MaxCpuTemp?.ToString("0") ?? "?");
        if (r.AvgGpuTemp is { } gt) text += L(" · GPU {0} °C (max {1})", gt.ToString("0"), r.MaxGpuTemp?.ToString("0") ?? "?");
        if (r.AvgCpuPower is { } cp) text += L(" · CPU {0} W", cp.ToString("0"));
        if (r.AvgGpuPower is { } gp) text += L(" · GPU {0} W", gp.ToString("0"));
        return text;
    }

    private void ClearSessions()
    {
        if (!_ctx.Confirm("Vider l'historique", "Supprimer toutes les sessions de jeu enregistrées ? (Cette action ne touche à aucun autre fichier.)")) return;
        Task.Run(() =>
        {
            try { new SqliteBenchmarkStore(SqliteBenchmarkStore.DefaultPath()).ClearSessions(); }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException) { App.Log("Vidage des sessions : " + ex.Message); }
        }).ContinueWith(_ => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(LoadSessions)));
    }

    // ---- Mesure FPS ----
    private async Task MeasureAsync()
    {
        if (SelectedGame?.Running is not { } run) return;
        _busy = true;
        try
        {
            var s = _ctx.Settings.Current;
            var gp = s.GameProfiles.FirstOrDefault(g => g.GameId == run.Game.Id);
            if (gp?.OverlayProfile is { } name && s.OverlayProfiles.Any(p => p.Name == name))
            {
                s.ActiveOverlayProfile = name;
                RebuildProfileChoices();
            }
            _otherTarget = null;
            if (await _ctx.Fps.StartAsync(run.ProcessName))
            {
                _ctx.Overlay.GameName = run.Game.Name;
                BeginSession(run.Game.Name, run.ProcessName);
                SessionText = "Mesure démarrée : les statistiques de session s'affichent dès les premières images.";
                Message = $"Mesure FPS de {run.Game.Name} lancée. Affichez l'overlay avec le bouton ou le raccourci {s.OverlayHotkey}.";
                _runningTimer.Start();
            }
            else Message = _ctx.Fps.Status;
        }
        finally { _busy = false; CommandManager.InvalidateRequerySuggested(); }
    }

    private void StopMeasure()
    {
        var session = _ctx.Fps.SessionStats();
        _ctx.Fps.Stop();
        _ctx.Overlay.GameName = null;
        _ctx.Overlay.LastFps = null;
        if (session is not null)
            SessionText = $"Dernière session : {session.AverageFps:0} FPS en moyenne, 1% low {session.OnePercentLowFps:0} FPS, " +
                          $"frametime moyen {session.AverageFrametimeMs:0.0} ms, pire image {session.MaxFrametimeMs:0.0} ms ({session.FrameCount} images).";
        FpsText = FrametimeText = LowText = MaxText = "N/A";
        if (!IsActive) _runningTimer.Stop();
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnFps(FpsReading r)
    {
        _ctx.Overlay.LastFps = r;
        if (r.Live is { } l)
        {
            FpsText = $"{l.AverageFps:0} FPS";
            FrametimeText = r.LastFrameMs is { } f ? $"{f:0.0} ms (moy. {l.AverageFrametimeMs:0.0} ms)" : $"{l.AverageFrametimeMs:0.0} ms";
            LowText = $"{l.OnePercentLowFps:0} FPS";
            MaxText = $"{l.MaxFrametimeMs:0.0} ms";
        }
        else FpsText = FrametimeText = LowText = MaxText = "N/A";
        MinFpsText = r.Session is { } m ? $"{m.MinFps:0} FPS" : "N/A";
        PointOneText = r.Session?.PointOneLowFps is { } po ? $"{po:0} FPS" : "N/A (≥ 1000 images requises)";
        if (r.Session is { } ss)
            SessionText = $"Session en cours : {ss.AverageFps:0} FPS en moyenne, 1% low {ss.OnePercentLowFps:0} FPS ({ss.FrameCount} images). Fenêtre « live » : 5 dernières secondes.";
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnSensors(SensorSnapshot s)
    {
        if (_ctx.Fps.IsRunning) _acc?.Add(s.CpuTemperature.Value, s.GpuTemperature.Value, s.CpuPower.Value, s.GpuPower.Value);
        if (!IsActive) return;
        RefreshPreview();
        CpuText = $"{s.CpuLoad.Display("0")} · {s.CpuTemperature.Display("0")}";
        GpuText = $"{s.GpuLoad.Display("0")} · {s.GpuTemperature.Display("0")}";
        RamText = MonitoringService.RamPercent(s) is { } p ? $"{p:0} %" : SensorValue.UnavailableText;
        VramText = ByteFormat.Format(s.VramUsedBytes.Value);
    }

    // ---- Préférence GPU (réglage Windows par application, avec confirmation) ----
    private async Task ApplyGpuPreferenceAsync()
    {
        if (SelectedGame is not { } g) return;
        if (!RequirePremium("Le choix du GPU par jeu")) return;
        _busy = true;
        try
        {
            var exe = g.Game.ExePath;
            if (exe is null && g.Running is { } r)
            {
                try { using var p = Process.GetProcessById(r.ProcessId); exe = p.MainModule?.FileName; }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
            if (exe is null)
            {
                Message = "Chemin de l'exécutable inconnu : lancez le jeu, sélectionnez-le, puis réessayez. PULSAR ne devine jamais un chemin.";
                return;
            }

            var opt = GamingOptimizations.GpuPreference(g.Game.Id, g.Name, exe, new CurrentUserRegistryStore(),
                () => _ctx.Profile?.Gpus.Count(x => x.Model?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) != true) ?? 1,
                ExportReg);
            var inspection = await opt.InspectAsync(default);
            if (inspection.AlreadyApplied) { Message = inspection.Reason; return; }

            var text = new StringBuilder()
                .AppendLine(opt.Description).AppendLine()
                .AppendLine("Constat : " + inspection.Reason).AppendLine()
                .AppendLine("Conséquences : " + opt.Consequences).AppendLine()
                .AppendLine("Justification : " + opt.Justification).AppendLine()
                .AppendLine("Une sauvegarde est enregistrée avant la modification ; elle est réversible dans Security & Recovery.")
                .Append("Appliquer ce réglage ?").ToString();
            if (!_ctx.Confirm(opt.Title, text)) { Message = "Aucune modification effectuée."; return; }

            _ctx.Engine.Register(opt);
            var report = await Task.Run(() => _ctx.Engine.ApplyAsync(new IOptimization[] { opt }, UserConfirmation.For(new IOptimization[] { opt })));
            var entry = report.Entries.FirstOrDefault();
            Message = entry is null ? "Aucun résultat." : new ReportEntryViewModel(entry).StatusText + (entry.Error is null ? "" : " : " + entry.Error);
        }
        catch (Exception ex)
        {
            App.Log("Préférence GPU : " + ex);
            Message = "Erreur : " + ex.Message;
        }
        finally { _busy = false; CommandManager.InvalidateRequerySuggested(); }
    }

    private void ExportReg(string id, string text)
    {
        Directory.CreateDirectory(_ctx.BackupDirectory);
        File.WriteAllText(Path.Combine(_ctx.BackupDirectory, $"{DateTime.Now:yyyyMMdd-HHmmss}-{id}.reg"), text, Encoding.Unicode);
    }
}
