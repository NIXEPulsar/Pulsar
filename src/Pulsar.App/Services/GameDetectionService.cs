using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;
using Pulsar.Core.Gaming;

namespace Pulsar.App.Services;

public sealed record GameScan(IReadOnlyList<DetectedGame> Games, IReadOnlyList<string> Notes);

/// <summary>
/// Détection en LECTURE SEULE des jeux installés (manifestes Steam et Epic, emplacements connus de Riot, Rockstar et FiveM)
/// et des jeux en cours d'exécution. Aucun fichier de jeu n'est ouvert en écriture ni modifié.
/// </summary>
public static class GameDetectionService
{
    public static Task<GameScan> ScanInstalledAsync() => Task.Run(ScanInstalled);

    private static GameScan ScanInstalled()
    {
        var notes = new List<string>();
        var found = new Dictionary<string, DetectedGame>();

        // Profils connus : toujours listés, « installé » seulement si trouvé.
        foreach (var k in KnownGames.All) found[k.Id] = new DetectedGame(k.Id, k.Name, "Profil PULSAR", null, null, false);

        try { ScanSteam(found, notes); } catch (Exception ex) when (IsIo(ex)) { notes.Add("Steam : lecture impossible (" + ex.Message + ")."); }
        try { ScanEpic(found, notes); } catch (Exception ex) when (IsIo(ex)) { notes.Add("Epic Games : lecture impossible (" + ex.Message + ")."); }
        try { ScanUbisoft(found); } catch (Exception ex) when (IsIo(ex)) { notes.Add("Ubisoft Connect : lecture impossible (" + ex.Message + ")."); }
        try { ScanUninstallEntries(found); } catch (Exception ex) when (IsIo(ex)) { notes.Add("Battle.net / EA app : lecture impossible (" + ex.Message + ")."); }
        try { ScanKnownLocations(found); } catch (Exception ex) when (IsIo(ex)) { notes.Add("Emplacements connus : " + ex.Message); }

        var list = found.Values.OrderByDescending(g => g.Installed).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new GameScan(list, notes);
    }

    private static bool IsIo(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private static string IdFor(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("fortnite")) return "fortnite";
        if (n.Contains("minecraft")) return "minecraft";
        if (n.Contains("valorant")) return "valorant";
        if (n.Contains("grand theft auto v") || n == "gta v" || n.Contains("fivem")) return "gta5";
        return "game-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name)))[..10].ToLowerInvariant();
    }

    private static void Add(Dictionary<string, DetectedGame> found, string name, string source, string? dir, string? exe, string? uri = null, string? cover = null)
    {
        var id = IdFor(name);
        if (found.TryGetValue(id, out var existing) && existing.Installed && id.StartsWith("game-")) return;
        var label = KnownGames.All.FirstOrDefault(k => k.Id == id)?.Name ?? name;
        found[id] = new DetectedGame(id, label, source, dir ?? existing?.InstallDirectory, exe ?? existing?.ExePath, true,
            uri ?? existing?.LaunchUri, cover ?? existing?.CoverUrl);
    }

    private static void ScanSteam(Dictionary<string, DetectedGame> found, List<string> notes)
    {
        string? steam = null;
        try { steam = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string; }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException) { }
        steam ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) return;

        var libraries = LauncherParsers.ParseSteamLibraries(File.ReadAllText(vdf)).ToList();
        libraries.Add(steam);
        foreach (var lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var manifest in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                var app = LauncherParsers.ParseSteamManifest(File.ReadAllText(manifest));
                if (app is null) continue;
                var dir = Path.Combine(apps, "common", app.InstallDir);
                if (Directory.Exists(dir)) Add(found, app.Name, "Steam", dir, null, app.LaunchUri, app.CoverUrl);
            }
        }
    }

    private static void ScanEpic(Dictionary<string, DetectedGame> found, List<string> notes)
    {
        var manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(manifests)) return;
        foreach (var item in Directory.EnumerateFiles(manifests, "*.item"))
        {
            var app = LauncherParsers.ParseEpicManifest(File.ReadAllText(item));
            if (app is null || !Directory.Exists(app.InstallLocation)) continue;
            string? exe = null;
            if (app.LaunchExecutable is { Length: > 0 } rel)
            {
                var full = Path.Combine(app.InstallLocation, rel);
                if (File.Exists(full)) exe = full;
            }
            Add(found, app.Name, "Epic Games", app.InstallLocation, exe, app.LaunchUri);
        }
    }

    private static void ScanUbisoft(Dictionary<string, DetectedGame> found)
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
        if (root is null) return;
        foreach (var id in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(id);
            var g = LauncherParsers.ParseUbisoftInstall(id, k?.GetValue("InstallDir") as string);
            if (g is null || !Directory.Exists(g.InstallDir)) continue;
            Add(found, g.Name, g.Platform, g.InstallDir, FindMainExe(g.InstallDir), "uplay://launch/" + id + "/0");
        }
    }

    /// <summary>Battle.net, EA app et Rockstar : lecture seule des entrées de désinstallation de Windows, classées par éditeur.</summary>
    private static void ScanUninstallEntries(Dictionary<string, DetectedGame> found)
    {
        foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
        {
            using var root = Registry.LocalMachine.OpenSubKey(path);
            if (root is null) continue;
            foreach (var sub in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(sub);
                if (k is null) continue;
                var g = LauncherParsers.ClassifyUninstall(new LauncherParsers.UninstallEntry(
                    k.GetValue("DisplayName") as string ?? "", k.GetValue("Publisher") as string, k.GetValue("InstallLocation") as string));
                if (g is null || !Directory.Exists(g.InstallDir)) continue;
                Add(found, g.Name, g.Platform, g.InstallDir, FindMainExe(g.InstallDir));
            }
        }
    }

    /// <summary>Exécutable principal d'un dossier : le plus gros .exe de premier niveau qui n'est pas un utilitaire. Null si ambigu.</summary>
    private static string? FindMainExe(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => !IsLauncherHelper(Path.GetFileNameWithoutExtension(f)))
                .Select(f => new FileInfo(f)).OrderByDescending(f => f.Length).FirstOrDefault()?.FullName;
        }
        catch (Exception ex) when (IsIo(ex)) { return null; }
    }

    private static void ScanKnownLocations(Dictionary<string, DetectedGame> found)
    {
        var sysDrive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";
        var valorant = Path.Combine(sysDrive, "Riot Games", "VALORANT");
        if (Directory.Exists(valorant)) Add(found, "VALORANT", "Riot Games", valorant, null);

        var fivem = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FiveM", "FiveM.exe");
        if (File.Exists(fivem)) Add(found, "FiveM", "FiveM", Path.GetDirectoryName(fivem), fivem);

        var rockstar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Rockstar Games", "Grand Theft Auto V", "GTA5.exe");
        if (File.Exists(rockstar)) Add(found, "Grand Theft Auto V", "Rockstar Games", Path.GetDirectoryName(rockstar), rockstar);
    }

    /// <summary>Jeux en cours : profils connus (par nom de processus) et jeux dont l'exécutable est dans le dossier d'installation.</summary>
    private static readonly HashSet<string> SystemProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "dwm.exe", "csrss.exe", "winlogon.exe", "svchost.exe", "searchhost.exe", "startmenuexperiencehost.exe",
        "shellexperiencehost.exe", "textinputhost.exe", "applicationframehost.exe", "systemsettings.exe", "taskmgr.exe",
        "msedgewebview2.exe", "runtimebroker.exe", "widgets.exe", "lockapp.exe",
    };

    /// <summary>Processus Windows qui n'ont aucun intérêt à être mesurés (ils ne sont pas proposés dans la liste manuelle).</summary>
    public static bool IsProtectedSystemProcess(string exe) => SystemProcesses.Contains(exe);

    public static IReadOnlyList<RunningGame> FindRunning(IReadOnlyList<DetectedGame> games)
    {
        var found = new List<(RunningGame Game, long Memory)>();
        var result = new List<RunningGame>();
        var dirs = games.Where(g => g.Installed && !string.IsNullOrEmpty(g.InstallDirectory)).ToList();
        Process[] processes;
        try { processes = Process.GetProcesses(); }
        catch (InvalidOperationException) { return result; }

        foreach (var p in processes)
        {
            try
            {
                var name = p.ProcessName;
                if (KnownGames.ByProcess(name) is { } known)
                {
                    var g = games.FirstOrDefault(x => x.Id == known.Id);
                    if (g is not null) found.Add((new RunningGame(g, name + ".exe", p.Id), Mem(p)));
                    continue;
                }
                string? path = null;
                try { path = p.MainModule?.FileName; }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
                if (path is null) continue;
                var game = dirs.FirstOrDefault(g => path.StartsWith(g.InstallDirectory!.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
                if (game is not null && !IsLauncherHelper(name)) found.Add((new RunningGame(game, name + ".exe", p.Id), Mem(p)));
            }
            finally { p.Dispose(); }
        }
        // Le plus gros processus d'un jeu en premier : c'est presque toujours le jeu lui-même, pas un assistant ou un lanceur.
        result.AddRange(found.OrderByDescending(f => f.Memory).Select(f => f.Game));
        return result.GroupBy(r => r.ProcessId).Select(g => g.First()).ToList();
    }

    private static long Mem(Process p)
    {
        try { return p.WorkingSet64; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return 0; }
    }

    private static bool IsLauncherHelper(string processName) =>
        processName.Equals("FiveM", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("EpicGamesLauncher", StringComparison.OrdinalIgnoreCase) ||
        processName.Contains("crashreport", StringComparison.OrdinalIgnoreCase) ||
        processName.Contains("unins", StringComparison.OrdinalIgnoreCase) ||
        processName.Contains("redist", StringComparison.OrdinalIgnoreCase) ||
        processName.Contains("EasyAntiCheat", StringComparison.OrdinalIgnoreCase) ||
        processName.Contains("BattlEye", StringComparison.OrdinalIgnoreCase);
}
