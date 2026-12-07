using Pulsar.Core.Models;
using Pulsar.Core.Settings;

namespace Pulsar.App.Services;

/// <summary>Conteneur des services partagés (créé au démarrage, libéré proprement à la fermeture).</summary>
public sealed class PulsarContext : IDisposable
{
    private Task<PcProfile>? _detection;

    public SettingsService Settings { get; }
    public IHardwareDetector Detector { get; }
    public MonitoringService Monitoring { get; }
    public string? SensorNote { get; }
    public Func<bool> IsWindowMinimized { get; set; } = () => false;

    /// <summary>Dernier profil matériel détecté (null tant que la détection n'a pas abouti).</summary>
    public PcProfile? Profile { get; private set; }
    public event Action? ProfileChanged;

    public PulsarContext(SettingsService settings, System.Windows.Threading.Dispatcher dispatcher)
    {
        Settings = settings;
        Detector = new WmiHardwareDetector();
        var sensors = new SystemSensorMonitor();
        SensorNote = sensors.Note;
        Monitoring = new MonitoringService(sensors, dispatcher,
            () => settings.Current.RefreshIntervalMs, () => IsWindowMinimized());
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

    public void Dispose() => Monitoring.Dispose();
}
