using System.Text.Json;
using Microsoft.Win32;
using Pulsar.Core.Network;
using Pulsar.Core.Optimization;

namespace Pulsar.App.Services;

/// <summary>
/// Réglages réseau supplémentaires de la page Network (Premium). PULSAR s'exécute en administrateur ; chaque réglage ne touche qu'une liste
/// fermée de valeurs fixes (jamais de chemin ou de commande libre), sauvegarde l'état d'origine, relit le résultat et reste annulable.
/// </summary>
internal static class NetTuning
{
    internal const string MultimediaKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    internal const string InterfacesKey = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\";

    internal static int? ReadDword(string key, string name)
    {
        try { using var k = Registry.LocalMachine.OpenSubKey(key); return k?.GetValue(name) as int?; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { return null; }
    }

    internal static void WriteDword(string key, string name, int value)
    {
        try { using var k = Registry.LocalMachine.CreateSubKey(key, writable: true); k.SetValue(name, value, RegistryValueKind.DWord); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        { throw new InvalidOperationException("Windows a refusé la modification : lancez PULSAR en administrateur."); }
    }

    internal static void DeleteValue(string key, string name)
    {
        try { using var k = Registry.LocalMachine.OpenSubKey(key, writable: true); k?.DeleteValue(name, throwOnMissingValue: false); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        { throw new InvalidOperationException("Windows a refusé la modification : lancez PULSAR en administrateur."); }
    }
}

/// <summary>Windows ralentit volontairement le trafic réseau pendant la lecture multimédia (« NetworkThrottlingIndex » = 10 paquets par milliseconde). Le désactiver supprime ce plafond.</summary>
public sealed class NetworkThrottlingOptimization : IOptimization
{
    private sealed record Backup(bool Existed, int Value);
    private const string Name = "NetworkThrottlingIndex";

    public string Id => "network.throttling";
    public string Title => "Windows : plafond de trafic réseau pendant le multimédia supprimé";
    public string Description => "Supprime la limitation de paquets réseau que Windows applique quand une application multimédia (vidéo, musique, jeu) tourne.";
    public string Consequences => "Aucun effet négatif connu sur un PC de bureau. Le trafic réseau n'est plus freiné pendant la lecture multimédia. Réglage système, annulable.";
    public string Justification => "Valeur NetworkThrottlingIndex de HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile : 10 par défaut, 0xFFFFFFFF désactive la limitation (réglage documenté de Windows).";
    public bool RequiresAdministrator => true;
    public bool IsReversible => true;

    public Task<InspectionResult> InspectAsync(CancellationToken ct) =>
        Task.FromResult(NetTuning.ReadDword(NetTuning.MultimediaKey, Name) switch
        {
            -1 => InspectionResult.Applied("Le plafond de trafic réseau est déjà supprimé."),
            _ => InspectionResult.Recommended("Windows limite le trafic réseau pendant le multimédia (valeur par défaut)."),
        });

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        var v = NetTuning.ReadDword(NetTuning.MultimediaKey, Name);
        return Task.FromResult(JsonSerializer.Serialize(new Backup(v is not null, v ?? 0)));
    }

    public Task ApplyAsync(CancellationToken ct) { NetTuning.WriteDword(NetTuning.MultimediaKey, Name, -1); return Task.CompletedTask; }
    public Task<bool> VerifyAsync(CancellationToken ct) => Task.FromResult(NetTuning.ReadDword(NetTuning.MultimediaKey, Name) == -1);

    public Task RestoreAsync(string backup, CancellationToken ct)
    {
        var b = JsonSerializer.Deserialize<Backup>(backup) ?? throw new InvalidOperationException("Sauvegarde illisible.");
        if (b.Existed) NetTuning.WriteDword(NetTuning.MultimediaKey, Name, b.Value); else NetTuning.DeleteValue(NetTuning.MultimediaKey, Name);
        return Task.CompletedTask;
    }
}

/// <summary>Algorithme de Nagle et acquittements retardés désactivés sur les cartes actives : les petits paquets (actions de jeu) partent immédiatement.</summary>
public sealed class NagleOptimization : IOptimization
{
    private sealed record Item(string Guid, int? Ack, int? NoDelay);
    private const string Ack = "TcpAckFrequency", NoDelay = "TCPNoDelay";

    public string Id => "network.nagle";
    public string Title => "Réseau : envoi immédiat des petits paquets (Nagle désactivé)";
    public string Description => "Désactive le regroupement des petits paquets (algorithme de Nagle) et les acquittements retardés sur vos cartes réseau actives.";
    public string Consequences => "Les petits paquets d'un jeu en ligne partent sans attendre : la latence peut baisser de quelques millisecondes. Très légère hausse du nombre de paquets envoyés ; aucun effet sur les téléchargements. Annulable.";
    public string Justification => "Valeurs TcpAckFrequency = 1 et TCPNoDelay = 1 dans HKLM\\SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces\\{carte} : réglages documentés de la pile TCP de Windows, posés seulement sur les cartes connectées.";
    public bool RequiresAdministrator => true;
    public bool IsReversible => true;

    private static List<string> ActiveGuids() =>
        NetworkAdapters.List().Where(a => a.IsUp && a.Gateway is not null && Guid.TryParse(a.Id, out _))
            .Select(a => Guid.Parse(a.Id).ToString("B")).ToList();

    private static bool IsOn(string guid) =>
        NetTuning.ReadDword(NetTuning.InterfacesKey + guid, Ack) == 1 && NetTuning.ReadDword(NetTuning.InterfacesKey + guid, NoDelay) == 1;

    public Task<InspectionResult> InspectAsync(CancellationToken ct)
    {
        var g = ActiveGuids();
        if (g.Count == 0) return Task.FromResult(InspectionResult.NotNeeded("Aucune carte réseau connectée à Internet."));
        return Task.FromResult(g.All(IsOn)
            ? InspectionResult.Applied("L'envoi immédiat des petits paquets est déjà actif.")
            : InspectionResult.Recommended("Windows regroupe encore les petits paquets : ce regroupement peut ajouter de la latence en jeu."));
    }

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        var g = ActiveGuids();
        if (g.Count == 0) throw new InvalidOperationException("Aucune carte réseau connectée.");
        return Task.FromResult(JsonSerializer.Serialize(g.Select(x => new Item(x, NetTuning.ReadDword(NetTuning.InterfacesKey + x, Ack), NetTuning.ReadDword(NetTuning.InterfacesKey + x, NoDelay))).ToList()));
    }

    public Task ApplyAsync(CancellationToken ct)
    {
        foreach (var g in ActiveGuids()) { NetTuning.WriteDword(NetTuning.InterfacesKey + g, Ack, 1); NetTuning.WriteDword(NetTuning.InterfacesKey + g, NoDelay, 1); }
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync(CancellationToken ct) => Task.FromResult(ActiveGuids() is { Count: > 0 } g && g.All(IsOn));

    public Task RestoreAsync(string backup, CancellationToken ct)
    {
        var items = JsonSerializer.Deserialize<List<Item>>(backup) ?? throw new InvalidOperationException("Sauvegarde illisible.");
        foreach (var i in items)
        {
            if (!Guid.TryParse(i.Guid, out var guid)) throw new InvalidOperationException("Sauvegarde illisible.");
            var key = NetTuning.InterfacesKey + guid.ToString("B");
            if (i.Ack is { } a) NetTuning.WriteDword(key, Ack, a); else NetTuning.DeleteValue(key, Ack);
            if (i.NoDelay is { } n) NetTuning.WriteDword(key, NoDelay, n); else NetTuning.DeleteValue(key, NoDelay);
        }
        return Task.CompletedTask;
    }
}

/// <summary>Propriété avancée d'une carte Ethernet (LSO, modération d'interruptions, contrôle de flux) : lue, changée par l'assistant administrateur, relue, annulable.</summary>
public sealed class AdvancedPropertyOptimization : IOptimization
{
    private sealed record Backup(string AdapterName, string PreviousValue);
    private readonly string _verb, _keyword, _target, _applied, _notApplied;

    public AdvancedPropertyOptimization(string id, string title, string description, string consequences, string justification,
        string verb, string keyword, string target, string appliedText, string notAppliedText)
    {
        Id = id; Title = title; Description = description; Consequences = consequences; Justification = justification;
        _verb = verb; _keyword = keyword; _target = target; _applied = appliedText; _notApplied = notAppliedText;
    }

    public string Id { get; }
    public string Title { get; }
    public string Description { get; }
    public string Consequences { get; }
    public string Justification { get; }
    public bool RequiresAdministrator => true;
    public bool IsReversible => true;

    private static AdapterInfo? Adapter() => NetworkAdapters.List().Where(a => a.IsUp && a.Kind == AdapterKind.Ethernet)
        .OrderByDescending(a => a.Gateway is not null).ThenByDescending(a => a.SpeedBitsPerSecond).FirstOrDefault();

    public Task<InspectionResult> InspectAsync(CancellationToken ct)
    {
        if (Adapter() is not { } a) return Task.FromResult(InspectionResult.NotNeeded("Aucune carte Ethernet active : rien à régler."));
        var v = NetworkSystem.ReadAdvanced(a.Name, _keyword);
        if (v is null) return Task.FromResult(InspectionResult.NotNeeded("Votre carte réseau n'expose pas ce réglage."));
        return Task.FromResult(v == _target ? InspectionResult.Applied(_applied) : InspectionResult.NotNeeded(_notApplied));
    }

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        var a = Adapter() ?? throw new InvalidOperationException("Aucune carte Ethernet active.");
        var v = NetworkSystem.ReadAdvanced(a.Name, _keyword) ?? throw new InvalidOperationException("Réglage illisible : aucune modification.");
        return Task.FromResult(JsonSerializer.Serialize(new Backup(a.Name, v)));
    }

    public async Task ApplyAsync(CancellationToken ct)
    {
        var a = Adapter() ?? throw new InvalidOperationException("Aucune carte Ethernet active.");
        var error = await NetAdminConfig.ApplyAsync(_verb, a.Name, _target);
        if (error is not null) throw new InvalidOperationException(error);
    }

    public async Task<bool> VerifyAsync(CancellationToken ct)
    {
        for (var i = 0; i < 12; i++)   // la carte redémarre : on attend qu'elle revienne
        {
            if (Adapter() is { } a && NetworkSystem.ReadAdvanced(a.Name, _keyword) == _target) return true;
            await Task.Delay(500, ct);
        }
        return false;
    }

    public async Task RestoreAsync(string backup, CancellationToken ct)
    {
        var b = JsonSerializer.Deserialize<Backup>(backup) ?? throw new InvalidOperationException("Sauvegarde illisible.");
        var error = await NetAdminConfig.ApplyAsync(_verb, b.AdapterName, b.PreviousValue);
        if (error is not null) throw new InvalidOperationException(error);
    }
}

/// <summary>Les trois réglages de carte proposés dans la page Network (à cocher soi-même : leur effet dépend de la carte).</summary>
public static class NetAdapterTweaks
{
    public static IReadOnlyList<IOptimization> Create() => new IOptimization[]
    {
        new AdvancedPropertyOptimization("network.lso", "Carte Ethernet : segmentation matérielle des gros envois (LSO) désactivée",
            "Désactive le Large Send Offload : la carte ne découpe plus elle-même les gros envois, c'est le processeur qui le fait.",
            "Peut réduire la gigue (variations de latence) sur certaines cartes ; utilise un peu plus le processeur lors de gros envois. Windows coupe la carte 2 à 5 secondes pendant le changement. Annulable.",
            "Propriétés avancées standard « *LsoV2IPv4 » et « *LsoV2IPv6 » de la carte (Set-NetAdapterAdvancedProperty). Réglage souvent conseillé quand on constate de la gigue ; l'effet dépend de la carte.",
            "lso", "*LsoV2IPv4", "0", "La segmentation matérielle des gros envois est déjà désactivée.", "La carte découpe elle-même les gros envois (réglage par défaut). Optionnel : à essayer en cas de gigue."),
        new AdvancedPropertyOptimization("network.interrupt-moderation", "Carte Ethernet : modération d'interruptions désactivée",
            "Désactive le regroupement des signaux que la carte envoie au processeur : chaque paquet est traité tout de suite.",
            "Peut baisser la latence de quelques centaines de microsecondes ; utilise un peu plus le processeur, surtout pendant les gros transferts. Windows coupe la carte 2 à 5 secondes pendant le changement. Annulable.",
            "Propriété avancée standard « *InterruptModeration » de la carte (Set-NetAdapterAdvancedProperty). Compromis connu entre latence et charge processeur ; l'effet dépend de la carte.",
            "irq", "*InterruptModeration", "0", "La modération d'interruptions est déjà désactivée.", "La carte regroupe ses interruptions (réglage par défaut). Optionnel : latence un peu plus basse, processeur un peu plus sollicité."),
        new AdvancedPropertyOptimization("network.flow-control", "Carte Ethernet : contrôle de flux désactivé",
            "Désactive le contrôle de flux : la carte n'accepte plus les demandes de pause venant du routeur ou du switch.",
            "Évite des micro-pauses du trafic quand le routeur demande de ralentir ; peut perdre des paquets si votre réseau local est saturé. Windows coupe la carte 2 à 5 secondes pendant le changement. Annulable.",
            "Propriété avancée standard « *FlowControl » de la carte (Set-NetAdapterAdvancedProperty). L'effet dépend de la carte et du réseau.",
            "flow", "*FlowControl", "0", "Le contrôle de flux est déjà désactivé.", "Le contrôle de flux est actif (réglage par défaut). Optionnel : évite des micro-pauses, au risque de pertes si le réseau local est saturé."),
    };
}
