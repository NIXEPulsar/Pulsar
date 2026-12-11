namespace Pulsar.Core.Optimization;

/// <summary>
/// Check-up automatique (Premium) : une fois par semaine, seulement les nettoyages sans risque (fichiers temporaires et anciens
/// rapports de plantage). L'utilisateur l'active lui-même dans Settings ; rien d'autre n'est jamais appliqué automatiquement.
/// </summary>
public static class CheckupSchedule
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(7);
    public static readonly IReadOnlyList<string> AutomaticIds = new[] { "cleanup.temp-files", "cleanup.crash-dumps" };

    /// <summary>Dû si jamais lancé, si une semaine est passée, ou si la date enregistrée est dans le futur (horloge changée).</summary>
    public static bool IsDue(DateTimeOffset? last, DateTimeOffset now) =>
        last is not { } l || now - l >= Interval || l > now + TimeSpan.FromDays(1);
}
