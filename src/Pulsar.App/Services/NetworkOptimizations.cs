using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Pulsar.Core.Network;
using Pulsar.Core.Optimization;

namespace Pulsar.App.Services;

/// <summary>Choix courant du profil Gaming Network : serveur DNS à essayer (renseigné après un diagnostic).</summary>
public sealed class NetworkPlan
{
    public sealed record DnsTarget(string AdapterId, string AdapterName, string Label, IReadOnlyList<string> Servers);
    public DnsTarget? Dns { get; set; }
}

/// <summary>
/// Changement du serveur DNS d'une carte. Demande les droits administrateur (invite Windows) uniquement pour cette action, via une
/// nouvelle instance de PULSAR sans interface qui exécute seulement ceci (même principe que le point de restauration).
/// L'assistant n'accepte qu'un identifiant de carte valide et au plus deux adresses IPv4 : aucune commande libre.
/// </summary>
public static class DnsConfig
{
    public const string HelperArgument = "--net-dns";
    public const int ExitOk = 0, ExitRefused = 2, ExitError = 3;

    public static bool IsAdministrator() => RestorePointService.IsAdministrator();

    /// <summary>DNS configurés à la main sur la carte (registre, lecture seule) ; null = adressage automatique (DHCP).</summary>
    public static string[]? ReadStatic(string adapterId)
    {
        if (!Guid.TryParse(adapterId, out var guid)) return null;
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + guid.ToString("B"));
        var v = key?.GetValue("NameServer") as string;
        if (string.IsNullOrWhiteSpace(v)) return null;
        var list = v.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
        return list.Length == 0 ? null : list;
    }

    /// <summary>DNS réellement utilisés par la carte (lecture seule).</summary>
    public static IReadOnlyList<string> ReadEffective(string adapterId)
    {
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id == adapterId);
            return nic?.GetIPProperties().DnsAddresses.Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                .Select(a => a.ToString()).ToList() ?? new List<string>();
        }
        catch (NetworkInformationException) { return new List<string>(); }
    }

    /// <summary>Exécuté avec droits administrateur. args : --net-dns {adapter} {adresses séparées par une virgule | dhcp}.</summary>
    public static int RunHelper(string[] args)
    {
        try
        {
            if (args.Length != 3 || !Guid.TryParse(args[1], out var guid)) return ExitError;
            string[]? servers = null;
            if (!string.Equals(args[2], "dhcp", StringComparison.OrdinalIgnoreCase))
            {
                servers = args[2].Split(',');
                if (servers.Length is < 1 or > 2 || servers.Any(s => !IPAddress.TryParse(s, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork))
                    return ExitError;
            }
            using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_NetworkAdapterConfiguration WHERE SettingID='{guid.ToString("B").ToUpperInvariant()}'");
            foreach (ManagementObject cfg in searcher.Get())
            {
                var p = cfg.GetMethodParameters("SetDNSServerSearchOrder");
                p["DNSServerSearchOrder"] = servers;
                var rc = Convert.ToInt32(cfg.InvokeMethod("SetDNSServerSearchOrder", p, null)["ReturnValue"]);
                return rc is 0 or 1 ? ExitOk : ExitError;   // 1 = réussi, redémarrage conseillé
            }
            return ExitError;
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or FormatException or COMException)
        {
            App.Log("DNS (assistant) : " + ex.Message);
            return ExitError;
        }
    }

    /// <summary>Applique la liste de serveurs (null = DHCP). Retourne un message d'erreur, ou null en cas de réussite.</summary>
    public static async Task<string?> ApplyAsync(string adapterId, IReadOnlyList<string>? servers)
    {
        var arg = servers is { Count: > 0 } ? string.Join(",", servers) : "dhcp";
        var args = new[] { HelperArgument, adapterId, arg };
        int code;
        if (IsAdministrator()) code = await Task.Run(() => RunHelper(args));
        else
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return "Chemin de l'application introuvable.";
            try
            {
                var psi = new ProcessStartInfo(exe) { Verb = "runas", UseShellExecute = true };
                foreach (var a in args) psi.ArgumentList.Add(a);
                using var process = Process.Start(psi) ?? throw new InvalidOperationException("Processus non démarré.");
                await process.WaitForExitAsync();
                code = process.ExitCode;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return "Élévation refusée : le DNS n'a pas été modifié."; }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                App.Log("DNS (élévation) : " + ex.Message);
                return "Impossible de demander les droits administrateur : le DNS n'a pas été modifié.";
            }
        }
        return code == ExitOk ? null : "Windows a refusé de modifier le DNS.";
    }
}

/// <summary>Serveur DNS plus rapide sur la carte utilisée, choisi d'après les mesures du diagnostic. Réversible : l'ancien réglage (manuel ou automatique) est sauvegardé.</summary>
public sealed class DnsOptimization : IOptimization
{
    private sealed record Backup(string AdapterId, string AdapterName, string[]? StaticServers);

    private readonly NetworkPlan _plan;
    public DnsOptimization(NetworkPlan plan) => _plan = plan;

    public string Id => "network.dns";
    public string Title => "Serveur DNS plus rapide";
    public string Description => "Utilise sur votre carte réseau le serveur DNS le plus rapide mesuré par PULSAR (à la place de celui de votre box ou de votre opérateur).";
    public string Consequences => "Les noms de sites et de serveurs de jeu sont résolus par un autre fournisseur (par exemple Cloudflare ou Google), qui voit les noms demandés. Le DNS accélère l'ouverture des pages et la connexion initiale, pas le ping pendant la partie. Windows vous demandera l'autorisation administrateur. Votre réglage actuel est sauvegardé et restaurable.";
    public string Justification => "Win32_NetworkAdapterConfiguration.SetDNSServerSearchOrder : méthode officielle de Windows pour définir les serveurs DNS d'une carte. Seule cette carte est modifiée.";
    public bool RequiresAdministrator => true;
    public bool IsReversible => true;

    public Task<InspectionResult> InspectAsync(CancellationToken ct)
    {
        if (_plan.Dns is not { } t) return Task.FromResult(InspectionResult.NotNeeded("Aucun DNS plus rapide n'a été trouvé : lancez le diagnostic réseau."));
        var current = DnsConfig.ReadEffective(t.AdapterId);
        return Task.FromResult(t.Servers.SequenceEqual(current)
            ? InspectionResult.Applied("Ce serveur DNS est déjà utilisé.")
            : InspectionResult.Recommended($"{t.Label} répond plus vite que le DNS actuel ({(current.Count == 0 ? "inconnu" : string.Join(", ", current))})."));
    }

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        var t = _plan.Dns ?? throw new InvalidOperationException("Aucun DNS choisi.");
        return Task.FromResult(JsonSerializer.Serialize(new Backup(t.AdapterId, t.AdapterName, DnsConfig.ReadStatic(t.AdapterId))));
    }

    public async Task ApplyAsync(CancellationToken ct)
    {
        var t = _plan.Dns ?? throw new InvalidOperationException("Aucun DNS choisi.");
        var error = await DnsConfig.ApplyAsync(t.AdapterId, t.Servers.Take(2).ToList());
        if (error is not null) throw new InvalidOperationException(error);
    }

    public async Task<bool> VerifyAsync(CancellationToken ct)
    {
        var t = _plan.Dns;
        if (t is null) return false;
        for (var i = 0; i < 6; i++)
        {
            if (DnsConfig.ReadEffective(t.AdapterId).Take(2).SequenceEqual(t.Servers.Take(2))) return true;
            await Task.Delay(500, ct);
        }
        return false;
    }

    public async Task RestoreAsync(string backup, CancellationToken ct)
    {
        var b = JsonSerializer.Deserialize<Backup>(backup) ?? throw new InvalidOperationException("Sauvegarde illisible.");
        var error = await DnsConfig.ApplyAsync(b.AdapterId, b.StaticServers);   // null = retour à l'adressage automatique
        if (error is not null) throw new InvalidOperationException(error);
    }
}

/// <summary>
/// Économie d'énergie de la carte Wi-Fi sur secteur : « performances maximales ». Réglage officiel du plan d'alimentation actif
/// (sous-groupe « Paramètres de la carte sans fil »), sans droits administrateur. Les cartes Wi-Fi en économie d'énergie
/// s'endorment entre deux paquets, ce qui peut ajouter de la latence et de la gigue.
/// </summary>
public sealed class WifiPowerSavingOptimization : IOptimization
{
    private static readonly Guid SubGroup = new("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1");
    private static readonly Guid Setting = new("12bbebe6-58d6-4636-95bb-3217ef867c1a");

    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);

    private sealed record Backup(Guid Scheme, uint Value);

    public string Id => "network.wifi-power";
    public string Title => "Wi-Fi : économie d'énergie désactivée (sur secteur)";
    public string Description => "Règle la carte Wi-Fi sur « performances maximales » quand le PC est branché.";
    public string Consequences => "La carte Wi-Fi reste éveillée au lieu de s'endormir entre deux paquets : légèrement plus de consommation électrique sur secteur, parfois moins de latence et de gigue. Aucun effet sur batterie ni sur une connexion Ethernet.";
    public string Justification => "Paramètre officiel « Mode d'économie d'énergie » (Paramètres de la carte sans fil) du plan d'alimentation actif, valeur sur secteur : 0 = performances maximales. Modifiable à tout moment dans Options d'alimentation.";
    public bool RequiresAdministrator => false;
    public bool IsReversible => true;

    private static bool TryRead(out Guid scheme, out uint value)
    {
        value = 0;
        scheme = PowerPlans.GetActive() ?? Guid.Empty;
        if (scheme == Guid.Empty) return false;
        var s = scheme; var sub = SubGroup; var set = Setting;
        return PowerReadACValueIndex(IntPtr.Zero, ref s, ref sub, ref set, out value) == 0;
    }

    private static bool TryWrite(Guid scheme, uint value)
    {
        var s = scheme; var sub = SubGroup; var set = Setting;
        if (PowerWriteACValueIndex(IntPtr.Zero, ref s, ref sub, ref set, value) != 0) return false;
        if (PowerPlans.GetActive() == scheme) PowerPlans.SetActive(scheme);   // réapplique le plan pour que le réglage prenne effet tout de suite
        return true;
    }

    public Task<InspectionResult> InspectAsync(CancellationToken ct)
    {
        if (!NetworkAdapters.List().Any(a => a.Kind == AdapterKind.WiFi))
            return Task.FromResult(InspectionResult.NotNeeded("Aucune carte Wi-Fi détectée sur ce PC."));
        if (!TryRead(out _, out var v))
            return Task.FromResult(InspectionResult.NotNeeded("Ce réglage n'existe pas sur ce PC."));
        return Task.FromResult(v == 0
            ? InspectionResult.Applied("La carte Wi-Fi est déjà sur performances maximales (sur secteur).")
            : InspectionResult.Recommended("La carte Wi-Fi est en économie d'énergie sur secteur : elle peut s'endormir entre deux paquets."));
    }

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        if (!TryRead(out var scheme, out var v)) throw new InvalidOperationException("Réglage illisible : aucune modification.");
        return Task.FromResult(JsonSerializer.Serialize(new Backup(scheme, v)));
    }

    public Task ApplyAsync(CancellationToken ct)
    {
        if (!TryRead(out var scheme, out _) || !TryWrite(scheme, 0)) throw new InvalidOperationException("Windows a refusé la modification du plan d'alimentation.");
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync(CancellationToken ct) => Task.FromResult(TryRead(out _, out var v) && v == 0);

    public Task RestoreAsync(string backup, CancellationToken ct)
    {
        var b = JsonSerializer.Deserialize<Backup>(backup) ?? throw new InvalidOperationException("Sauvegarde illisible.");
        if (!TryWrite(b.Scheme, b.Value)) throw new InvalidOperationException("Windows a refusé la restauration du réglage.");
        return Task.CompletedTask;
    }
}
