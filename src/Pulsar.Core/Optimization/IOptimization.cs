namespace Pulsar.Core.Optimization;

/// <summary>
/// Une optimisation Windows atomique, documentée et réversible.
/// Chaque implémentation n'utilise que des fonctions contrôlées (jamais de commande arbitraire).
/// </summary>
public interface IOptimization
{
    /// <summary>Identifiant stable (ex. "gamemode.enable").</summary>
    string Id { get; }
    string Title { get; }
    string Description { get; }

    /// <summary>Conséquences à expliquer à l'utilisateur avant validation.</summary>
    string Consequences { get; }

    /// <summary>Justification précise (obligatoire pour toute modification du registre).</summary>
    string Justification { get; }

    bool RequiresAdministrator { get; }

    /// <summary>Faux si la modification ne peut pas être annulée automatiquement.</summary>
    bool IsReversible { get; }

    /// <summary>Examine le système : l'optimisation est-elle pertinente ici ?</summary>
    Task<InspectionResult> InspectAsync(CancellationToken ct);

    /// <summary>Capture l'état actuel concerné, sous une forme exploitable par <see cref="RestoreAsync"/>.</summary>
    Task<string> CaptureBackupAsync(CancellationToken ct);

    Task ApplyAsync(CancellationToken ct);

    /// <summary>Relit l'état réel du système et confirme que la modification est bien en place.</summary>
    Task<bool> VerifyAsync(CancellationToken ct);

    Task RestoreAsync(string backup, CancellationToken ct);
}

public sealed record InspectionResult(bool IsRecommended, string Reason, bool AlreadyApplied = false)
{
    public static InspectionResult Recommended(string reason) => new(true, reason);
    public static InspectionResult NotNeeded(string reason) => new(false, reason);
    public static InspectionResult Applied(string reason) => new(false, reason, true);
}
