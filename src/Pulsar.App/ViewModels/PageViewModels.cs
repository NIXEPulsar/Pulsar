namespace Pulsar.App.ViewModels;

public enum ImplementationState { Implemented, NotImplemented }

/// <summary>Une page de la barre latérale. L'état d'implémentation est affiché honnêtement à l'utilisateur.</summary>
public class PageViewModel : ViewModelBase
{
    public PageViewModel(string title, string icon, string description,
        ImplementationState state = ImplementationState.NotImplemented)
    {
        Title = title;
        Icon = icon;
        Description = description;
        State = state;
    }

    public string Title { get; }
    /// <summary>Glyphe Segoe Fluent Icons / MDL2 Assets.</summary>
    public string Icon { get; }
    public string Description { get; }
    public ImplementationState State { get; }
    public bool IsNotImplemented => State == ImplementationState.NotImplemented;

    private bool _isSelected;
    /// <summary>Page actuellement affichée (reflétée dans la barre latérale).</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }
}

public static class PageCatalog
{
    // Ordre = ordre de la barre latérale (cahier des charges §12).
    public static IReadOnlyList<PageViewModel> CreateAll() => new PageViewModel[]
    {
        new("Dashboard",         "", "État général du PC, utilisation CPU/GPU/RAM, températures, stockage et analyse."),
        new("Hardware Monitor",  "", "Une carte par composant : températures, fréquences, utilisation, consommation, historique."),
        new("Pulsar Boost",      "", "Analyse, recommandations expliquées, validation explicite, sauvegarde, application, vérification, rapport."),
        new("Gaming Center",     "", "Jeux détectés, FPS, frametime, 1% low et profils par jeu."),
        new("Performance Test",  "", "Benchmarks CPU, GPU, RAM, stockage, avec comparaison avant/après."),
        new("Advanced Tools",    "", "Processus, démarrage Windows, pilotes, alimentation, réseau, disques."),
        new("Security & Recovery","", "Historique, sauvegardes, restauration individuelle ou par ensemble, journal."),
        new("Settings",          "", "Langue, démarrage, overlay, raccourcis, actualisation, notifications, thème, historique."),
    };
}
