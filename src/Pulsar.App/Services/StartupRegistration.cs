using Microsoft.Win32;

namespace Pulsar.App.Services;

/// <summary>
/// Démarrage automatique avec Windows : une valeur dans HKCU\...\Run (utilisateur courant, sans droits
/// administrateur). Totalement réversible : désactiver supprime exactement cette valeur.
/// </summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Pulsar";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }

    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Chemin de l'application introuvable.");
            // « --background » : au démarrage de Windows, PULSAR se place dans la zone de notification sans ouvrir de fenêtre.
            key.SetValue(ValueName, "\"" + exe + "\" --background", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
