using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text.Json;
using Microsoft.Win32;
using Pulsar.Core.Network;
using Pulsar.Core.Optimization;

namespace Pulsar.App.Services;

/// <summary>
/// Réglages Windows de la carte réseau qui demandent les droits administrateur. Comme pour le DNS, PULSAR relance une instance sans interface qui exécute
/// UNE action d'une liste fermée (« eee », « lso », « irq », « flow » ou « dodl »), avec des paramètres validés : aucune commande libre n'est jamais transmise.
/// </summary>
public static class NetAdminConfig
{
    public const string HelperArgument = "--net-admin";
    public const int ExitOk = 0, ExitError = 3;
    /// <summary>Actions « propriété avancée de la carte » : seuls ces mots-clés Windows standard peuvent être modifiés.</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> AdvancedKeywords = new Dictionary<string, string[]>
    {
        ["eee"] = new[] { "*EEE" },
        ["lso"] = new[] { "*LsoV2IPv4", "*LsoV2IPv6" },
        ["irq"] = new[] { "*InterruptModeration" },
        ["flow"] = new[] { "*FlowControl" },
    };

    /// <summary>EEE, LSO et modération d'interruptions : 0 ou 1 ; contrôle de flux : 0 à 3.</summary>
    internal static bool ValidAdvancedValue(string verb, string value) =>
        verb == "flow" ? value is "0" or "1" or "2" or "3" : value is "0" or "1";

    internal const string PolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization";
    internal const string ConfigKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Config";

    /// <summary>Exécuté avec droits administrateur. args : --net-admin {eee|lso|irq|flow} {nom de carte} {valeur}  ou  --net-admin dodl {remove|0|1|2|3|99|100}.</summary>
    public static int RunHelper(string[] args)
    {
        try
        {
            if (args.Length == 4 && AdvancedKeywords.TryGetValue(args[1], out var keywords) && ValidAdvancedValue(args[1], args[3]) && SafeAdapterName(args[2]))
            {
                var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
                psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-NonInteractive"); psi.ArgumentList.Add("-Command");
                // Mots-clés issus d'une liste fermée, valeur validée, nom de carte vérifié : aucune commande libre.
                psi.ArgumentList.Add(string.Join("; ", keywords.Select(k =>
                    $"Set-NetAdapterAdvancedProperty -Name '{args[2]}' -RegistryKeyword '{k}' -RegistryValue {args[3]} -ErrorAction Stop")));
                using var p = Process.Start(psi);
                if (p is null) return ExitError;
                if (!p.WaitForExit(60_000)) { try { p.Kill(); } catch (InvalidOperationException) { } return ExitError; }
                return p.ExitCode == 0 ? ExitOk : ExitError;
            }
            if (args.Length == 3 && args[1] == "dodl" && (args[2] is "remove" or "0" or "1" or "2" or "3" or "99" or "100"))
            {
                if (args[2] != "remove")
                {
                    using var k = Registry.LocalMachine.CreateSubKey(PolicyKey);
                    k.SetValue("DODownloadMode", int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture), RegistryValueKind.DWord);
                }
                else
                {
                    using var k = Registry.LocalMachine.OpenSubKey(PolicyKey, writable: true);
                    k?.DeleteValue("DODownloadMode", throwOnMissingValue: false);
                }
                return ExitOk;
            }
            return ExitError;
        }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            App.Log("Réglage réseau (assistant) : " + ex.Message);
            return ExitError;
        }
    }

    /// <summary>Le nom doit exister parmi les cartes réseau du PC et ne contenir aucun caractère spécial : il est placé entre apostrophes dans une commande.</summary>
    private static bool SafeAdapterName(string name) =>
        name.Length is > 0 and <= 80 && name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '(' or ')')
        && NetworkInterface.GetAllNetworkInterfaces().Any(n => n.Name == name);

    /// <summary>Lance l'action (avec invite Windows si besoin). Retourne un message d'erreur, ou null en cas de réussite.</summary>
    public static async Task<string?> ApplyAsync(params string[] actionArgs)
    {
        var args = new[] { HelperArgument }.Concat(actionArgs).ToArray();
        int code;
        if (DnsConfig.IsAdministrator()) code = await Task.Run(() => RunHelper(args));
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
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return "Élévation refusée : rien n'a été modifié."; }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                App.Log("Réglage réseau (élévation) : " + ex.Message);
                return "Impossible de demander les droits administrateur : rien n'a été modifié.";
            }
        }
        return code == ExitOk ? null : "Windows a refusé la modification.";
    }

    internal static int? ReadDownloadMode()
    {
        try
        {
            using var p = Registry.LocalMachine.OpenSubKey(PolicyKey);
            if (p?.GetValue("DODownloadMode") is int pv) return pv;
            using var c = Registry.LocalMachine.OpenSubKey(ConfigKey);
            return c?.GetValue("DODownloadMode") as int?;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { return null; }
    }

    internal static int? ReadPolicyMode()
    {
        try { using var p = Registry.LocalMachine.OpenSubKey(PolicyKey); return p?.GetValue("DODownloadMode") as int?; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { return null; }
    }
}

/// <summary>« Ethernet à économie d'énergie » (EEE) désactivé sur la carte utilisée. Cette fonction endort la liaison entre deux paquets et ajoute parfois de petites coupures de latence.</summary>
public sealed class EthernetEeeOptimization : IOptimization
{
    private sealed record Backup(string AdapterName, string PreviousValue);

    public string Id => "network.ethernet-eee";
    public string Title => "Ethernet : économie d'énergie de la carte désactivée";
    public string Description => "Désactive la fonction « Energy Efficient Ethernet » (EEE) de la carte réseau câblée utilisée.";
    public string Consequences => "La liaison Ethernet reste éveillée : consommation électrique très légèrement plus élevée. Windows coupe la carte réseau environ 2 à 5 secondes pendant le changement : la connexion Internet est interrompue brièvement.";
    public string Justification => "Propriété avancée standard « *EEE » de la carte (Set-NetAdapterAdvancedProperty). L'EEE peut introduire de courtes latences de réveil de la liaison sur certaines cartes ; le désactiver est le conseil officiel de plusieurs fabricants quand on constate de la gigue.";
    public bool RequiresAdministrator => true;
    public bool IsReversible => true;

    private static AdapterInfo? Adapter() => NetworkAdapters.List().Where(a => a.IsUp && a.Kind == AdapterKind.Ethernet)
        .OrderByDescending(a => a.Gateway is not null).ThenByDescending(a => a.SpeedBitsPerSecond).FirstOrDefault();

    public Task<InspectionResult> InspectAsync(CancellationToken ct)
    {
        if (Adapter() is not { } a) return Task.FromResult(InspectionResult.NotNeeded("Aucune carte Ethernet active : rien à régler."));
        return Task.FromResult(NetworkSystem.ReadEthernetEee(a.Name) switch
        {
            null => InspectionResult.NotNeeded("Votre carte réseau n'expose pas ce réglage."),
            false => InspectionResult.Applied("L'économie d'énergie Ethernet est déjà désactivée."),
            true => InspectionResult.Recommended("L'économie d'énergie Ethernet (EEE) est activée : elle peut ajouter de petites coupures de latence."),
        });
    }

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        var a = Adapter() ?? throw new InvalidOperationException("Aucune carte Ethernet active.");
        var v = NetworkSystem.ReadEthernetEee(a.Name) ?? throw new InvalidOperationException("Réglage illisible : aucune modification.");
        return Task.FromResult(JsonSerializer.Serialize(new Backup(a.Name, v ? "1" : "0")));
    }

    public async Task ApplyAsync(CancellationToken ct)
    {
        var a = Adapter() ?? throw new InvalidOperationException("Aucune carte Ethernet active.");
        var error = await NetAdminConfig.ApplyAsync("eee", a.Name, "0");
        if (error is not null) throw new InvalidOperationException(error);
    }

    public async Task<bool> VerifyAsync(CancellationToken ct)
    {
        for (var i = 0; i < 12; i++)   // la carte redémarre : on attend qu'elle revienne
        {
            if (Adapter() is { } a && NetworkSystem.ReadEthernetEee(a.Name) == false) return true;
            await Task.Delay(500, ct);
        }
        return false;
    }

    public async Task RestoreAsync(string backup, CancellationToken ct)
    {
        var b = JsonSerializer.Deserialize<Backup>(backup) ?? throw new InvalidOperationException("Sauvegarde illisible.");
        var error = await NetAdminConfig.ApplyAsync("eee", b.AdapterName, b.PreviousValue);
        if (error is not null) throw new InvalidOperationException(error);
    }
}

/// <summary>
/// Mises à jour partagées de Windows (« Optimisation de la distribution ») : si elles sont réglées sur « PC sur Internet », Windows peut envoyer
/// des morceaux de mises à jour à d'autres internautes avec VOTRE connexion. Le réglage « HTTP uniquement » arrête cet envoi.
/// </summary>
public sealed class DeliveryOptimizationOptimization : IOptimization
{
    private sealed record Backup(bool HadPolicy, int Value);

    public string Id => "network.delivery-optimization";
    public string Title => "Windows : ne plus envoyer de mises à jour à d'autres PC";
    public string Description => "Règle l'Optimisation de la distribution de Windows sur « HTTP uniquement » : Windows télécharge ses mises à jour auprès de Microsoft sans les partager.";
    public string Consequences => "Aucun effet sur vos jeux ni sur la sécurité. Vos mises à jour Windows se téléchargent uniquement depuis Microsoft (parfois un peu moins vite). Réglage posé dans la stratégie de Windows.";
    public string Justification => "Stratégie officielle DODownloadMode = 0 (HTTP uniquement, sans pair à pair). Quand le mode est « PC sur Internet » (3), l'envoi de mises à jour à des inconnus utilise votre bande passante montante en arrière-plan.";
    public bool RequiresAdministrator => true;
    public bool IsReversible => true;

    public Task<InspectionResult> InspectAsync(CancellationToken ct)
    {
        var mode = NetAdminConfig.ReadDownloadMode();
        return Task.FromResult(mode switch
        {
            0 => InspectionResult.Applied("Les mises à jour de Windows ne sont déjà pas partagées."),
            3 => InspectionResult.Recommended("Windows peut envoyer des morceaux de mises à jour à des PC sur Internet avec votre connexion."),
            _ => InspectionResult.NotNeeded("Le partage de mises à jour reste limité à votre réseau local : il n'utilise pas votre connexion Internet."),
        });
    }

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        var policy = NetAdminConfig.ReadPolicyMode();
        return Task.FromResult(JsonSerializer.Serialize(new Backup(policy.HasValue, policy ?? 0)));
    }

    public async Task ApplyAsync(CancellationToken ct)
    {
        var error = await NetAdminConfig.ApplyAsync("dodl", "0");
        if (error is not null) throw new InvalidOperationException(error);
    }

    public Task<bool> VerifyAsync(CancellationToken ct) => Task.FromResult(NetAdminConfig.ReadDownloadMode() == 0);

    public async Task RestoreAsync(string backup, CancellationToken ct)
    {
        var b = JsonSerializer.Deserialize<Backup>(backup) ?? throw new InvalidOperationException("Sauvegarde illisible.");
        var error = await NetAdminConfig.ApplyAsync("dodl", b.HadPolicy ? b.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "remove");
        if (error is not null) throw new InvalidOperationException(error);
    }
}
