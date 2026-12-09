using System.Runtime.InteropServices;
using System.Text.Json;
using Pulsar.Core.Optimization;

namespace Pulsar.App.Services;

/// <summary>
/// Veille des ports USB sur secteur : réglage officiel du plan d'alimentation (« Paramètres USB », « Paramètre de suspension sélective USB »).
/// Quand elle est active, Windows peut endormir un port USB inutilisé : une souris, un clavier ou un casque peut alors mettre un instant à se réveiller ou se déconnecter.
/// </summary>
public sealed class UsbSuspendOptimization : IOptimization
{
    public const string OptimizationId = "peripherals.usb-suspend";
    private static readonly Guid SubGroup = new("2a737441-1930-4402-8d77-b2bebba308a3");
    private static readonly Guid Setting = new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");

    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);

    private sealed record Backup(Guid Scheme, uint Value);

    public string Id => OptimizationId;
    public string Title => "Ports USB : veille désactivée (sur secteur)";
    public string Description => "Empêche Windows d'endormir les ports USB quand le PC est branché.";
    public string Consequences => "Les ports USB restent alimentés : consommation électrique très légèrement plus élevée sur secteur. Sur batterie, rien ne change.";
    public string Justification => "Paramètre officiel « Paramètre de suspension sélective USB » du plan d'alimentation actif, valeur sur secteur : 0 = désactivé, 1 = activé (valeur par défaut de Windows).";
    public bool RequiresAdministrator => false;
    public bool IsReversible => true;

    private static bool TryRead(out Guid scheme, out uint value)
    {
        value = 0;
        scheme = PowerPlans.GetActive() ?? Guid.Empty;
        if (scheme == Guid.Empty) return false;
        var s = scheme; var sub = SubGroup; var set = Setting;
        return PowerReadACValueIndex(IntPtr.Zero, ref s, ref sub, ref set, out value) == 0;
    }

    private static bool TryWrite(Guid scheme, uint value)
    {
        var s = scheme; var sub = SubGroup; var set = Setting;
        if (PowerWriteACValueIndex(IntPtr.Zero, ref s, ref sub, ref set, value) != 0) return false;
        if (PowerPlans.GetActive() == scheme) PowerPlans.SetActive(scheme);   // réapplique le plan pour une prise en compte immédiate
        return true;
    }

    public static bool? IsDisabled() => TryRead(out _, out var v) ? v == 0 : null;

    public Task<InspectionResult> InspectAsync(CancellationToken ct) =>
        Task.FromResult(!TryRead(out _, out var v)
            ? InspectionResult.NotNeeded("Ce réglage n'existe pas sur ce PC.")
            : v == 0 ? InspectionResult.Applied("La veille des ports USB est déjà désactivée sur secteur.")
                     : InspectionResult.NotNeeded("La veille USB est active (réglage par défaut de Windows) : à désactiver seulement si un périphérique se déconnecte ou tarde à réagir."));

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        if (!TryRead(out var scheme, out var v)) throw new InvalidOperationException("Réglage illisible : aucune modification.");
        return Task.FromResult(JsonSerializer.Serialize(new Backup(scheme, v)));
    }

    public Task ApplyAsync(CancellationToken ct)
    {
        if (!TryRead(out var scheme, out _) || !TryWrite(scheme, 0)) throw new InvalidOperationException("Windows a refusé la modification du plan d'alimentation.");
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync(CancellationToken ct) => Task.FromResult(TryRead(out _, out var v) && v == 0);

    public Task RestoreAsync(string backup, CancellationToken ct)
    {
        var b = JsonSerializer.Deserialize<Backup>(backup) ?? throw new InvalidOperationException("Sauvegarde illisible.");
        if (!TryWrite(b.Scheme, b.Value)) throw new InvalidOperationException("Windows a refusé la restauration du réglage.");
        return Task.CompletedTask;
    }
}
