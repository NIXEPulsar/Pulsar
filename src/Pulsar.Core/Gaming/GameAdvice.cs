namespace Pulsar.Core.Gaming;

/// <summary>
/// Conseils par jeu. Ce sont des réglages à faire DANS le jeu (PULSAR ne modifie aucun fichier de jeu) ;
/// aucun gain de FPS n'est promis : utilisez la mesure FPS avant/après pour le vérifier.
/// </summary>
public static class GameAdvice
{
    private static readonly string[] Generic =
    {
        "Gardez le pilote graphique à jour depuis le site du fabricant (PULSAR n'installe jamais de pilote).",
        "Fermez navigateur, lanceurs et applications inutiles avant de jouer : ils consomment mémoire et processeur.",
        "Branchez un portable sur secteur et utilisez le Mode Gaming de PULSAR (mode Jeu, capture en arrière-plan, plan d'alimentation).",
        "Mesurez avant/après avec la mesure FPS de PULSAR : un écart de quelques pour cent est du bruit de mesure.",
    };

    private static readonly Dictionary<string, string[]> PerGame = new()
    {
        ["valorant"] = new[]
        {
            "Jeu surtout limité par le processeur : fermez les applications d'arrière-plan avant de lancer une partie.",
            "Paramètres vidéo : activez « Rendu multithread » si votre processeur a 4 cœurs ou plus.",
            "Baissez la qualité des matériaux, des détails et des textures : la charge graphique diminue sans gêner la lisibilité.",
            "Limitez les FPS à une valeur proche de la fréquence maximale de votre écran pour éviter la surchauffe inutile.",
        },
        ["fortnite"] = new[]
        {
            "Mode de rendu « Performances » : réduit nettement la charge, au prix d'un rendu visuel simplifié.",
            "Baissez la résolution 3D, la distance de vue et les ombres avant de toucher aux autres réglages.",
            "Sur un processeur modeste ou ancien, DirectX 11 peut être plus stable que DirectX 12 : testez et comparez les FPS mesurés.",
            "Évitez le plein écran exclusif si vous voulez l'overlay PULSAR : préférez le plein écran fenêtré.",
        },
        ["gta5"] = new[]
        {
            "Dans les options graphiques, surveillez la barre de mémoire vidéo : ne la dépassez pas.",
            "Densité de population, variété et distance d'affichage sont les réglages qui pèsent le plus sur le processeur (très sensible en GTA RP).",
            "Désactivez ou réduisez le MSAA et les ombres douces avancées : coûteux en GPU pour un gain visuel faible.",
            "GTA RP (FiveM) : fermez les autres lanceurs pendant la session ; un serveur chargé en scripts sollicite surtout le processeur.",
        },
        ["minecraft"] = new[]
        {
            "Réduisez la distance d'affichage (par ex. 8 à 12 chunks) : c'est le réglage le plus efficace.",
            "Graphismes « Rapide » et particules réduites allègent la charge sur les PC modestes.",
            "Java Edition : n'allouez pas toute votre RAM au jeu ; 4 Go suffisent pour la plupart des usages sans mods lourds.",
            "Des mods d'optimisation tiers existent pour Java Edition ; ils ne dépendent pas de PULSAR et sont à utiliser à vos risques.",
        },
    };

    public static IReadOnlyList<string> For(string gameId) =>
        (PerGame.TryGetValue(gameId, out var specific) ? specific : Array.Empty<string>()).Concat(Generic).ToList();
}
