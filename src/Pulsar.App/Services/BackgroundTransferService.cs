using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Pulsar.Core.Network;
using Pulsar.Core.Settings;

namespace Pulsar.App.Services;

/// <summary>
/// Met en pause (suspend) les applications de synchronisation et les clients torrent pendant une partie, puis les reprend.
/// Aucun processus n'est fermé ni modifié : Windows gèle simplement leur exécution, ils repartent exactement où ils en étaient.
/// La liste des processus mis en pause est écrite sur disque : si PULSAR s'arrête brutalement, ils sont repris au prochain démarrage.
/// </summary>
public static class BackgroundTransferService
{
    private const uint ProcessSuspendResume = 0x0800, ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr handle);
    [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr handle);

    public sealed record Target(string ProcessName, string Label, IReadOnlyList<int> Pids);
    private sealed record Saved(int Pid, long StartTicks, string Name);

    private static string StatePath => Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(SettingsService.DefaultPath()))!, "paused-apps.json");

    /// <summary>Applications de la liste qui tournent en ce moment (lecture seule).</summary>
    public static IReadOnlyList<Target> FindRunning()
    {
        var byName = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { if (PausableApps.IsPausable(p.ProcessName)) { if (!byName.TryGetValue(p.ProcessName, out var l)) byName[p.ProcessName] = l = new(); l.Add(p.Id); } }
            catch (InvalidOperationException) { /* processus terminé entre-temps */ }
            finally { p.Dispose(); }
        }
        // Un nom d'affichage par application (iCloud a plusieurs processus, etc.).
        return byName.GroupBy(kv => PausableApps.Friendly(kv.Key))
            .Select(g => new Target(g.First().Key, g.Key, g.SelectMany(kv => kv.Value).ToList()))
            .OrderBy(t => t.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static bool HasPaused => ReadState().Count > 0;

    /// <summary>Suspend les processus donnés. Retourne le nombre de processus réellement mis en pause.</summary>
    public static int Pause(IEnumerable<Target> targets)
    {
        var saved = ReadState();
        var count = 0;
        foreach (var t in targets)
            foreach (var pid in t.Pids)
            {
                var h = OpenProcess(ProcessSuspendResume | ProcessQueryLimitedInformation, false, pid);
                if (h == IntPtr.Zero) { App.Log($"Pause : accès refusé à {t.ProcessName} ({pid})."); continue; }
                try
                {
                    var start = StartTicks(pid);
                    if (start == 0 || NtSuspendProcess(h) != 0) continue;
                    saved.Add(new Saved(pid, start, t.ProcessName));   // écrit avant la fin : jamais un processus gelé sans trace
                    WriteState(saved);
                    count++;
                }
                finally { CloseHandle(h); }
            }
        return count;
    }

    /// <summary>Reprend tous les processus mis en pause par PULSAR (et seulement eux : le démarrage du processus est vérifié).</summary>
    public static int ResumeAll()
    {
        var saved = ReadState();
        var count = 0;
        foreach (var s in saved)
        {
            if (StartTicks(s.Pid) != s.StartTicks) continue;   // processus terminé, ou PID réutilisé par un autre programme
            var h = OpenProcess(ProcessSuspendResume | ProcessQueryLimitedInformation, false, s.Pid);
            if (h == IntPtr.Zero) continue;
            try { if (NtResumeProcess(h) == 0) count++; }
            finally { CloseHandle(h); }
        }
        try { File.Delete(StatePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Pause : état non effacé : " + ex.Message); }
        return count;
    }

    private static long StartTicks(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.StartTime.ToUniversalTime().Ticks; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return 0; }
    }

    private static List<Saved> ReadState()
    {
        try { return File.Exists(StatePath) ? JsonSerializer.Deserialize<List<Saved>>(File.ReadAllText(StatePath)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { App.Log("Pause : état illisible : " + ex.Message); return new(); }
    }

    private static void WriteState(List<Saved> list)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!); File.WriteAllText(StatePath, JsonSerializer.Serialize(list)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Pause : état non écrit : " + ex.Message); }
    }
}
