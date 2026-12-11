using System.Windows;
using Pulsar.Core.Licensing;
using Pulsar.Core.Models;
using Pulsar.Core.Optimization;
using Pulsar.Core.Settings;

namespace Pulsar.App.Services;

/// <summary>Conteneur des services partagés (créé au démarrage, libéré proprement à la fermeture).</summary>
public sealed class PulsarContext : IDisposable
{
    private Task<PcProfile>? _detection;

    public SettingsService Settings { get; }
    public IHardwareDetector Detector { get; }
    public MonitoringService Monitoring { get; }
    private readonly SystemSensorMonitor _sensors;
    /// <summary>Explication si les capteurs matériels n'ont pas pu s'ouvrir (connue après la première mesure).</summary>
    public string? SensorNote => _sensors.Note;
    public IJournalStore Journal { get; }
    public OptimizationEngine Engine { get; }
    public FpsCaptureService Fps { get; }
    /// <summary>Résultat de la dernière analyse de l'Optimizer, repris par le tableau de bord.</summary>
    public OptimizerSummary OptimizerSummary { get; } = new();
    /// <summary>Essai de 10 minutes (mesure FPS + overlay) de la version Démo, remis à zéro quand le jeu mesuré se ferme.</summary>
    public TrialClock OverlayTrial { get; } = new(DemoLimits.OverlayTrial);
    /// <summary>Levé (thread interface) quand l'essai de la démo se termine : la mesure et l'overlay sont arrêtés.</summary>
    public event Action? OverlayTrialExpired;
    private System.Windows.Threading.DispatcherTimer? _trialTimer;
    /// <summary>Choix du profil Gaming Network (DNS à essayer) et mesures réseau en direct.</summary>
    public NetworkPlan NetworkPlan { get; } = new();
    public NetworkMonitorService Network { get; } = new();
    public OverlayService Overlay { get; }
    public GamingModeService GamingMode { get; }
    public GameWatcher Watcher { get; }
    public GameLibraryService Library { get; } = new();
    /// <summary>Demande de navigation par titre de page (utilisée par les raccourcis de l'accueil).</summary>
    public Action<string>? NavigateTo { get; set; }
    /// <summary>Levé quand le Mode Gaming automatique ou les FPS automatiques changent (barre latérale ou réglages).</summary>
    public event Action? AutoModesChanged;
    public void NotifyAutoModesChanged() => AutoModesChanged?.Invoke();
    /// <summary>Titre de la page de licence (cible des boutons « Activer » et « Acheter »).</summary>
    public const string StoreTitle = "Boutique et licence";
    public LicenseManager License { get; }
    /// <summary>Mise à jour dans l'application (vérification auprès du site, téléchargement contrôlé, installation silencieuse).</summary>
    public UpdateService Updates { get; }
    /// <summary>Les automatismes de jeu sont des fonctions Premium : sans licence valide, ils ne sont jamais actifs, quel que soit le réglage enregistré.</summary>
    public bool EffectiveAutoGamingMode => Settings.Current.AutoGamingMode && License.IsPremium;
    public bool EffectiveAutoFps => Settings.Current.AutoFps && License.IsPremium;
    public void UpdateWatcher() => Watcher.Enabled = EffectiveAutoGamingMode || EffectiveAutoFps;
    private System.Threading.Timer? _licenseTimer;

    /// <summary>Revérifie la licence au démarrage puis toutes les heures si elle date de plus de 24 h. Silencieux : n'interrompt jamais l'utilisateur.</summary>
    public void StartLicenseChecks()
    {
        async Task Check()
        {
            try { if (License.NeedsRefresh) await License.RefreshAsync().ConfigureAwait(false); }
            catch (Exception ex) { App.Log("Vérification de licence : " + ex.Message); }
        }
        _ = Task.Run(Check);
        _licenseTimer = new System.Threading.Timer(_ => { _ = Check(); }, null, TimeSpan.FromHours(1), TimeSpan.FromHours(1));
    }

    private System.Threading.Timer? _updateTimer;

    /// <summary>Cherche une nouvelle version 30 s après le démarrage puis toutes les 6 heures (si le réglage est actif). Silencieux : une infobulle seulement si la fenêtre est réduite.</summary>
    public void StartUpdateChecks()
    {
        string? notified = null;
        async Task Check()
        {
            try
            {
                if (!Settings.Current.AutoUpdateCheck) return;
                await Updates.CheckAsync().ConfigureAwait(false);
                if (Updates.Available is { } u && u.Version != notified)
                {
                    notified = u.Version;
                    var win = System.Windows.Application.Current?.MainWindow;
                    if (Settings.Current.NotificationsEnabled && win is not null && !win.IsVisible)
                        App.Tray?.Notify(Pulsar.Core.Localization.Loc.F("Nouvelle version {0} disponible. Ouvrez PULSAR pour l'installer.", u.Version));
                }
            }
            catch (Exception ex) { App.Log("Vérification de mise à jour : " + ex.Message); }
        }
        _updateTimer = new System.Threading.Timer(_ => { _ = Check(); }, null, TimeSpan.FromSeconds(30), TimeSpan.FromHours(6));
    }

    private System.Threading.Timer? _checkupTimer;
    private int _checkupRunning;

    /// <summary>Check-up automatique : vérifié 3 minutes après le démarrage puis toutes les heures ; lancé une fois par semaine au plus.</summary>
    public void StartScheduledCheckups()
    {
        _checkupTimer = new System.Threading.Timer(_ => { _ = RunScheduledCheckupAsync(); }, null, TimeSpan.FromMinutes(3), TimeSpan.FromHours(1));
    }

    private async Task RunScheduledCheckupAsync()
    {
        if (Interlocked.Exchange(ref _checkupRunning, 1) == 1) return;
        try
        {
            var s = Settings.Current;
            if (!s.ScheduledCheckup || !License.IsPremium || !CheckupSchedule.IsDue(s.LastScheduledCheckup, DateTimeOffset.Now)) return;
            var analysis = await Engine.AnalyzeAsync().ConfigureAwait(false);
            var todo = analysis.Where(r => CheckupSchedule.AutomaticIds.Contains(r.Optimization.Id) && r.Result.IsRecommended && !r.Result.AlreadyApplied)
                               .Select(r => r.Optimization).ToList();
            long FreeSpace()
            {
                try { return new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace; }
                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return 0; }
            }
            var before = FreeSpace();
            var applied = 0;
            if (todo.Count > 0)
            {
                // L'utilisateur a activé ce check-up dans Settings : c'est sa confirmation, limitée à ces nettoyages sans risque.
                var report = await Engine.ApplyAsync(todo, UserConfirmation.For(todo)).ConfigureAwait(false);
                applied = report.AppliedCount;
            }
            s.LastScheduledCheckup = DateTimeOffset.Now;
            try { Settings.Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Réglages : " + ex.Message); }
            var freed = Math.Max(0, FreeSpace() - before);
            App.Log($"Check-up automatique : {applied} nettoyage(s), {freed} octets libérés.");
            if (applied > 0 && s.NotificationsEnabled)
                App.Tray?.Notify(Pulsar.Core.Localization.Loc.F("Check-up automatique terminé : {0} nettoyage(s), {1} libéré(s).", applied, Pulsar.Core.Analysis.ByteFormat.Format(freed)));
        }
        catch (Exception ex) { App.Log("Check-up automatique : " + ex); }
        finally { Interlocked.Exchange(ref _checkupRunning, 0); }
    }

    public void SetAutoGamingMode(bool on)
    {
        if (on && !License.IsPremium)
        {
            App.Log("Mode Gaming automatique refusé : fonction Premium.");
            NavigateTo?.Invoke(StoreTitle);
            AutoModesChanged?.Invoke();
            return;
        }
        Settings.Current.AutoGamingMode = on;
        try { Settings.Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Réglages : " + ex.Message); }
        UpdateWatcher();
        AutoModesChanged?.Invoke();
    }
    public GameLauncher Launcher { get; }
    private string? _autoFpsProcess;

    /// <summary>Dossier des sauvegardes (réglage utilisateur, sinon dossier par défaut).</summary>
    public string BackupDirectory => Settings.Current.BackupDirectory ?? ViewModels.SettingsViewModel.DefaultBackupDirectory;

    /// <summary>Demande de confirmation avant toute action sensible. Remplaçable (tests).</summary>
    public Func<string, string, bool> Confirm { get; set; } = (title, message) => Views.PulsarDialog.Confirm(title, message);
    public Func<bool> IsWindowMinimized { get; set; } = () => false;

    /// <summary>Dernier profil matériel détecté (null tant que la détection n'a pas abouti).</summary>
    public PcProfile? Profile { get; private set; }
    public event Action? ProfileChanged;

    public PulsarContext(SettingsService settings, System.Windows.Threading.Dispatcher dispatcher)
    {
        Settings = settings;
        var dataDirForLicense = Path.GetDirectoryName(Path.GetFullPath(SettingsService.DefaultPath()))!;
        License = LicenseFactory.Create(dataDirForLicense);
        Updates = new UpdateService(License.Config);
        License.Load();
        Detector = new WmiHardwareDetector();
        _sensors = new SystemSensorMonitor();
        Monitoring = new MonitoringService(_sensors, dispatcher,
            () => settings.Current.RefreshIntervalMs, () => IsWindowMinimized());

        var dataDir = Path.GetDirectoryName(Path.GetFullPath(SettingsService.DefaultPath()))!;
        Journal = new JsonFileJournalStore(Path.Combine(dataDir, "journal.jsonl"));
        Engine = new OptimizationEngine(
            OptimizationCatalog.Create(new CurrentUserRegistryStore(), () => BackupDirectory), Journal, App.Log);
        Engine.Register(new WifiPowerSavingOptimization());
        Engine.Register(new DisplayRefreshOptimization());
        Engine.Register(new DnsOptimization(NetworkPlan));
        Engine.Register(new EthernetEeeOptimization());
        Engine.Register(new UsbSuspendOptimization());
        Engine.Register(new DeliveryOptimizationOptimization());
        Engine.Register(new NetworkThrottlingOptimization());
        Engine.Register(new NagleOptimization());
        foreach (var tweak in NetAdapterTweaks.Create()) Engine.Register(tweak);
        Fps = new FpsCaptureService(dispatcher) { Allowed = () => License.IsPremium || OverlayTrial.TryUse() };
        Overlay = new OverlayService(this);
        Overlay.Initialize();
        GamingMode = new GamingModeService(this);
        Library.Load();
        Launcher = new GameLauncher(this, Library);
        Watcher = new GameWatcher(dispatcher);
        Watcher.GameExited += proc =>
        {
            if (_autoFpsProcess is not null && proc.Equals(_autoFpsProcess, StringComparison.OrdinalIgnoreCase) && Fps.IsRunning)
            {
                _autoFpsProcess = null;
                Fps.Stop();
                App.Log("Mesure FPS automatique arrêtée : le jeu est fermé.");
            }
        };
        Watcher.GameStarted += async (game, proc) =>
        {
            if (!License.IsPremium) return;
            if (settings.Current.AutoFps && !Fps.IsRunning)
            {
                Overlay.GameName = game.Name;
                if (await Fps.StartAsync(proc)) { _autoFpsProcess = proc; App.Log($"Mesure FPS automatique lancée sur {proc}."); }
                else App.Log("Mesure FPS automatique impossible : " + Fps.Status);
            }
            if (!settings.Current.AutoGamingMode) return;
            // Une fenêtre de confirmation par jeu lancé ; refuser n'engage à rien.
            var ask = Confirm("Jeu détecté : " + game.Name,
                "Préparer Windows pour jouer (Mode Gaming) ? Vous verrez le détail de chaque réglage avant toute modification.");
            if (!ask) return;
            var msg = await GamingMode.PrepareAsync(game.Name);
            App.Log("Mode Gaming automatique : " + msg);
        };
        UpdateWatcher();
        _trialTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(5) };
        _trialTimer.Tick += (_, _) =>
        {
            if (License.IsPremium || !OverlayTrial.IsExpired) return;
            if (!Fps.IsRunning && !Overlay.IsVisible) return;
            if (Overlay.IsVisible) Overlay.Hide();
            if (Fps.IsRunning) Fps.Stop();
            OverlayTrialExpired?.Invoke();
        };
        _trialTimer.Start();
        // Licence activée, retirée ou expirée : les automatismes et les pages suivent immédiatement.
        License.Changed += () => dispatcher.BeginInvoke(new Action(() => { UpdateWatcher(); NotifyAutoModesChanged(); }));
    }

    /// <summary>Lance (ou rejoint) la détection. Appelable depuis le thread de l'interface.</summary>
    public Task<PcProfile> DetectAsync(bool force = false)
    {
        if (!force && _detection is { IsCompleted: false }) return _detection;
        _detection = RunDetectionAsync();
        return _detection;
    }

    private async Task<PcProfile> RunDetectionAsync()
    {
        var profile = await Detector.DetectAsync().ConfigureAwait(true);
        Profile = profile;
        ProfileChanged?.Invoke();
        return profile;
    }

    public void Dispose()
    {
        // Chaque arrêt est isolé : l'échec de l'un ne doit jamais empêcher l'arrêt de la mesure FPS (assistant et PresentMon).
        void Safe(string name, Action a) { try { a(); } catch (Exception ex) { App.Log($"Fermeture ({name}) : {ex.Message}"); } }
        Safe("licence", () => _licenseTimer?.Dispose());
        Safe("mises à jour", () => _updateTimer?.Dispose());
        Safe("check-up automatique", () => _checkupTimer?.Dispose());
        Safe("mesures réseau", Network.Dispose);
        Safe("mesure FPS", Fps.Dispose);
        Safe("surveillance des jeux", Watcher.Dispose);
        Safe("overlay", Overlay.Dispose);
        Safe("capteurs", Monitoring.Dispose);
    }
}
