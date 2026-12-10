using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Pulsar.App.Services;

public sealed record InstalledProgram(string Name, string Publisher, string Version, string UninstallCommand, string? InstallLocation, long SizeKb);
public sealed record LeftoverFolder(string Path, long SizeBytes);

/// <summary>Liste des programmes installés (registre Windows « Uninstall »), lancement de leur désinstalleur officiel, puis recherche
/// des dossiers qu'il a laissés. Rien n'est supprimé sans confirmation ; la suppression passe par la Corbeille (récupérable).</summary>
public static class InstalledProgramsService
{
    private static readonly string[] Roots =
    {
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
    };

    public static IReadOnlyList<InstalledProgram> List()
    {
        var map = new Dictionary<string, InstalledProgram>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, subKey) in Roots.Select(r => (Registry.LocalMachine, r)).Append((Registry.CurrentUser, Roots[0])))
        {
            try
            {
                using var root = hive.OpenSubKey(subKey);
                if (root is null) continue;
                foreach (var name in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(name);
                    if (k is null) continue;
                    var display = (k.GetValue("DisplayName") as string)?.Trim();
                    var cmd = (k.GetValue("UninstallString") as string)?.Trim();
                    if (string.IsNullOrEmpty(display) || string.IsNullOrEmpty(cmd)) continue;
                    if (k.GetValue("SystemComponent") is int sc && sc == 1) continue;        // composants cachés
                    if (k.GetValue("ParentKeyName") is not null) continue;                    // correctifs et sous-composants
                    if (display.StartsWith("Update for", StringComparison.OrdinalIgnoreCase) || display.StartsWith("Security Update", StringComparison.OrdinalIgnoreCase)) continue;
                    var loc = (k.GetValue("InstallLocation") as string)?.Trim().Trim('"');
                    var size = k.GetValue("EstimatedSize") is int kb ? kb : 0;
                    map[display] = new InstalledProgram(display, (k.GetValue("Publisher") as string) ?? "", (k.GetValue("DisplayVersion") as string) ?? "", cmd, string.IsNullOrEmpty(loc) ? null : loc, size);
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { App.Log("Programmes installés : " + ex.Message); }
        }
        return map.Values.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Découpe « "C:\x\unins000.exe" /SILENT » ou « MsiExec.exe /X{GUID} » en programme + arguments.</summary>
    public static (string File, string Args) SplitCommand(string command)
    {
        var c = command.Trim();
        if (c.StartsWith('"')) { var end = c.IndexOf('"', 1); if (end > 0) return (c[1..end], c[(end + 1)..].Trim()); }
        var i = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? (c[..(i + 4)], c[(i + 4)..].Trim()) : (c, "");
    }

    public static bool Uninstall(InstalledProgram p)
    {
        var (file, args) = SplitCommand(p.UninstallCommand);
        try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }); return true; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { App.Log("Désinstallation : " + ex.Message); return false; }
    }

    /// <summary>Mot-clé de recherche : le nom sans numéros de version ni mots génériques.</summary>
    public static string Keyword(string name)
    {
        var cleaned = System.Text.RegularExpressions.Regex.Replace(name, @"\(.*?\)|\b\d[\d.]*\b|\b(x64|x86|64-bit|32-bit)\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim();
    }

    private static readonly string[] NeverTouch = { "microsoft", "windows", "common files", "windowsapps", "intel", "nvidia corporation", "amd", "realtek", "packages", "temp", "programs" };

    /// <summary>Dossiers de premier niveau (Program Files, ProgramData, AppData) dont le nom contient celui du programme.</summary>
    public static IReadOnlyList<LeftoverFolder> FindLeftovers(InstalledProgram p)
    {
        var key = Keyword(p.Name);
        var result = new List<LeftoverFolder>();
        if (key.Length < 4) return result;
        var bases = new[]
        {
            Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        }.Where(b => !string.IsNullOrEmpty(b) && Directory.Exists(b)).Distinct(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string dir) { if (Directory.Exists(dir) && seen.Add(dir)) result.Add(new LeftoverFolder(dir, SafeSize(dir))); }
        if (p.InstallLocation is { } loc && IsSafeTarget(loc)) Add(loc);
        foreach (var b in bases)
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(b))
                {
                    var n = System.IO.Path.GetFileName(dir);
                    if (NeverTouch.Any(x => n.Equals(x, StringComparison.OrdinalIgnoreCase) || n.StartsWith(x + " ", StringComparison.OrdinalIgnoreCase))) continue;
                    if (n.Contains(key, StringComparison.OrdinalIgnoreCase)) Add(dir);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        }
        return result;
    }

    /// <summary>Refuse les racines de disque, les dossiers système et tout ce qui n'est pas sous Program Files, ProgramData ou AppData.</summary>
    public static bool IsSafeTarget(string path)
    {
        try
        {
            var full = System.IO.Path.GetFullPath(path).TrimEnd('\\');
            var allowed = new[]
            {
                Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            }.Where(a => !string.IsNullOrEmpty(a)).Select(a => System.IO.Path.GetFullPath(a!).TrimEnd('\\')).ToList();
            if (allowed.Any(a => a.Equals(full, StringComparison.OrdinalIgnoreCase))) return false;               // jamais le dossier parent lui-même
            return allowed.Any(a => full.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase))
                && !NeverTouch.Take(4).Any(x => full.Contains("\\" + x + "\\", StringComparison.OrdinalIgnoreCase) || full.EndsWith("\\" + x, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    public static bool SendToRecycleBin(string path)
    {
        if (!IsSafeTarget(path) || !Directory.Exists(path)) return false;
        try
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { App.Log("Corbeille : " + ex.Message); return false; }
    }

    private static long SafeSize(string dir)
    {
        long total = 0;
        try { foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })) total += f.Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return total;
    }
}
