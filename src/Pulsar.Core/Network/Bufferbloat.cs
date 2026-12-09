using Pulsar.Core.Localization;

namespace Pulsar.Core.Network;

public enum BloatGrade { None, Mild, Moderate, Severe }

/// <summary>Ping au repos et ping pendant que la ligne est occupée (téléchargement ou envoi). Valeurs en millisecondes.</summary>
public sealed record BloatResult(double IdleMs, double LoadedMs, string Direction)
{
    public double ExtraMs => Math.Max(0, LoadedMs - IdleMs);
    public BloatGrade Grade => BufferbloatRules.Grade(ExtraMs);
}

/// <summary>
/// « Bufferbloat » : quand la ligne est occupée, les paquets s'accumulent dans la box et le ping explose.
/// C'est la cause la plus fréquente de ping instable en jeu pendant qu'un téléchargement tourne ; seul le réglage de la box (SQM) la corrige vraiment.
/// </summary>
public static class BufferbloatRules
{
    public const double MildMs = 30, ModerateMs = 100, SevereMs = 200;
    public const int MinSamples = 5;

    public static BloatGrade Grade(double extraMs) =>
        extraMs >= SevereMs ? BloatGrade.Severe : extraMs >= ModerateMs ? BloatGrade.Moderate : extraMs >= MildMs ? BloatGrade.Mild : BloatGrade.None;

    /// <summary>Médiane : insensible à un ping isolé. Null si trop peu de réponses pour conclure.</summary>
    public static double? Median(IReadOnlyList<double> samples)
    {
        if (samples.Count < MinSamples) return null;
        var s = samples.OrderBy(x => x).ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    /// <summary>Construit le résultat d'une direction (téléchargement ou envoi). Null si une des deux séries est trop courte.</summary>
    public static BloatResult? Evaluate(IReadOnlyList<double> idle, IReadOnlyList<double> loaded, string direction) =>
        Median(idle) is { } i && Median(loaded) is { } l ? new BloatResult(i, l, direction) : null;

    /// <summary>Le pire des résultats disponibles.</summary>
    public static BloatResult? Worst(params BloatResult?[] results) =>
        results.Where(r => r is not null).OrderByDescending(r => r!.ExtraMs).FirstOrDefault();

    public static string Describe(BloatResult r)
    {
        var dir = r.Direction;
        var extra = r.ExtraMs.ToString("0", Loc.Culture);
        return r.Grade switch
        {
            BloatGrade.None => Loc.F("Ping stable sous charge : {0} ms au repos, {1} ms pendant {2} (+{3} ms).",
                r.IdleMs.ToString("0", Loc.Culture), r.LoadedMs.ToString("0", Loc.Culture), dir, extra),
            _ => Loc.F("Ping au repos : {0} ms. Pendant {2} : {1} ms (+{3} ms).",
                r.IdleMs.ToString("0", Loc.Culture), r.LoadedMs.ToString("0", Loc.Culture), dir, extra),
        };
    }
}

/// <summary>Applications dont la synchronisation ou le téléchargement de fond peut saturer la connexion, et qu'on peut suspendre sans risque.</summary>
public static class PausableApps
{
    // Les lanceurs de jeux (Steam, Epic, Battle.net…) ne sont volontairement pas dans cette liste : ils sont nécessaires aux jeux
    // (anti-triche, connexion). Leurs téléchargements se mettent en pause depuis leur propre fenêtre.
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "onedrive", "dropbox", "googledrivefs", "megasync", "icloudservices", "icloudphotos", "bzserv", "bztransmit",
        "qbittorrent", "utorrent", "bittorrent", "deluge", "transmission-qt", "vuze", "tixati",
    };

    public static bool IsPausable(string processName) => Names.Contains(processName);

    public static IReadOnlyCollection<string> All => Names;

    public static string Friendly(string processName) => processName.ToLowerInvariant() switch
    {
        "onedrive" => "OneDrive", "dropbox" => "Dropbox", "googledrivefs" => "Google Drive", "megasync" => "MEGA",
        "icloudservices" or "icloudphotos" => "iCloud", "bzserv" or "bztransmit" => "Backblaze",
        "qbittorrent" => "qBittorrent", "utorrent" => "µTorrent", "bittorrent" => "BitTorrent", "deluge" => "Deluge",
        "transmission-qt" => "Transmission", "vuze" => "Vuze", "tixati" => "Tixati", _ => processName,
    };
}
