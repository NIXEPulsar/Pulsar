using System.Management;
using Pulsar.Core.Analysis;
using Pulsar.Core.Models;

namespace Pulsar.App.Services;

/// <summary>Lit sur le PC ce dont la vérification FPS a besoin. Toute lecture impossible donne « inconnu » (null) : jamais de valeur supposée.</summary>
public static class FpsProbe
{
    public static Task<FpsCheckInputs> ReadAsync(SensorSnapshot? sensors = null) => Task.Run(() => Read(sensors));

    private static FpsCheckInputs Read(SensorSnapshot? sensors)
    {
        int? cur = null, max = null;
        if (SafeRead(() => DisplayRefresh.Read()) is { } r) { cur = r.Current; max = r.Max; }

        int? configured = null, rated = null, modules = null;
        try
        {
            var mods = WmiHardwareDetector.Query("SELECT Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory");
            if (mods.Count > 0)
            {
                modules = mods.Count;
                var speeds = mods.Select(m => Num(m, "Speed")).Where(v => v is > 0).Select(v => v!.Value).ToList();
                var cfgs = mods.Select(m => Num(m, "ConfiguredClockSpeed")).Where(v => v is > 0).Select(v => v!.Value).ToList();
                if (speeds.Count > 0) rated = speeds.Max();
                if (cfgs.Count > 0) configured = cfgs.Min();
            }
        }
        catch (Exception ex) when (ex is ManagementException or InvalidCastException or FormatException) { App.Log("Vérification FPS : mémoire illisible : " + ex.Message); }

        var plan = PowerPlanKind.Unknown;
        if (PowerPlans.GetActive() is { } g)
            plan = g == PowerPlans.PowerSaver ? PowerPlanKind.PowerSaver : g == PowerPlans.Balanced ? PowerPlanKind.Balanced
                 : g == PowerPlans.HighPerformance ? PowerPlanKind.HighPerformance : g == PowerPlans.Ultimate ? PowerPlanKind.Ultimate : PowerPlanKind.Unknown;

        var controllers = WmiHardwareDetector.Query("SELECT Name, DriverDate FROM Win32_VideoController");
        var gpus = controllers.Select(o => o["Name"]?.ToString()).ToList();
        var dual = gpus.Any(GpuClassifier.IsIntegrated) && gpus.Any(GpuClassifier.IsDiscrete);
        var (driverAge, noDriver) = GpuDriver(controllers);

        var gameDrives = GameDrives(out var gameLetters);
        return new FpsCheckInputs(cur, max, configured, rated, modules, PowerPlans.HasBattery(), PowerPlans.IsOnBattery(), plan, dual, gameDrives,
            driverAge, noDriver, MemoryIntegrity(), DriveSpaces(gameLetters),
            Round(sensors?.CpuTemperature), Round(sensors?.CpuLoad), Round(sensors?.GpuTemperature), Round(sensors?.GpuLoad));
    }

    private static int? Round(SensorValue? v) => v?.Value is { } x ? (int)Math.Round(x) : null;

    /// <summary>Âge du pilote de la carte graphique principale (la dédiée si elle existe), ou « aucun vrai pilote » si Windows utilise l'affichage de base.</summary>
    private static (int? AgeDays, bool NoVendorDriver) GpuDriver(IReadOnlyList<ManagementBaseObject> controllers)
    {
        var real = controllers.Where(o => o["Name"]?.ToString() is { } n
            && !n.Contains("Remote", StringComparison.OrdinalIgnoreCase) && !n.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
            && !n.Contains("Parsec", StringComparison.OrdinalIgnoreCase) && !n.Contains("Meta", StringComparison.OrdinalIgnoreCase)).ToList();
        if (real.Count == 0) return (null, false);
        if (real.All(o => o["Name"]!.ToString()!.Contains("Basic Display", StringComparison.OrdinalIgnoreCase))) return (null, true);
        var main = real.FirstOrDefault(o => GpuClassifier.IsDiscrete(o["Name"]?.ToString())) ?? real[0];
        try
        {
            if (main["DriverDate"] is string raw && raw.Length >= 8)
                return ((int)(DateTime.Now - ManagementDateTimeConverter.ToDateTime(raw)).TotalDays, false);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or FormatException) { App.Log("Vérification FPS : date du pilote illisible : " + ex.Message); }
        return (null, false);
    }

    /// <summary>Intégrité de la mémoire (HVCI) en cours d'exécution, ou null si Windows ne le dit pas.</summary>
    private static bool? MemoryIntegrity()
    {
        try
        {
            foreach (var o in WmiHardwareDetector.Query("SELECT SecurityServicesRunning FROM Win32_DeviceGuard", @"root\Microsoft\Windows\DeviceGuard"))
                if (o["SecurityServicesRunning"] is Array a) return a.Cast<object>().Any(x => Convert.ToInt32(x) == 2);
        }
        catch (Exception ex) when (ex is ManagementException or InvalidCastException or FormatException) { App.Log("Vérification FPS : intégrité de la mémoire illisible : " + ex.Message); }
        return null;
    }

    private static IReadOnlyList<DriveSpace> DriveSpaces(IReadOnlySet<char> gameLetters)
    {
        var result = new List<DriveSpace>();
        try
        {
            var system = char.ToUpperInvariant(Path.GetPathRoot(Environment.SystemDirectory)![0]);
            foreach (var d in DriveInfo.GetDrives())
            {
                var letter = char.ToUpperInvariant(d.Name[0]);
                if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize <= 0) continue;
                if (letter != system && !gameLetters.Contains(letter)) continue;
                result.Add(new DriveSpace(d.Name.TrimEnd('\\'), 100.0 * d.AvailableFreeSpace / d.TotalSize, d.AvailableFreeSpace / 1073741824.0, gameLetters.Contains(letter)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { App.Log("Vérification FPS : espace disque illisible : " + ex.Message); }
        return result;
    }

    private static T? SafeRead<T>(Func<T?> f) where T : class
    {
        try { return f(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        { App.Log("Vérification FPS : lecture impossible : " + ex.Message); return null; }
    }

    private static int? Num(ManagementBaseObject o, string key)
    {
        var v = o[key];
        return v is null ? null : Convert.ToInt32(v);
    }

    /// <summary>Pour chaque jeu installé : est-il sur un disque dur (HDD) ? Inconnu = absent de la liste.</summary>
    private static IReadOnlyList<GameDriveInfo> GameDrives(out IReadOnlySet<char> letters)
    {
        var result = new List<GameDriveInfo>();
        var found = new HashSet<char>();
        letters = found;
        try
        {
            var games = GameDetectionService.ScanInstalledAsync().GetAwaiter().GetResult().Games.Where(g => g.Installed && !string.IsNullOrEmpty(g.InstallDirectory)).ToList();
            foreach (var g in games) found.Add(char.ToUpperInvariant(g.InstallDirectory![0]));
            if (games.Count == 0) return result;
            var scope = @"root\Microsoft\Windows\Storage";
            var disks = WmiHardwareDetector.Query("SELECT DeviceId, MediaType FROM MSFT_PhysicalDisk", scope)
                .ToDictionary(d => d["DeviceId"]?.ToString() ?? "", d => Convert.ToInt32(d["MediaType"] ?? 0));
            var diskOfLetter = new Dictionary<char, string>();
            foreach (var p in WmiHardwareDetector.Query("SELECT DriveLetter, DiskNumber FROM MSFT_Partition", scope))
            {
                var code = Convert.ToInt32(p["DriveLetter"] ?? 0);
                if (code > 0) diskOfLetter[char.ToUpperInvariant((char)code)] = p["DiskNumber"]?.ToString() ?? "";
            }
            foreach (var g in games)
            {
                var letter = char.ToUpperInvariant(g.InstallDirectory![0]);
                if (diskOfLetter.TryGetValue(letter, out var disk) && disks.TryGetValue(disk, out var media) && media is 3 or 4)
                    result.Add(new GameDriveInfo(g.Name, OnHdd: media == 3));
            }
        }
        catch (Exception ex) when (ex is ManagementException or InvalidCastException or FormatException or IOException or UnauthorizedAccessException)
        { App.Log("Vérification FPS : disques illisibles : " + ex.Message); }
        return result;
    }
}
