namespace Pulsar.Core.Licensing;

/// <summary>
/// Ce que la version Démo permet gratuitement ; tout le reste demande PULSAR Premium.
/// Une seule source pour l'application et ses tests : la démo montre le PC, Premium applique et prouve.
/// </summary>
public static class DemoLimits
{
    /// <summary>
    /// Les réglages de l'Optimizer appliquables gratuitement : les moins impactants (confort et confidentialité), simples, sûrs et annulables.
    /// Les réglages qui changent vraiment les performances (alimentation, effets visuels, souris, capture, réseau…) restent Premium.
    /// </summary>
    public static readonly IReadOnlyList<string> FreeOptimizationIds = new[]
    {
        "gaming.game-mode", "system.tips-suggestions", "visual.menu-delay", "visual.transparency",
    };

    /// <summary>Les nettoyages du Check-up appliquables gratuitement : fichiers temporaires et anciens rapports de plantage.</summary>
    public static readonly IReadOnlyList<string> FreeCleanupIds = new[] { "cleanup.temp-files", "cleanup.crash-dumps" };

    public static bool IsCleanupFree(string id) => FreeCleanupIds.Contains(id, StringComparer.Ordinal);

    public static bool IsOptimizationFree(string id) => FreeOptimizationIds.Contains(id, StringComparer.Ordinal);

    /// <summary>Durée d'essai de la mesure FPS et de l'overlay, par session de jeu.</summary>
    public static readonly TimeSpan OverlayTrial = TimeSpan.FromMinutes(10);
}

/// <summary>Compte à rebours d'un essai : démarre au premier usage, expire après la durée donnée, se réarme pour une nouvelle session.</summary>
public sealed class TrialClock
{
    private readonly Func<DateTime> _now;
    private DateTime? _start;

    public TrialClock(TimeSpan duration, Func<DateTime>? now = null) { Duration = duration; _now = now ?? (() => DateTime.UtcNow); }

    public TimeSpan Duration { get; }
    public bool Started => _start is not null;
    public TimeSpan Remaining => _start is null ? Duration : TimeSpan.FromTicks(Math.Max(0, (Duration - (_now() - _start.Value)).Ticks));
    public bool IsExpired => _start is not null && Remaining == TimeSpan.Zero;

    /// <summary>Démarre l'essai s'il ne l'est pas ; dit si l'usage est encore permis.</summary>
    public bool TryUse() { _start ??= _now(); return !IsExpired; }

    /// <summary>Nouvelle session de jeu : l'essai repart de zéro.</summary>
    public void Reset() => _start = null;
}
