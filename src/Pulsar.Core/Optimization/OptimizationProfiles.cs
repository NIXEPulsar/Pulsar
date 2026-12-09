namespace Pulsar.Core.Optimization;

/// <summary>
/// Profil d'optimisation : une présélection de réglages du catalogue, jamais une application automatique.
/// <see cref="RecommendedIds"/> : retenus seulement si l'analyse du PC les juge utiles ; <see cref="ForcedIds"/> : retenus dès qu'ils ne sont pas déjà appliqués
/// (choix de préférence, comme l'apparence de Windows). L'utilisateur voit et peut modifier chaque case avant de valider.
/// </summary>
public sealed record OptimizationProfile(string Key, string Name, string Summary, string Tradeoffs,
    IReadOnlyList<string> RecommendedIds, IReadOnlyList<string> ForcedIds)
{
    public bool Includes(string optimizationId, bool recommendedByAnalysis) =>
        ForcedIds.Contains(optimizationId) || (recommendedByAnalysis && RecommendedIds.Contains(optimizationId));
}

public static class OptimizationProfiles
{
    public const string Balanced = "balanced", Gaming = "gaming", Maximum = "max", Custom = "custom";

    private static readonly string[] BalancedIds =
        { "gaming.game-mode", "system.background-apps", "cleanup.temp-files", "cleanup.crash-dumps" };
    private static readonly string[] GamingRecommended =
        BalancedIds.Concat(new[] { "gaming.background-capture", "power.high-performance" }).ToArray();
    private static readonly string[] GamingForced = { "input.mouse-precision" };
    private static readonly string[] MaxForced =
        GamingForced.Concat(new[] { "visual.performance", "visual.transparency", "system.tips-suggestions", "visual.menu-delay" }).ToArray();

    public static IReadOnlyList<OptimizationProfile> All { get; } = new[]
    {
        new OptimizationProfile(Balanced, "Équilibré",
            "Réglages sûrs, sans contrepartie notable : mode Jeu, applications Store en arrière-plan (Windows 10), nettoyage des fichiers temporaires et des rapports de plantage. Pour l'usage de tous les jours.",
            "Aucune gêne au quotidien.",
            BalancedIds, Array.Empty<string>()),
        new OptimizationProfile(Gaming, "Gaming",
            "Équilibré, plus : capture vidéo en arrière-plan désactivée, plan d'alimentation hautes performances et pointeur sans accélération.",
            "Plan hautes performances : plus de consommation et de chaleur (autonomie réduite sur portable). Plus de clips automatiques de la Game Bar. La souris perd l'accélération de Windows.",
            GamingRecommended, GamingForced),
        new OptimizationProfile(Maximum, "Performance maximale",
            "Gaming, plus : effets visuels de Windows réduits, transparence et suggestions désactivées, menus plus rapides. Ces réglages allègent surtout le bureau : le gain en jeu reste modeste.",
            "Windows est moins animé et sans transparence ; les suggestions et astuces disparaissent. Réversible à tout moment.",
            GamingRecommended, MaxForced),
        new OptimizationProfile(Custom, "Personnalisé",
            "Vous cochez vous-même chaque réglage ci-dessous. Les applications à fermer et les programmes au démarrage se choisissent toujours à la main.",
            "Selon vos choix.",
            Array.Empty<string>(), Array.Empty<string>()),
    };

    public static OptimizationProfile Get(string? key) =>
        All.FirstOrDefault(p => p.Key == key) ?? All[^1];
}
