namespace Pulsar.Core.Models;

// Toutes les propriétés « inconnues » sont null : jamais de valeur par défaut inventée.

public sealed record CpuInfo(
    string? Model, string? Manufacturer, int? Cores, int? Threads,
    double? MaxFrequencyMhz);

public sealed record GpuInfo(
    string? Model, string? Manufacturer, long? VramTotalBytes, string? DriverVersion, DateTime? DriverDate = null);

public sealed record RamInfo(
    long? TotalBytes, double? FrequencyMhz, int? ModuleCount, string? ChannelConfiguration);

public sealed record MotherboardInfo(
    string? Manufacturer, string? Model, string? BiosVersion, DateTime? BiosDate);

public enum DiskKind { Unknown, Ssd, Hdd }

public sealed record DiskInfo(
    string Name, DiskKind Kind, long? TotalBytes, long? FreeBytes,
    double? TemperatureCelsius, string? SmartStatus)
{
    public long? UsedBytes => TotalBytes is { } t && FreeBytes is { } f ? t - f : null;
}

public sealed record DisplayInfo(string Name, int Width, int Height, double? RefreshRateHz);

public sealed record NetworkAdapterInfo(string Name, string? Type, string? Status);

public sealed record OsInfo(string? Version, string? Build, string Architecture);

/// <summary>Photographie complète de la machine, produite au premier lancement.</summary>
public sealed record PcProfile(
    CpuInfo Cpu,
    IReadOnlyList<GpuInfo> Gpus,
    RamInfo Ram,
    MotherboardInfo Motherboard,
    IReadOnlyList<DiskInfo> Disks,
    OsInfo Os,
    IReadOnlyList<DisplayInfo> Displays,
    IReadOnlyList<NetworkAdapterInfo> NetworkAdapters,
    DateTimeOffset DetectedAt);

/// <summary>Mesures temps réel. Chaque valeur peut être indisponible.</summary>
public sealed record SensorSnapshot(
    DateTimeOffset Timestamp,
    SensorValue CpuLoad, SensorValue CpuTemperature, SensorValue CpuFrequency, SensorValue CpuPower,
    SensorValue GpuLoad, SensorValue GpuTemperature, SensorValue GpuFrequency, SensorValue GpuPower,
    SensorValue RamUsedBytes, SensorValue RamAvailableBytes,
    SensorValue VramUsedBytes,
    IReadOnlyList<StorageReading>? Storage = null,
    IReadOnlyList<FanReading>? Fans = null);

/// <summary>Température d'un disque lue par les capteurs (peut être indisponible).</summary>
public sealed record StorageReading(string Name, SensorValue Temperature);

/// <summary>Vitesse d'un ventilateur en tours/minute (capteurs carte mère ou GPU ; indisponible sans les droits ou le matériel adéquats).</summary>
public sealed record FanReading(string Name, SensorValue Rpm);
