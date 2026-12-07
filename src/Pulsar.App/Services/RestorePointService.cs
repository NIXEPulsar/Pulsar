using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using System.Security.Principal;

namespace Pulsar.App.Services;

public sealed record RestorePointResult(bool Created, string Message);

/// <summary>
/// Point de restauration Windows. PULSAR n'annonce « créé » que si Windows le confirme : le numéro de séquence
/// des points de restauration doit avoir augmenté. L'élévation (UAC) n'est demandée que pour cette action,
/// via une nouvelle instance de PULSAR sans interface qui exécute uniquement ceci puis se ferme.
/// </summary>
public static class RestorePointService
{
    public const string HelperArgument = "--create-restore-point";
    public const string Description = "PULSAR - avant optimisation";

    public const int ExitCreated = 0, ExitNotCreated = 2, ExitError = 3;

    public static bool IsAdministrator()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static long MaxSequence()
    {
        long max = 0;
        using var s = new ManagementObjectSearcher(@"root\default", "SELECT SequenceNumber FROM SystemRestore");
        foreach (var o in s.Get())
            if (long.TryParse(o["SequenceNumber"]?.ToString(), out var n)) max = Math.Max(max, n);
        return max;
    }

    /// <summary>Exécuté avec droits administrateur. Retourne un code de sortie ; 0 uniquement si Windows a confirmé.</summary>
    public static int CreateInProcess()
    {
        try
        {
            var before = MaxSequence();
            using var cls = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null);
            var p = cls.GetMethodParameters("CreateRestorePoint");
            p["Description"] = Description;
            p["RestorePointType"] = 12; // MODIFY_SETTINGS
            p["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
            var result = cls.InvokeMethod("CreateRestorePoint", p, null);
            if (Convert.ToInt32(result?["ReturnValue"] ?? -1) != 0) return ExitError;
            return MaxSequence() > before ? ExitCreated : ExitNotCreated;
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException)
        {
            App.Log("Point de restauration : " + ex.Message);
            return ExitError;
        }
    }

    public static async Task<RestorePointResult> CreateAsync()
    {
        int code;
        if (IsAdministrator()) code = await Task.Run(CreateInProcess);
        else
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return new RestorePointResult(false, "Chemin de l'application introuvable : aucun point de restauration créé.");
            try
            {
                using var process = Process.Start(new ProcessStartInfo(exe, HelperArgument) { Verb = "runas", UseShellExecute = true })
                                    ?? throw new InvalidOperationException("Processus non démarré.");
                await process.WaitForExitAsync();
                code = process.ExitCode;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return new RestorePointResult(false, "Élévation refusée : aucun point de restauration créé.");
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                App.Log("Élévation point de restauration : " + ex.Message);
                return new RestorePointResult(false, "Impossible de lancer l'élévation : aucun point de restauration créé.");
            }
        }

        return code switch
        {
            ExitCreated => new RestorePointResult(true, "Point de restauration créé (confirmé par Windows)."),
            ExitNotCreated => new RestorePointResult(false,
                "Windows n'a pas créé de point de restauration (protection du système désactivée, ou un point a déjà été créé dans les dernières 24 h). Aucun point n'a été créé."),
            _ => new RestorePointResult(false, "Échec de la création du point de restauration : aucun point n'a été créé."),
        };
    }
}
