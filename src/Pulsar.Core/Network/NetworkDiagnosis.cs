using Pulsar.Core.Localization;

namespace Pulsar.Core.Network;

public enum FindingSeverity { Ok, Info, Warning, Problem }

/// <summary>Un constat expliqué : ce qui est mesuré, pourquoi c'est important, quoi faire. Jamais de promesse de gain de ping.</summary>
public sealed record NetworkFinding(FindingSeverity Severity, string Title, string Explanation, string Advice);

public sealed record NetworkInputs(
    AdapterKind Kind,
    PingStats Gateway,
    PingStats Internet,
    int? WifiSignalPercent,
    IReadOnlyList<DnsResult> Dns,
    string? TcpAutoTuning,
    bool? EthernetEee,
    Throughput? Throughput,
    long LinkSpeedBitsPerSecond);

public static class NetworkDiagnosis
{
    public const double SlowDnsMs = 60, DnsGainMs = 30, DnsGainRatio = 0.6;

    public static IReadOnlyList<NetworkFinding> Analyze(NetworkInputs i)
    {
        var list = new List<NetworkFinding>();
        void Add(FindingSeverity s, string title, string explanation, string advice) => list.Add(new NetworkFinding(s, title, explanation, advice));
        var wifi = i.Kind == AdapterKind.WiFi;

        if (!i.Internet.HasData)
        {
            Add(FindingSeverity.Info, Loc.T("Pas encore de mesure"), Loc.T("Les mesures de ping n'ont pas encore commencé."), Loc.T("Patientez quelques secondes sur cette page."));
            return list;
        }

        // 1. Joignabilité
        if (i.Internet.Unreachable)
        {
            if (i.Gateway.HasData && !i.Gateway.Unreachable)
                Add(FindingSeverity.Problem, Loc.T("Internet injoignable alors que votre box répond"),
                    Loc.T("Votre PC joint bien votre box, mais aucune réponse ne vient d'Internet : le problème est chez l'opérateur ou dans la box."),
                    Loc.T("Redémarrez la box (30 secondes débranchée) puis vérifiez l'état de votre abonnement."));
            else
                Add(FindingSeverity.Problem, Loc.T("Connexion locale coupée"),
                    Loc.T("Ni votre box ni Internet ne répondent : la liaison entre votre PC et la box est en cause."),
                    wifi ? Loc.T("Rapprochez-vous de la box ou reconnectez le Wi-Fi ; testez avec un câble Ethernet.") : Loc.T("Vérifiez le câble Ethernet et ses deux prises, puis redémarrez la box."));
            return list;
        }

        // 2. Pertes
        var gwLoss = i.Gateway.HasData ? i.Gateway.LossPercent : 0;
        if (gwLoss >= NetworkQualityRules.FairLossPercent)
            Add(FindingSeverity.Problem, Loc.F("Pertes de paquets vers votre box : {0} %", gwLoss.ToString("0.#", Loc.Culture)),
                Loc.T("Des paquets se perdent déjà entre votre PC et votre box : le problème est local (Wi-Fi, câble ou prise)."),
                wifi ? Loc.T("Rapprochez-vous de la box, évitez les murs, ou passez en Ethernet.") : Loc.T("Changez de câble Ethernet ou de prise sur la box."));
        else if (i.Internet.LossPercent >= NetworkQualityRules.FairLossPercent)
            Add(i.Internet.LossPercent >= NetworkQualityRules.PoorLossPercent ? FindingSeverity.Problem : FindingSeverity.Warning,
                Loc.F("Pertes de paquets vers Internet : {0} %", i.Internet.LossPercent.ToString("0.#", Loc.Culture)),
                Loc.T("Votre box répond bien, mais des paquets se perdent après elle : opérateur, ligne ou serveur testé. Cela provoque des saccades en jeu."),
                Loc.T("Vérifiez qu'aucun téléchargement n'est en cours, puis redémarrez la box. Si cela persiste, contactez votre opérateur."));

        // 3. Latence locale
        var gwLimit = wifi ? 20 : 10;
        if (i.Gateway.AvgMs is { } gw && gw > gwLimit)
            Add(FindingSeverity.Warning, Loc.F("Latence élevée jusqu'à votre box : {0} ms", gw.ToString("0", Loc.Culture)),
                Loc.T("Entre votre PC et votre box (réseau local), la latence devrait être très faible. Une valeur élevée vient du Wi-Fi, du câble ou d'un réseau local chargé."),
                wifi ? Loc.T("Passez en Ethernet si possible, ou changez de canal Wi-Fi dans la box.") : Loc.T("Vérifiez le câble et les appareils qui saturent le réseau local."));

        // 4. Latence Internet
        if (i.Internet.AvgMs is { } lat && lat >= NetworkQualityRules.FairLatencyMs)
            Add(lat >= NetworkQualityRules.PoorLatencyMs ? FindingSeverity.Problem : FindingSeverity.Warning,
                Loc.F("Latence élevée vers Internet : {0} ms", lat.ToString("0", Loc.Culture)),
                Loc.T("C'est la latence vers un serveur public stable. La latence vers un jeu dépend du serveur choisi : choisissez le serveur le plus proche dans le jeu."),
                Loc.T("Aucun réglage Windows ne remplace une meilleure ligne. PULSAR ne promet pas de baisse de ping."));

        // 5. Gigue
        if (i.Internet.JitterMs is { } jit && jit >= NetworkQualityRules.FairJitterMs)
        {
            var local = i.Gateway.JitterMs is { } gj && gj >= NetworkQualityRules.GoodJitterMs;
            Add(jit >= NetworkQualityRules.PoorJitterMs ? FindingSeverity.Problem : FindingSeverity.Warning,
                Loc.F("Gigue élevée : {0} ms", jit.ToString("0.#", Loc.Culture)),
                Loc.T("La gigue est l'irrégularité du ping. Elle gêne plus les jeux qu'un ping élevé mais stable.")
                + " " + (local ? Loc.T("Elle apparaît déjà vers votre box : la cause est locale.") : Loc.T("Elle n'apparaît pas vers votre box : la cause est après elle (ligne ou téléchargement en cours).")),
                local && wifi ? Loc.T("Passez en Ethernet ou changez de canal Wi-Fi.") : Loc.T("Fermez les téléchargements et services de synchronisation pendant que vous jouez."));
        }

        // 6. Wi-Fi
        if (wifi && i.WifiSignalPercent is { } sig && sig < 50)
            Add(sig < 30 ? FindingSeverity.Problem : FindingSeverity.Warning, Loc.F("Signal Wi-Fi faible : {0} %", sig.ToString(Loc.Culture)),
                Loc.T("Un signal faible augmente la latence, la gigue et les pertes."),
                Loc.T("Rapprochez le PC de la box, ou utilisez un câble Ethernet ou un répéteur."));

        // 7. Saturation
        if (i.Throughput is { } t && i.LinkSpeedBitsPerSecond > 0)
        {
            var linkMbps = i.LinkSpeedBitsPerSecond / 1_000_000.0;
            var peak = Math.Max(t.DownMbps, t.UpMbps);
            if (peak >= 0.8 * linkMbps && peak >= 20)
                Add(FindingSeverity.Warning, Loc.F("Connexion presque saturée : {0} Mbit/s", peak.ToString("0", Loc.Culture)),
                    Loc.T("Un transfert utilise presque tout le débit de la carte réseau. Pendant ce temps, le ping de vos jeux augmente."),
                    Loc.T("Mettez en pause les téléchargements, mises à jour et synchronisations (cloud, lanceurs de jeux)."));
        }

        // 8. DNS
        var current = i.Dns.FirstOrDefault(d => d.IsCurrent);
        if (current is not null && current.Asked > 0)
        {
            var best = i.Dns.Where(d => !d.IsCurrent && d.MedianMs.HasValue).OrderBy(d => d.MedianMs).FirstOrDefault();
            if (current.Answered == 0)
                Add(FindingSeverity.Problem, Loc.T("Le serveur DNS actuel ne répond pas"),
                    Loc.T("Sans DNS, les noms de sites et de serveurs de jeu ne se résolvent plus."),
                    best is not null ? Loc.F("Essayez un autre DNS, par exemple {0}.", best.Name) : Loc.T("Vérifiez la box ou changez de serveur DNS."));
            else if (best is { MedianMs: { } bm } && current.MedianMs is { } cm && cm - bm >= DnsGainMs && bm <= cm * DnsGainRatio)
                Add(FindingSeverity.Info, Loc.F("Un DNS plus rapide existe : {0}", best.Name),
                    Loc.F("Temps de réponse médian : {0} ms pour {1}, contre {2} ms pour votre DNS actuel. Le DNS accélère l'ouverture des pages et la connexion initiale aux serveurs ; il ne baisse pas le ping pendant la partie.",
                        bm.ToString("0", Loc.Culture), best.Name, cm.ToString("0", Loc.Culture)),
                    Loc.T("Vous pouvez l'essayer dans le profil Gaming Network : l'ancien réglage est sauvegardé et restaurable."));
            else if (current.MedianMs is { } c2 && c2 >= SlowDnsMs)
                Add(FindingSeverity.Warning, Loc.F("DNS lent : {0} ms", c2.ToString("0", Loc.Culture)),
                    Loc.T("Un DNS lent retarde l'ouverture des pages et la connexion aux serveurs de jeu."), Loc.T("Aucun meilleur DNS n'a été trouvé pour l'instant : relancez le diagnostic plus tard."));
        }

        // 9. Réglages Windows
        if (i.TcpAutoTuning is { } tune && !string.Equals(tune, "Normal", StringComparison.OrdinalIgnoreCase))
            Add(FindingSeverity.Warning, Loc.F("Optimisation automatique TCP : {0}", tune),
                Loc.T("Windows règle automatiquement la taille de la fenêtre de réception TCP. Le mode « Normal » est le bon réglage ; un mode désactivé ou restreint peut limiter le débit."),
                Loc.T("PULSAR ne modifie pas ce réglage seul. Si vous l'avez changé vous-même, remettez « Normal » (commande : netsh int tcp set global autotuninglevel=normal, en administrateur)."));
        if (i.Kind == AdapterKind.Ethernet && i.EthernetEee == true)
            Add(FindingSeverity.Info, Loc.T("Ethernet à économie d'énergie (EEE) activé"),
                Loc.T("Cette fonction de la carte réseau peut ajouter de petites interruptions de latence sur certains PC."),
                Loc.T("Réglable dans le Gestionnaire de périphériques, propriétés de la carte, onglet Avancé. PULSAR ne le modifie pas."));

        if (list.Count == 0)
            Add(FindingSeverity.Ok, Loc.T("Aucun problème détecté"),
                Loc.T("Ping, gigue, pertes et DNS sont dans des valeurs normales pour le jeu en ligne."), Loc.T("Rien à optimiser côté réseau."));
        return list;
    }
}
