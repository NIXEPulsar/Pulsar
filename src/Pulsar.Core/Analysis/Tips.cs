namespace Pulsar.Core.Analysis;

/// <summary>Astuces générales et vérifiables, affichées une par jour sur le Dashboard (aucun gain chiffré inventé).</summary>
public static class Tips
{
    public static readonly IReadOnlyList<string> All = new[]
    {
        "Activez le profil XMP (Intel) ou EXPO (AMD) dans le BIOS : sans lui, la mémoire vive tourne souvent à une fréquence plus basse que celle annoncée.",
        "Branchez l'écran sur la carte graphique, pas sur la carte mère : sinon l'image peut passer par la puce graphique du processeur, bien moins puissante.",
        "Vérifiez que l'écran tourne à sa fréquence maximale (144 Hz, 165 Hz…) dans Paramètres Windows › Affichage › Affichage avancé.",
        "Un câble Ethernet donne un ping plus stable que le Wi-Fi, surtout quand d'autres appareils utilisent la connexion.",
        "Installez vos jeux sur un SSD : les chargements sont bien plus courts qu'avec un disque dur.",
        "Gardez de l'espace libre sur le disque système : Windows en a besoin pour ses mises à jour et sa mémoire virtuelle.",
        "Mettez à jour le pilote de la carte graphique depuis le site du fabricant, surtout avant de lancer un jeu récent.",
        "Fermez le navigateur avant de jouer : avec beaucoup d'onglets ouverts, il peut occuper plusieurs Go de mémoire.",
        "Sur un PC portable, jouez branché sur secteur : sur batterie, le processeur et la carte graphique sont bridés.",
        "Dépoussiérez le PC régulièrement : des composants trop chauds baissent leur fréquence pour se protéger.",
        "Le 1 % low mesure les pires images : c'est lui qui révèle les saccades, plus que le FPS moyen.",
        "Si un jeu saccade, désactivez les superpositions inutiles (Discord, Steam, Xbox Game Bar) : chacune dessine par-dessus le jeu.",
        "Pendant une partie en ligne, évitez les téléchargements et synchronisations : Gaming Network peut les mettre en pause.",
        "Pour mesurer un vrai gain, lancez le Benchmark avec l'étiquette « Avant optimisation », optimisez, puis relancez avec « Après optimisation ».",
        "Chaque réglage appliqué par PULSAR se retrouve dans Security & Recovery, où vous pouvez l'annuler à tout moment.",
        "Un FPS limité et stable donne souvent une sensation plus fluide qu'un FPS élevé qui varie beaucoup.",
    };

    /// <summary>Astuce du jour : la même toute la journée, une autre le lendemain.</summary>
    public static int IndexFor(DateTime day) => (int)(day.Date.Ticks / TimeSpan.TicksPerDay % All.Count);
}
