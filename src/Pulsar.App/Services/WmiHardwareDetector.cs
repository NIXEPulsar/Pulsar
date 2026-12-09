using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Pulsar.Core.Models;

namespace Pulsar.App.Services;

/// <summary>
/// Détection matérielle réelle via WMI et les API Windows. Toute information inaccessible reste null :
/// l'interface affiche alors « Non disponible », jamais une valeur supposée.
/// </summary>
public sealed class WmiHardwareDetector : IHardwareDetector
{
    private const string GpuClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public Task<PcProfile> DetectAsync(CancellationToken ct = default) => Task.Run(() => Detect(ct), ct);

    private static PcProfile Detect(CancellationToken ct)
    {
        var cpu = DetectCpu();            ct.ThrowIfCancellationRequested();
        var gpus = DetectGpus();          ct.ThrowIfCancellationRequested();
        var ram = DetectRam();            ct.ThrowIfCancellationRequested();
        var board = DetectMotherboard();  ct.ThrowIfCancellationRequested();
        var disks = DetectDisks();        ct.ThrowIfCancellationRequested();
        var os = DetectOs();
        var displays = DetectDisplays();
        var network = DetectNetwork();
        return new PcProfile(cpu, gpus, ram, board, disks, os, displays, network, DateTimeOffset.Now);
    }

    // ---------- Utilitaires WMI ----------

    internal static List<ManagementBaseObject> Query(string wql, string scope = @"root\cimv2")
    {
        var list = new List<ManagementBaseObject>();
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, wql);
            foreach (var o in searcher.Get()) list.Add(o);
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException)
        {
            App.Log($"WMI indisponible ({wql}) : {ex.Message}");
        }
        return list;
    }

    private static string? Str(ManagementBaseObject o, string property)
    {
        try
        {
            var text = o[property]?.ToString()?.Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (ManagementException) { return null; }
    }

    private static long? Long(ManagementBaseObject o, string property) =>
        long.TryParse(Str(o, property), out var v) ? v : null;

    private static DateTime? WmiDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return ManagementDateTimeConverter.ToDateTime(text); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    // ---------- Composants ----------

    private static CpuInfo DetectCpu()
    {
        var items = Query("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor");
        if (items.Count == 0) return new CpuInfo(null, null, null, null, null);

        var first = items[0];
        var manufacturer = Str(first, "Manufacturer") switch
        {
            "GenuineIntel" => "Intel",
            "AuthenticAMD" => "AMD",
            var other => other
        };
        long cores = 0, threads = 0;
        foreach (var c in items) { cores += Long(c, "NumberOfCores") ?? 0; threads += Long(c, "NumberOfLogicalProcessors") ?? 0; }

        return new CpuInfo(
            Str(first, "Name"), manufacturer,
            cores > 0 ? (int)cores : null, threads > 0 ? (int)threads : null,
            Long(first, "MaxClockSpeed"));
    }

    private static IReadOnlyList<GpuInfo> DetectGpus()
    {
        var list = new List<GpuInfo>();
        foreach (var g in Query("SELECT Name, AdapterCompatibility, DriverVersion, DriverDate, AdapterRAM FROM Win32_VideoController"))
        {
            var name = Str(g, "Name");
            // AdapterRAM est un entier 32 bits : il plafonne à 4 Go et ne sert qu'en dernier recours.
            var wmiRam = Long(g, "AdapterRAM");
            var vram = RegistryVram(name) ?? (wmiRam is > 0 and < uint.MaxValue ? wmiRam : null);
            list.Add(new GpuInfo(name, Str(g, "AdapterCompatibility"), vram, Str(g, "DriverVersion"), WmiDate(Str(g, "DriverDate"))));
        }
        return list;
    }

    private static long? RegistryVram(string? gpuName)
    {
        if (gpuName is null) return null;
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(GpuClassKey);
            if (classKey is null) return null;
            foreach (var sub in classKey.GetSubKeyNames())
            {
                if (sub.Length != 4 || !sub.All(char.IsDigit)) continue;
                using var key = classKey.OpenSubKey(sub);
                if (!string.Equals(key?.GetValue("DriverDesc") as string, gpuName, StringComparison.OrdinalIgnoreCase)) continue;
                var value = key!.GetValue("HardwareInformation.qwMemorySize");
                if (value is long l && l > 0) return l;
                if (value is byte[] b && b.Length == 8) return BitConverter.ToInt64(b, 0);
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            App.Log("Lecture VRAM registre impossible : " + ex.Message);
        }
        return null;
    }

    private static RamInfo DetectRam()
    {
        var mods = Query("SELECT Capacity, Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory");
        var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        long? total = NativeMethods.GlobalMemoryStatusEx(ref mem) ? (long)mem.ullTotalPhys : null;
        total ??= mods.Count > 0 ? mods.Sum(m => Long(m, "Capacity") ?? 0) : null;

        double? freq = null;
        if (mods.Count > 0) freq = Long(mods[0], "ConfiguredClockSpeed") is > 0 and var cfg ? cfg : Long(mods[0], "Speed");

        // La configuration des canaux n'est pas fiable via WMI : seule une barrette unique est certaine (simple canal).
        string? channels = mods.Count == 1 ? "Simple canal (une seule barrette)" : null;
        return new RamInfo(total, freq, mods.Count > 0 ? mods.Count : null, channels);
    }

    private static MotherboardInfo DetectMotherboard()
    {
        var board = Query("SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
        var bios = Query("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
        return new MotherboardInfo(
            board is null ? null : Str(board, "Manufacturer"),
            board is null ? null : Str(board, "Product"),
            bios is null ? null : Str(bios, "SMBIOSBIOSVersion"),
            bios is null ? null : WmiDate(Str(bios, "ReleaseDate")));
    }

    private static IReadOnlyList<DiskInfo> DetectDisks()
    {
        var storage = Query("SELECT DeviceId, MediaType, HealthStatus FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage");
        var list = new List<DiskInfo>();

        foreach (var d in Query("SELECT Index, Model, Size, DeviceID FROM Win32_DiskDrive"))
        {
            var index = Str(d, "Index");
            var phys = storage.FirstOrDefault(s => Str(s, "DeviceId") == index);

            var kind = DiskKind.Unknown;
            string? health = null;
            if (phys is not null)
            {
                kind = Str(phys, "MediaType") switch { "3" => DiskKind.Hdd, "4" => DiskKind.Ssd, _ => DiskKind.Unknown };
                health = Str(phys, "HealthStatus") switch
                {
                    "0" => "Sain",
                    "1" => "Avertissement",
                    "2" => "Défaillant",
                    _ => null
                };
            }

            var (total, free) = VolumeSpace(Str(d, "DeviceID"));
            list.Add(new DiskInfo(Str(d, "Model") ?? "Disque", kind, Long(d, "Size") ?? total, free, null,
                health is null ? null : "Santé Windows : " + health));
        }
        return list;
    }

    /// <summary>
    /// Volumes d'un disque physique, reconstitués à partir des classes d'association WMI (jointure en mémoire :
    /// plus fiable que les requêtes ASSOCIATORS OF, sensibles à l'échappement des chemins).
    /// </summary>
    private static (long? Total, long? Free) VolumeSpace(string? deviceId)
    {
        if (deviceId is null) return (null, null);
        var m = System.Text.RegularExpressions.Regex.Match(deviceId, @"PHYSICALDRIVE(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return (null, null);
        var diskIndex = m.Groups[1].Value;

        var logical = Query("SELECT DeviceID, Size, FreeSpace FROM Win32_LogicalDisk WHERE DriveType = 3")
            .ToDictionary(l => Str(l, "DeviceID") ?? "", l => l);

        long total = 0, free = 0;
        var found = false;
        foreach (var link in Query("SELECT Antecedent, Dependent FROM Win32_LogicalDiskToPartition"))
        {
            // Antecedent : partition « Disk #N, Partition #M » ; Dependent : lecteur logique « C: ».
            var partition = Str(link, "Antecedent") ?? "";
            var drive = System.Text.RegularExpressions.Regex.Match(Str(link, "Dependent") ?? "", "DeviceID=\"([^\"]+)\"");
            if (!partition.Contains($"Disk #{diskIndex},", StringComparison.OrdinalIgnoreCase) || !drive.Success) continue;
            if (!logical.TryGetValue(drive.Groups[1].Value, out var l)) continue;
            if (Long(l, "Size") is { } size) { total += size; found = true; }
            if (Long(l, "FreeSpace") is { } f) free += f;
        }
        return found ? (total, free) : (null, null);
    }

    private static OsInfo DetectOs()
    {
        var os = Query("SELECT Caption, Version, BuildNumber FROM Win32_OperatingSystem").FirstOrDefault();
        var arch = RuntimeInformation.OSArchitecture.ToString();
        return os is null
            ? new OsInfo(null, null, arch)
            : new OsInfo(Str(os, "Caption"), Str(os, "Version"), arch);
    }

    private static IReadOnlyList<DisplayInfo> DetectDisplays()
    {
        var list = new List<DisplayInfo>();
        for (uint i = 0; ; i++)
        {
            var adapter = new NativeMethods.DISPLAY_DEVICE { cb = Marshal.SizeOf<NativeMethods.DISPLAY_DEVICE>() };
            if (!NativeMethods.EnumDisplayDevices(null, i, ref adapter, 0)) break;
            if ((adapter.StateFlags & NativeMethods.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;

            var mode = new NativeMethods.DEVMODE { dmSize = (short)Marshal.SizeOf<NativeMethods.DEVMODE>() };
            if (!NativeMethods.EnumDisplaySettings(adapter.DeviceName, NativeMethods.ENUM_CURRENT_SETTINGS, ref mode)) continue;

            var monitor = new NativeMethods.DISPLAY_DEVICE { cb = Marshal.SizeOf<NativeMethods.DISPLAY_DEVICE>() };
            var name = NativeMethods.EnumDisplayDevices(adapter.DeviceName, 0, ref monitor, 0) ? monitor.DeviceString : adapter.DeviceString;
            list.Add(new DisplayInfo(name, mode.dmPelsWidth, mode.dmPelsHeight,
                mode.dmDisplayFrequency > 1 ? mode.dmDisplayFrequency : null));
        }
        return list;
    }

    private static IReadOnlyList<NetworkAdapterInfo> DetectNetwork()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => new NetworkAdapterInfo(n.Name, n.NetworkInterfaceType.ToString(), n.OperationalStatus.ToString()))
                .ToList();
        }
        catch (NetworkInformationException ex)
        {
            App.Log("Adaptateurs réseau indisponibles : " + ex.Message);
            return Array.Empty<NetworkAdapterInfo>();
        }
    }
}
