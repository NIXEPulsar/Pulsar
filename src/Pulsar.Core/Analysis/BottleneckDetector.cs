namespace Pulsar.Core.Analysis;

/// <summary>Moyennes mesurées sur une courte période de jeu. Une valeur absente (null) n'est jamais remplacée par une supposition.</summary>
public sealed record LoadSample(
    double? CpuLoad, double? GpuLoad, double? RamPercent, double? VramPercent, double? CpuTemp, double? GpuTemp);

/// <summary>
/// Cherche le composant qui limite les performances à partir de mesures réelles. C'est un indice, pas un verdict :
/// la charge totale du processeur peut paraître modérée alors qu'un seul cœur est saturé (jeux mal parallélisés).
/// </summary>
public static class BottleneckDetector
{
    public static IReadOnlyList<Finding> Analyze(LoadSample s)
    {
        var list = new List<Finding>();

        if (s.CpuLoad is { } cpu && s.GpuLoad is { } gpu)
        {
            if (gpu >= 95 && cpu < 85)
                list.Add(new(FindingSeverity.Info, "Limite : carte graphique",
                    $"GPU à {gpu:0} % pour un processeur à {cpu:0} %.",
                    "C'est la situation normale d'un jeu exigeant : baissez la résolution ou les réglages graphiques pour gagner des FPS."));
            else if (cpu >= 90 && gpu < 85)
                list.Add(new(FindingSeverity.Warning, "Limite : processeur",
                    $"Processeur à {cpu:0} % pour un GPU à {gpu:0} %.",
                    "Fermez les programmes en arrière-plan ; baisser la distance d'affichage, le nombre de PNJ ou d'objets soulage le processeur."));
            else if (cpu >= 90 && gpu >= 95)
                list.Add(new(FindingSeverity.Info, "Processeur et carte graphique tous deux très sollicités",
                    $"CPU {cpu:0} %, GPU {gpu:0} %.", "Les deux composants sont exploités à fond : la machine est utilisée au maximum de ses capacités."));
            else if (cpu < 85 && gpu < 85)
                list.Add(new(FindingSeverity.Info, "Aucun composant saturé",
                    $"CPU {cpu:0} %, GPU {gpu:0} %.",
                    "Les FPS sont peut-être plafonnés (V-Sync, limiteur) ou limités par un seul cœur du processeur, ce que la charge totale ne montre pas."));
        }
        else list.Add(new(FindingSeverity.Info, "Charge CPU/GPU non disponible",
            "Il manque au moins une des deux mesures.", "Rien n'est supposé : lancez le jeu et réessayez après quelques secondes."));

        if (s.RamPercent is { } ram && ram >= 90)
            list.Add(new(FindingSeverity.Warning, "Limite : mémoire (RAM)", $"{ram:0} % de la RAM utilisée.",
                "Fermez les navigateurs et applications inutiles ; une barrette supplémentaire peut aider si cela se répète."));
        if (s.VramPercent is { } vram && vram >= 92)
            list.Add(new(FindingSeverity.Warning, "Limite : mémoire vidéo (VRAM)", $"{vram:0} % de la VRAM utilisée.",
                "Baissez la qualité des textures ou la résolution."));
        if (s.CpuTemp is { } ct && ct >= 90)
            list.Add(new(FindingSeverity.Warning, "Processeur très chaud", $"{ct:0} °C en moyenne.",
                "À cette température le processeur peut réduire sa fréquence : vérifiez le refroidissement."));
        if (s.GpuTemp is { } gt && gt >= 85)
            list.Add(new(FindingSeverity.Warning, "Carte graphique très chaude", $"{gt:0} °C en moyenne.",
                "Vérifiez la ventilation du boîtier et la poussière sur la carte."));
        return list;
    }
}
