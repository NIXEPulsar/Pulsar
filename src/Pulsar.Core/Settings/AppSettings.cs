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
}

public sealed class AppSettings
{
    public string Language { get; set; } = "fr";
    public string Theme { get; set; } = "Dark";
    public bool StartWithWindows { get; set; }
    public bool NotificationsEnabled { get; set; } = true;
    public int RefreshIntervalMs { get; set; } = 1000;
    public int HistoryRetentionDays { get; set; } = 30;
    public string? BackupDirectory { get; set; }
    /// <summary>Vrai une fois l'analyse automatique du premier lancement effectuée.</summary>
    public bool FirstRunCompleted { get; set; }

    public bool OverlayEnabled { get; set; }
    /// <summary>Raccourci d'affichage de l'overlay (modificateurs + touche).</summary>
    public string OverlayHotkey { get; set; } = "Ctrl+Shift+F10";
    public string ActiveOverlayProfile { get; set; } = "Défaut";
    public List<OverlayProfile> OverlayProfiles { get; set; } = new() { new OverlayProfile() };

    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 800;
    public bool WindowMaximized { get; set; }

    public const int MinRefreshIntervalMs = 250;

    /// <summary>Corrige les valeurs hors limites d'un fichier édité à la main.</summary>
    public void Normalize()
    {
        RefreshIntervalMs = Math.Max(MinRefreshIntervalMs, RefreshIntervalMs);
        HistoryRetentionDays = Math.Clamp(HistoryRetentionDays, 1, 365);
        WindowWidth = Math.Max(900, WindowWidth);
        WindowHeight = Math.Max(600, WindowHeight);
        if (OverlayProfiles.Count == 0) OverlayProfiles.Add(new OverlayProfile());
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
