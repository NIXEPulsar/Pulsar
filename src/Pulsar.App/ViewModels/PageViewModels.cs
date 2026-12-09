using Pulsar.App.Services;

namespace Pulsar.App.ViewModels;

public enum ImplementationState { Implemented, NotImplemented }

/// <summary>Une page de la barre latérale. Une page non réalisée le dit : elle ne simule rien.</summary>
public class PageViewModel : ViewModelBase
{
    private bool _isSelected;
    private bool _isActive;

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

    /// <summary>Fonction réservée à PULSAR Premium : la page est remplacée par sa fiche tant qu'aucune licence valide n'est active.</summary>
    public bool RequiresPremium { get; set; }

    /// <summary>Page actuellement affichée (reflétée dans la barre latérale).</summary>
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>Vrai uniquement quand la page est visible : les pages cachées ne consomment pas de CPU.</summary>
    public bool IsActive
    {
        get => _isActive;
        set { if (Set(ref _isActive, value)) OnActiveChanged(); }
    }

    protected virtual void OnActiveChanged() { }
}

public static class PageCatalog
{
    // Ordre = ordre de la barre latérale (cahier des charges §12).
    public static IReadOnlyList<PageViewModel> CreateAll(PulsarContext ctx) => new PageViewModel[]
    {
        new DashboardViewModel(ctx, "Dashboard", "", "État général du PC, utilisation, températures, stockage et analyse."),
        new HardwareMonitorViewModel(ctx, "Hardware Monitor", "", "Une carte par composant : températures, fréquences, utilisation, consommation, historique."),
        new PulsarBoostViewModel(ctx, "Pulsar Boost", "", "Optimisez votre PC en un clic : vous choisissez ce qui est appliqué, tout est sauvegardé, vérifié et annulable.") { RequiresPremium = true },
        new GamingViewModel(ctx, "Gaming Center", "\uE7FC", "Jeux détectés, FPS, frametime, 1% low et profils par jeu.") { RequiresPremium = true },
        new NetworkViewModel(ctx, "Network", "\uE774", "Ping, gigue, pertes, débit, diagnostic expliqué, DNS et profils Gaming Network / Balanced Network."),
        new PerformanceTestViewModel(ctx, "Performance Test", "", "Benchmarks CPU, GPU, RAM, stockage, avec comparaison avant/après.") { RequiresPremium = true },
        new AdvancedToolsViewModel(ctx, "Advanced Tools", "", "Processus, démarrage Windows, pilotes, alimentation, réseau, disques.") { RequiresPremium = true },
        new HistoryViewModel(ctx, "Historique", "\uE81C", "Sessions de jeu, benchmarks, optimisations appliquées : graphiques par période, rapports, export et suppression.") { RequiresPremium = true },
        new RecoveryViewModel(ctx, "Security & Recovery", "", "Historique, sauvegardes, restauration individuelle ou par ensemble, journal."),
        new StoreViewModel(ctx, PulsarContext.StoreTitle, "\uE719", "Version Démo ou Premium : achat, activation et statut de votre licence."),
        new SettingsViewModel(ctx, "Settings", "", "Langue, démarrage, overlay, raccourcis, actualisation, notifications, thème, historique."),
    };
}
