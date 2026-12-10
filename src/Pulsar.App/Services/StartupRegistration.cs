using System.Diagnostics;
using Microsoft.Win32;

namespace Pulsar.App.Services;

/// <summary>
/// Démarrage automatique avec Windows. PULSAR demande les droits administrateur : Windows ne lance pas ces programmes depuis la clé
/// « Run » (l'élévation y est bloquée en silence). On crée donc une tâche planifiée « à l'ouverture de session » avec privilèges
/// maximaux, sans demande UAC à chaque démarrage. Totalement réversible : désactiver supprime la tâche (et l'ancienne valeur Run).
/// </summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Pulsar";
    private const string TaskName = "PULSAR - Demarrage";

    public static bool IsEnabled() => TaskExists() || LegacyRunValueExists();

    public static void SetEnabled(bool enabled)
    {
        RemoveLegacyRunValue();
        if (!enabled) { DeleteTask(); return; }
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Chemin de l'application introuvable.");
        // « --background » : au démarrage de Windows, PULSAR se place dans la zone de notification sans ouvrir de fenêtre.
        var user = Environment.UserDomainName + "\\" + Environment.UserName;
        var (code, output) = Schtasks($"/Create /F /TN \"{TaskName}\" /SC ONLOGON /RL HIGHEST /RU \"{user}\" /IT /TR \"\\\"{exe}\\\" --background\"");
        if (code != 0) throw new InvalidOperationException("Création de la tâche de démarrage refusée : " + output.Trim());
    }

    private static bool TaskExists() { try { return Schtasks($"/Query /TN \"{TaskName}\"").code == 0; } catch (Exception ex) { App.Log("Tâche de démarrage : " + ex.Message); return false; } }
    private static void DeleteTask() { try { if (TaskExists()) Schtasks($"/Delete /F /TN \"{TaskName}\""); } catch (Exception ex) { App.Log("Suppression de la tâche de démarrage : " + ex.Message); } }

    private static bool LegacyRunValueExists()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }
    private static void RemoveLegacyRunValue()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    private static (int code, string output) Schtasks(string args)
    {
        var psi = new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("schtasks introuvable.");
        var text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } throw new TimeoutException("schtasks ne répond pas."); }
        return (p.ExitCode, text);
    }
}
