namespace Pulsar.Core.Gaming;

/// <summary>
/// Choisit quel programme mesurer parmi ceux qui présentent des images. Priorité au programme demandé ;
/// s'il ne présente rien, repli sur le programme qui présente le plus d'images, hors programmes système et navigateurs.
/// Le repli est toujours signalé à l'utilisateur.
/// </summary>
public sealed class PresentSourceSelector
{
    private static readonly string[] Ignored =
    {
        "dwm.exe", "explorer.exe", "applicationframehost.exe", "shellexperiencehost.exe", "searchhost.exe", "searchapp.exe",
        "startmenuexperiencehost.exe", "textinputhost.exe", "systemsettings.exe", "lockapp.exe", "taskmgr.exe", "runtimebroker.exe",
        "msedgewebview2.exe", "chrome.exe", "msedge.exe", "firefox.exe", "opera.exe", "brave.exe", "discord.exe", "steamwebhelper.exe",
        "epicwebhelper.exe", "pulsar.exe", "widgets.exe", "gamebar.exe", "gamebarpresencewriter.exe", "nvidia overlay.exe", "nvidia share.exe",
    };

    private readonly Dictionary<string, int> _counts = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _minFrames;

    public PresentSourceSelector(string target, int minFramesForFallback = 60)
    {
        Target = target; _minFrames = minFramesForFallback;
    }

    public string Target { get; }
    /// <summary>Programme actuellement mesuré (null tant qu'aucun n'est retenu).</summary>
    public string? Chosen { get; private set; }
    public bool IsFallback => Chosen is not null && !Chosen.Equals(Target, StringComparison.OrdinalIgnoreCase);

    /// <summary>Enregistre une image présentée par <paramref name="application"/> ; true si elle doit être mesurée.</summary>
    public bool Accept(string? application)
    {
        if (string.IsNullOrWhiteSpace(application)) return false;
        _counts[application] = _counts.GetValueOrDefault(application) + 1;
        if (Chosen is null && application.Equals(Target, StringComparison.OrdinalIgnoreCase)) Chosen = Target;
        return Chosen is not null && application.Equals(Chosen, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>À appeler quand le programme demandé reste silencieux : retient le meilleur candidat, ou null.</summary>
    public string? TryFallback()
    {
        if (Chosen is not null) return null;
        var best = _counts.Where(kv => kv.Value >= _minFrames && !Ignored.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
                          .OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault();
        if (best is not null) Chosen = best;
        return best;
    }

    public IReadOnlyList<(string App, int Frames)> Top(int n = 5) =>
        _counts.OrderByDescending(kv => kv.Value).Take(n).Select(kv => (kv.Key, kv.Value)).ToList();
}
