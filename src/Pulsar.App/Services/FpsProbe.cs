using System.Management;
using Pulsar.Core.Analysis;

namespace Pulsar.App.Services;

/// <summary>Lit sur le PC ce dont la vérification FPS a besoin. Toute lecture impossible donne « inconnu » (null) : jamais de valeur supposée.</summary>
public static class FpsProbe
{
    public static Task<FpsCheckInputs> ReadAsync() => Task.Run(Read);

    private static FpsCheckInputs Read()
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

        var gpus = WmiHardwareDetector.Query("SELECT Name FROM Win32_VideoController").Select(o => o["Name"]?.ToString()).ToList();
        var dual = gpus.Any(GpuClassifier.IsIntegrated) && gpus.Any(GpuClassifier.IsDiscrete);

        return new FpsCheckInputs(cur, max, configured, rated, modules, PowerPlans.HasBattery(), PowerPlans.IsOnBattery(), plan, dual, GameDrives());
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
    private static IReadOnlyList<GameDriveInfo> GameDrives()
    {
        var result = new List<GameDriveInfo>();
        try
        {
            var games = GameDetectionService.ScanInstalledAsync().GetAwaiter().GetResult().Games.Where(g => g.Installed && !string.IsNullOrEmpty(g.InstallDirectory)).ToList();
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
