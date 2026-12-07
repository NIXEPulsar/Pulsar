using System.Windows;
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
    public OverlayService Overlay { get; }

    /// <summary>Dossier des sauvegardes (réglage utilisateur, sinon dossier par défaut).</summary>
    public string BackupDirectory => Settings.Current.BackupDirectory ?? ViewModels.SettingsViewModel.DefaultBackupDirectory;

    /// <summary>Demande de confirmation avant toute action sensible. Remplaçable (tests).</summary>
    public Func<string, string, bool> Confirm { get; set; } = (title, message) =>
        MessageBox.Show(Pulsar.Core.Localization.Loc.T(message), Pulsar.Core.Localization.Loc.T(title), MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
    public Func<bool> IsWindowMinimized { get; set; } = () => false;

    /// <summary>Dernier profil matériel détecté (null tant que la détection n'a pas abouti).</summary>
    public PcProfile? Profile { get; private set; }
    public event Action? ProfileChanged;

    public PulsarContext(SettingsService settings, System.Windows.Threading.Dispatcher dispatcher)
    {
        Settings = settings;
        Detector = new WmiHardwareDetector();
        _sensors = new SystemSensorMonitor();
        Monitoring = new MonitoringService(_sensors, dispatcher,
            () => settings.Current.RefreshIntervalMs, () => IsWindowMinimized());

        var dataDir = Path.GetDirectoryName(Path.GetFullPath(SettingsService.DefaultPath()))!;
        Journal = new JsonFileJournalStore(Path.Combine(dataDir, "journal.jsonl"));
        Engine = new OptimizationEngine(
            OptimizationCatalog.Create(new CurrentUserRegistryStore(), () => BackupDirectory), Journal, App.Log);
        Fps = new FpsCaptureService(dispatcher);
        Overlay = new OverlayService(this);
        Overlay.Initialize();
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
        Fps.Dispose();
        Overlay.Dispose();
        Monitoring.Dispose();
    }
}
