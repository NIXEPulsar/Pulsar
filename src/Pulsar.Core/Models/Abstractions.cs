namespace Pulsar.Core.Models;

/// <summary>Détection du matériel (implémentée dans l'app : WMI / API Windows).</summary>
public interface IHardwareDetector
{
    Task<PcProfile> DetectAsync(CancellationToken ct = default);
}

/// <summary>Lecture des capteurs (implémentée dans l'app : LibreHardwareMonitor).</summary>
public interface ISensorMonitor : IDisposable
{
    SensorSnapshot Read();
}
