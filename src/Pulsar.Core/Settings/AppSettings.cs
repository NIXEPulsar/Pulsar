using System.Text.Json;

namespace Pulsar.Core.Settings;

public sealed class OverlayProfile
{
    public string Name { get; set; } = "Défaut";
    public double Opacity { get; set; } = 0.85;
    public double Scale { get; set; } = 1.0;
    public bool ShowBackground { get; set; } = true;
    public string AccentColor { get; set; } = "#00E5FF";
    public string Position { get; set; } = "TopLeft";
    public bool ShowFps { get; set; } = true;
    public bool ShowFrametime { get; set; } = true;
    public bool ShowOnePercentLow { get; set; } = true;
    public bool ShowCpu { get; set; } = true;
    public bool ShowGpu { get; set; } = true;
    public bool ShowRam { get; set; } = true;
    public bool ShowVram { get; set; } = true;
    /// <summary>Disposition : verticale (liste), horizontale (barre compacte) ou minimale (FPS seulement).</summary>
    public string Layout { get; set; } = LayoutVertical;
    public bool ShowAvgFps { get; set; }
    public bool ShowMinFps { get; set; }
    public bool ShowPointOneLow { get; set; }
    public bool ShowCpuFreq { get; set; }
    public bool ShowGpuFreq { get; set; }
    public bool ShowSession { get; set; }
    public const string LayoutVertical = "Vertical", LayoutHorizontal = "Horizontal", LayoutMinimal = "Minimal";
    public static readonly string[] Layouts = { LayoutVertical, LayoutHorizontal, LayoutMinimal };
    /// <summary>Position personnalisée (écran, pixels logiques) après déplacement manuel ; null = préréglage « Position ».</summary>
    public double? Left { get; set; }
    public double? Top { get; set; }

    public static readonly string[] Positions = { "TopLeft", "TopRight", "BottomLeft", "BottomRight" };

    public void Normalize()
    {
        Opacity = Math.Clamp(Opacity, 0.2, 1.0);
        Scale = Math.Clamp(Scale, 0.5, 3.0);
        if (!Positions.Contains(Position)) Position = "TopLeft";
        if (!Layouts.Contains(Layout)) Layout = LayoutVertical;
        if (!System.Text.RegularExpressions.Regex.IsMatch(AccentColor ?? "", "^#[0-9A-Fa-f]{6}$")) AccentColor = "#00E5FF";
        if (string.IsNullOrWhiteSpace(Name)) Name = "Profil";
    }
}

/// <summary>Profil d'un jeu : exécutable connu, profil d'overlay associé. Aucun fichier du jeu n'est jamais modifié.</summary>
public sealed class GameProfile
{
    public string GameId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? ExePath { get; set; }
    public string? OverlayProfile { get; set; }
}

public sealed class AppSettings
{
    public string Language { get; set; } = "fr";
    public string Theme { get; set; } = "Dark";
    public bool StartWithWindows { get; set; }

    /// <summary>Clic sur la croix : « Tray » réduit PULSAR dans la zone de notification (les mesures continuent), « Exit » ferme l'application.</summary>
    public const string CloseToTray = "Tray";
    public const string CloseExit = "Exit";
    public string CloseBehavior { get; set; } = CloseToTray;
    /// <summary>Vrai une fois l'infobulle « PULSAR continue en arrière-plan » affichée (une seule fois).</summary>
    public bool TrayHintShown { get; set; }
    /// <summary>Dernier profil d'optimisation choisi dans Optimizer (balanced, gaming, max, custom).</summary>
    public string OptimizationProfile { get; set; } = "custom";
    public bool NotificationsEnabled { get; set; } = true;
    /// <summary>Mode simple : la barre latérale ne montre que l'essentiel (les pages avancées se réaffichent d'un clic).</summary>
    public bool SimpleMode { get; set; }
    /// <summary>Fond de particules animé (mis en pause automatiquement quand la fenêtre n'est pas au premier plan).</summary>
    public bool AnimatedBackground { get; set; } = true;
    /// <summary>Vérifie régulièrement si une nouvelle version existe et la propose (rien n'est installé sans clic).</summary>
    public bool AutoUpdateCheck { get; set; } = true;
    /// <summary>Alerte de surchauffe CPU / GPU affichée dans l'overlay.</summary>
    public bool ThermalAlert { get; set; } = true;
    /// <summary>Check-up automatique hebdomadaire (Premium, désactivé par défaut).</summary>
    public bool ScheduledCheckup { get; set; }
    public DateTimeOffset? LastScheduledCheckup { get; set; }
    /// <summary>Propose de préparer Windows (Mode Gaming) quand un jeu connu démarre. Désactivé par défaut.</summary>
    public bool AutoGamingMode { get; set; }

    /// <summary>Lance la mesure FPS dès qu'un jeu connu démarre (une demande d'autorisation Windows s'affiche).</summary>
    public bool AutoFps { get; set; } = true;
    public int RefreshIntervalMs { get; set; } = 1000;
    public int HistoryRetentionDays { get; set; } = 30;
    public string? BackupDirectory { get; set; }
    /// <summary>Vrai une fois l'analyse automatique du premier lancement effectuée.</summary>
    public bool FirstRunCompleted { get; set; }
    /// <summary>Carte de bienvenue du Dashboard fermée par l'utilisateur.</summary>
    public bool WelcomeDismissed { get; set; }

    public bool OverlayEnabled { get; set; }
    /// <summary>Raccourci d'affichage de l'overlay (modificateurs + touche).</summary>
    public string OverlayHotkey { get; set; } = "Ctrl+Shift+F10";
    public string ActiveOverlayProfile { get; set; } = "Défaut";
    public List<OverlayProfile> OverlayProfiles { get; set; } = new() { new OverlayProfile() };
    public List<GameProfile> GameProfiles { get; set; } = new();

    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 800;
    public bool WindowMaximized { get; set; }

    public const int MinRefreshIntervalMs = 250;

    /// <summary>Corrige les valeurs hors limites d'un fichier édité à la main.</summary>
    public void Normalize()
    {
        RefreshIntervalMs = Math.Max(MinRefreshIntervalMs, RefreshIntervalMs);
        if (OptimizationProfile is not ("balanced" or "gaming" or "max" or "custom")) OptimizationProfile = "custom";
        if (CloseBehavior != CloseToTray && CloseBehavior != CloseExit) CloseBehavior = CloseToTray;
        HistoryRetentionDays = Math.Clamp(HistoryRetentionDays, 1, 365);
        WindowWidth = Math.Max(900, WindowWidth);
        WindowHeight = Math.Max(600, WindowHeight);
        if (OverlayProfiles.Count == 0) OverlayProfiles.Add(new OverlayProfile());
        foreach (var p in OverlayProfiles) p.Normalize();
        if (OverlayProfiles.All(p => p.Name != ActiveOverlayProfile))
            ActiveOverlayProfile = OverlayProfiles[0].Name;
    }
}

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _path;

    public SettingsService(string path) => _path = path;

    public AppSettings Current { get; private set; } = new();

    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulsar", "settings.json");

    /// <summary>Charge les réglages ; un fichier absent ou corrompu donne les valeurs par défaut (sans planter).</summary>
    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path)) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Current = new AppSettings();
        }
        Current.Normalize();
        return Current;
    }

    public void Save()
    {
        Current.Normalize();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        // Écriture atomique : fichier temporaire puis remplacement.
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Options));
        File.Move(tmp, _path, overwrite: true);
    }
}
