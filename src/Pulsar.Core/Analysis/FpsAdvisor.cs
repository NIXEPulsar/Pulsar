using Pulsar.Core.Localization;

namespace Pulsar.Core.Analysis;

public enum FpsImpact { High, Medium, Low }

/// <summary>Comment le constat se corrige : <c>Auto</c> = PULSAR sait le faire (confirmé, sauvegardé, annulable) ; <c>Manual</c> = à faire soi-même (BIOS, déménager un jeu…) ; <c>None</c> = information.</summary>
public enum FpsFixKind { None, Auto, Manual }

/// <param name="FixOptimizationId">Pour <see cref="FpsFixKind.Auto"/> : identifiant de l'optimisation du moteur qui applique la correction.</param>
public sealed record FpsFinding(string Id, FpsImpact Impact, string Title, string Found, string Why, string Fix, FpsFixKind FixKind, string? FixOptimizationId = null);

public enum PowerPlanKind { Unknown, PowerSaver, Balanced, HighPerformance, Ultimate }

public sealed record GameDriveInfo(string GameName, bool OnHdd);

/// <summary>Ce que PULSAR a lu sur le PC. Une valeur inconnue (null) ne produit jamais de constat : on ne devine pas.</summary>
public sealed record DriveSpace(string Name, double FreePercent, double FreeGb, bool HoldsGames);

public sealed record FpsCheckInputs(
    int? DisplayCurrentHz, int? DisplayMaxHz,
    int? RamConfiguredMhz, int? RamRatedMhz, int? RamModuleCount,
    bool IsLaptop, bool OnBattery,
    PowerPlanKind PowerPlan,
    bool HasIntegratedAndDiscreteGpu,
    IReadOnlyList<GameDriveInfo> GameDrives,
    int? GpuDriverAgeDays = null,
    bool GpuHasNoVendorDriver = false,
    bool? MemoryIntegrityOn = null,
    IReadOnlyList<DriveSpace>? Drives = null,
    int? CpuTempC = null, int? CpuLoadPercent = null,
    int? GpuTempC = null, int? GpuLoadPercent = null);

/// <summary>
/// Cherche les mauvaises configurations qui coûtent réellement des images par seconde. Logique pure (testée) :
/// aucun constat sans mesure ni lecture réelle, et aucune promesse de gain chiffré.
/// </summary>
public static class FpsAdvisor
{
    /// <summary>Écart minimal pour parler d'écran sous-exploité (60 → 75 Hz n'est pas un vrai gain).</summary>
    public const int MinRefreshGainHz = 20;
    /// <summary>En dessous de ce rapport vitesse réelle / vitesse prévue, la mémoire est considérée comme bridée.</summary>
    public const double RamBrakeRatio = 0.85;
    /// <summary>Âge à partir duquel on parle de pilote graphique ancien.</summary>
    public const int OldDriverDays = 365;
    public const double LowDiskPercent = 10, LowDiskGb = 20;
    public const int HotCpuLimitC = 95, HotCpuIdleC = 80, HotGpuLimitC = 90, HotGpuIdleC = 70;

    public static IReadOnlyList<FpsFinding> Analyze(FpsCheckInputs i)
    {
        var list = new List<FpsFinding>();

        if (i.DisplayCurrentHz is { } cur && i.DisplayMaxHz is { } max && max >= cur + MinRefreshGainHz)
            list.Add(new FpsFinding("display.refresh", FpsImpact.High,
                "Votre écran n'affiche pas à sa vitesse maximale",
                $"Votre écran est réglé sur {cur} Hz alors qu'il peut afficher {max} Hz à la même résolution.",
                $"À {cur} Hz, votre écran n'affiche jamais plus de {cur} images par seconde, même si votre PC en produit davantage. À {max} Hz, le jeu paraît aussi plus fluide et plus réactif.",
                $"PULSAR peut passer l'écran à {max} Hz. Le réglage précédent est sauvegardé et peut être remis dans Security & Recovery.",
                FpsFixKind.Auto, "display.refresh-rate"));

        if (i.RamConfiguredMhz is { } cfg && i.RamRatedMhz is { } rated && rated > 0 && cfg > 0 && cfg < rated * RamBrakeRatio)
            list.Add(new FpsFinding("ram.profile", FpsImpact.High,
                "Votre mémoire (RAM) tourne plus lentement que prévu",
                $"Vos barrettes sont prévues pour {rated} MHz mais tournent à {cfg} MHz : le profil XMP / EXPO est probablement désactivé dans le BIOS.",
                "Une RAM bridée réduit les FPS, surtout sur les processeurs AMD Ryzen et dans les jeux qui dépendent beaucoup du processeur. C'est l'un des réglages les plus oubliés.",
                "Redémarrez le PC, entrez dans le BIOS (touche Suppr ou F2 au démarrage), puis activez « XMP » (Intel) ou « EXPO / DOCP » (AMD) et enregistrez. PULSAR ne modifie pas le BIOS pour vous : c'est volontaire.",
                FpsFixKind.Manual));

        if (i.RamModuleCount == 1 && !i.IsLaptop)
            list.Add(new FpsFinding("ram.single", FpsImpact.Medium,
                "Une seule barrette de mémoire : simple canal",
                "Un seul module de RAM est installé : la mémoire fonctionne en simple canal.",
                "Deux barrettes identiques (double canal) doublent la bande passante de la mémoire, ce qui aide surtout les cartes graphiques intégrées et plusieurs jeux très gourmands en processeur.",
                "Ajoutez une seconde barrette identique à la première, dans le bon emplacement (voir le manuel de la carte mère).",
                FpsFixKind.Manual));

        if (!i.OnBattery && i.PowerPlan == PowerPlanKind.PowerSaver)
            list.Add(new FpsFinding("power.saver", FpsImpact.High,
                "Le plan d'alimentation « Économie d'énergie » est actif",
                "Windows est réglé pour brider le processeur afin d'économiser l'énergie, alors que le PC est branché.",
                "Le processeur reste à basse fréquence et réagit plus lentement : les FPS et la fluidité en souffrent.",
                "PULSAR peut activer le plan « Performances élevées ». Le plan d'origine est sauvegardé et peut être remis.",
                FpsFixKind.Auto, "power.high-performance"));
        else if (!i.OnBattery && i.PowerPlan == PowerPlanKind.Balanced)
            list.Add(new FpsFinding("power.balanced", FpsImpact.Low,
                "Plan d'alimentation « Équilibré »",
                "Windows utilise le plan Équilibré, qui laisse le processeur monter en fréquence avec un léger délai.",
                "Sur certains PC, le plan Performances élevées réduit un peu les micro-saccades. Le gain est faible et dépend du PC : mesurez avant et après avec Benchmark.",
                "PULSAR peut activer le plan « Performances élevées » (sauvegardé et annulable). Sur un portable, la batterie s'use plus vite.",
                FpsFixKind.Auto, "power.high-performance"));

        var onHdd = i.GameDrives.Where(g => g.OnHdd).Select(g => g.GameName).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();
        if (onHdd.Count > 0)
            list.Add(new FpsFinding("storage.hdd", FpsImpact.Medium,
                onHdd.Count == 1 ? "Un jeu est installé sur un disque dur lent" : "Des jeux sont installés sur un disque dur lent",
                "Installés sur un disque dur (HDD) : " + string.Join(", ", onHdd) + ".",
                "Un disque dur charge les niveaux bien plus lentement qu'un SSD et peut provoquer des saccades quand le jeu charge des éléments en cours de partie. Cela ne change pas les FPS moyens, mais les à-coups.",
                "Déplacez ces jeux sur un SSD (Steam : clic droit sur le jeu, Propriétés, Installés, Déplacer le dossier d'installation).",
                FpsFixKind.Manual));

        if (i.HasIntegratedAndDiscreteGpu && i.IsLaptop)
            list.Add(new FpsFinding("gpu.dual", FpsImpact.Medium,
                "Deux cartes graphiques : vérifiez que le jeu utilise la plus puissante",
                "Ce portable a une carte graphique intégrée et une carte dédiée.",
                "Si un jeu démarre sur la carte intégrée par erreur, les FPS peuvent être divisés par plusieurs fois.",
                "Dans l'onglet Gaming, ouvrez le jeu et utilisez « GPU hautes performances pour ce jeu… ».",
                FpsFixKind.Manual));

        if (i.GpuHasNoVendorDriver)
            list.Add(new FpsFinding("gpu.nodriver", FpsImpact.High,
                "Aucun vrai pilote de carte graphique installé",
                "Windows utilise le pilote d'affichage de base (« Microsoft Basic Display Adapter »).",
                "Sans le pilote du fabricant, la carte graphique n'est presque pas utilisée : les jeux tournent extrêmement lentement.",
                "Téléchargez le pilote sur le site du fabricant (NVIDIA, AMD ou Intel) et installez-le. PULSAR ne télécharge pas de pilote.",
                FpsFixKind.Manual));
        else if (i.GpuDriverAgeDays is { } age && age >= OldDriverDays)
            list.Add(new FpsFinding("gpu.driver", FpsImpact.Medium,
                "Le pilote de votre carte graphique est ancien",
                $"Le pilote date d'environ {Math.Max(1, age / 30)} mois.",
                "Les nouveaux pilotes corrigent des bogues et optimisent les jeux sortis depuis : un pilote d'il y a plus d'un an peut coûter des FPS et causer des plantages dans les jeux récents.",
                "Installez le dernier pilote depuis le site du fabricant (NVIDIA, AMD ou Intel). PULSAR ne télécharge ni ne modifie de pilote.",
                FpsFixKind.Manual));

        if (i.MemoryIntegrityOn == true)
            list.Add(new FpsFinding("security.hvci", FpsImpact.Low,
                "L'intégrité de la mémoire (sécurité Windows) est active",
                "Cette protection fait tourner une partie de Windows dans un espace isolé.",
                "Sur certains PC, surtout avec un processeur ancien, elle peut coûter quelques pourcents de FPS dans des jeux gourmands en processeur. Le gain à la couper est faible et variable, et elle protège contre des logiciels malveillants.",
                "PULSAR ne la désactive pas. Si vous voulez la tester malgré tout : Sécurité Windows, Sécurité de l'appareil, Isolation du noyau. Mesurez avant et après avec Benchmark, et remettez-la si le gain est nul.",
                FpsFixKind.Manual));

        var lowDisks = (i.Drives ?? Array.Empty<DriveSpace>()).Where(d => d.FreePercent < LowDiskPercent || d.FreeGb < LowDiskGb).ToList();
        if (lowDisks.Count > 0)
            list.Add(new FpsFinding("disk.low", FpsImpact.Medium,
                lowDisks.Count == 1 ? "Un disque est presque plein" : "Des disques sont presque pleins",
                string.Join(", ", lowDisks.Select(d => $"{d.Name} : {d.FreeGb:0} Go libres ({d.FreePercent:0} %)")) + ".",
                "Un disque presque plein ralentit Windows (fichier d'échange, mises à jour) et peut causer des saccades de chargement, surtout sur SSD.",
                "Libérez de la place : l'Optimizer propose un nettoyage, et vous pouvez désinstaller des jeux que vous ne lancez plus.",
                FpsFixKind.Manual));

        if (i.CpuTempC is { } ct && (ct >= HotCpuLimitC || ct >= HotCpuIdleC && i.CpuLoadPercent is { } cl && cl < 25))
            list.Add(new FpsFinding("thermal.cpu", FpsImpact.High,
                ct >= HotCpuLimitC ? "Le processeur est à sa limite de température" : "Le processeur est très chaud alors qu'il ne fait presque rien",
                $"Le processeur est à {ct} °C" + (i.CpuLoadPercent is { } l ? $" avec {l} % d'utilisation." : "."),
                "Un processeur trop chaud réduit sa fréquence pour se protéger (throttling) : les FPS chutent, surtout après quelques minutes de jeu.",
                "Nettoyez la poussière du ventirad et du boîtier, vérifiez que les ventilateurs tournent, améliorez la circulation d'air et, si le PC a plus de 3 ou 4 ans, remplacez la pâte thermique.",
                FpsFixKind.Manual));

        if (i.GpuTempC is { } gt && (gt >= HotGpuLimitC || gt >= HotGpuIdleC && i.GpuLoadPercent is { } gl && gl < 15))
            list.Add(new FpsFinding("thermal.gpu", gt >= HotGpuLimitC ? FpsImpact.High : FpsImpact.Medium,
                gt >= HotGpuLimitC ? "La carte graphique est à sa limite de température" : "La carte graphique est chaude alors qu'elle ne fait presque rien",
                $"La carte graphique est à {gt} °C" + (i.GpuLoadPercent is { } g2 ? $" avec {g2} % d'utilisation." : "."),
                "Une carte graphique trop chaude baisse ses fréquences pour se protéger : les FPS chutent en pleine partie.",
                "Nettoyez la poussière, vérifiez que les ventilateurs de la carte tournent et que le boîtier est bien ventilé. Une courbe de ventilateur plus agressive peut aider.",
                FpsFixKind.Manual));

        return list.OrderBy(f => f.Impact).ToList();
    }

    public static string ImpactLabel(FpsImpact i) => i switch
    {
        FpsImpact.High => "Impact élevé",
        FpsImpact.Medium => "Impact moyen",
        _ => "Impact faible",
    };
}

/// <summary>Un mode d'affichage proposé par le pilote de l'écran.</summary>
public sealed record DisplayMode(int Width, int Height, int BitsPerPixel, int Hz, bool Interlaced);

public static class DisplayModes
{
    /// <summary>Fréquence maximale disponible pour la résolution et la profondeur de couleur actuelles (modes entrelacés et valeurs « par défaut » ignorés).</summary>
    public static int? MaxHzFor(DisplayMode current, IEnumerable<DisplayMode> available)
    {
        var hz = available.Where(m => m.Width == current.Width && m.Height == current.Height && m.BitsPerPixel == current.BitsPerPixel && !m.Interlaced && m.Hz > 1)
                          .Select(m => m.Hz).DefaultIfEmpty(0).Max();
        return hz > 1 ? hz : null;
    }
}

public static class GpuClassifier
{
    /// <summary>Carte graphique intégrée au processeur (Intel UHD/Iris/HD, Radeon Graphics des Ryzen). Les Intel Arc sont des cartes dédiées.</summary>
    public static bool IsIntegrated(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var n = name.ToLowerInvariant();
        if (n.Contains("arc")) return false;
        return n.Contains("uhd graphics") || n.Contains("hd graphics") || n.Contains("iris") || n.Contains("radeon(tm) graphics") || n.Contains("radeon graphics") || n.Contains("vega") && n.Contains("graphics");
    }

    public static bool IsDiscrete(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var n = name.ToLowerInvariant();
        if (IsIntegrated(name)) return false;
        return n.Contains("geforce") || n.Contains("nvidia") || n.Contains("radeon rx") || n.Contains("radeon pro") || n.Contains("quadro") || n.Contains("rtx") || n.Contains("gtx") || n.Contains("arc");
    }
}
