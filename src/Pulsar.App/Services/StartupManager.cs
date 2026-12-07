using Microsoft.Win32;

namespace Pulsar.App.Services;

public enum StartupSource { RegistryUser, RegistryMachine, StartupFolder }

public sealed record StartupItem(string Name, string Command, StartupSource Source, bool Enabled, bool IsProtected);

/// <summary>
/// Programmes lancés au démarrage de Windows. Activer/désactiver utilise le même mécanisme que le Gestionnaire des
/// tâches (clé StartupApproved de l'utilisateur) : rien n'est supprimé, tout est réversible, aucun droit administrateur.
/// Les composants de sécurité de Windows sont listés mais jamais modifiables.
/// </summary>
public static class StartupManager
{
    private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRun = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedFolder = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    private static readonly string[] ProtectedMarkers =
        { "SecurityHealth", "Windows Defender", "WindowsDefender", "MsMpEng", "Defender", "Firewall", "Windows Security" };

    public static IReadOnlyList<StartupItem> List()
    {
        var items = new List<StartupItem>();
        ReadRunKey(Registry.CurrentUser, StartupSource.RegistryUser, items);
        ReadRunKey(Registry.LocalMachine, StartupSource.RegistryMachine, items);

        var folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        if (Directory.Exists(folder))
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(file);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                items.Add(new StartupItem(name, file, StartupSource.StartupFolder, IsEnabled(ApprovedFolder, name), IsProtected(name, file)));
            }
        return items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static void ReadRunKey(RegistryKey hive, StartupSource source, List<StartupItem> items)
    {
        try
        {
            using var key = hive.OpenSubKey(RunPath);
            if (key is null) return;
            foreach (var name in key.GetValueNames())
            {
                var command = key.GetValue(name)?.ToString() ?? "";
                items.Add(new StartupItem(name, command, source, IsEnabled(ApprovedRun, name), IsProtected(name, command)));
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            App.Log("Lecture démarrage : " + ex.Message);
        }
    }

    private static bool IsProtected(string name, string command) =>
        ProtectedMarkers.Any(m => name.Contains(m, StringComparison.OrdinalIgnoreCase) || command.Contains(m, StringComparison.OrdinalIgnoreCase));

    // Premier octet pair (02, 06) = activé ; impair (03, 07) = désactivé. Absent = activé.
    private static bool IsEnabled(string approvedPath, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(approvedPath);
        return key?.GetValue(name) is not byte[] { Length: > 0 } data || (data[0] & 1) == 0;
    }

    public static void SetEnabled(StartupItem item, bool enabled)
    {
        if (item.IsProtected) throw new InvalidOperationException("Composant de sécurité Windows : modification interdite.");
        var path = item.Source == StartupSource.StartupFolder ? ApprovedFolder : ApprovedRun;
        using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
        var data = new byte[12];
        if (enabled) data[0] = 2;
        else
        {
            data[0] = 3;
            BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
        }
        key.SetValue(item.Name, data, RegistryValueKind.Binary);
    }
}
