using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Pulsar.Core.Network;

namespace Pulsar.App.Services;

/// <summary>Lectures système du module réseau (aucune modification, aucun droit administrateur).</summary>
public static class NetworkSystem
{
    /// <summary>Wi-Fi actif, lu avec « netsh wlan show interfaces » (outil Windows, lecture seule). Null sans Wi-Fi.</summary>
    public static WifiInfo? ReadWifi()
    {
        try
        {
            var psi = new ProcessStartInfo("netsh", "wlan show interfaces")
            {
                RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
            };
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                psi.StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { /* encodage par défaut */ }
            using var p = Process.Start(psi);
            if (p is null) return null;
            var text = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(3000)) { try { p.Kill(); } catch (InvalidOperationException) { } return null; }
            return WifiParser.Parse(text);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            App.Log("Wi-Fi : " + ex.Message);
            return null;
        }
    }

    /// <summary>Optimisation automatique de la fenêtre de réception TCP (Normal / Disabled / Restricted…), ou null si illisible.</summary>
    public static string? ReadTcpAutoTuning()
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\StandardCimv2", "SELECT AutoTuningLevelLocal FROM MSFT_NetTCPSetting WHERE SettingName='Internet'");
            foreach (var o in s.Get())
            {
                return Convert.ToInt32(o["AutoTuningLevelLocal"], CultureInfo.InvariantCulture) switch
                {
                    0 => "Disabled", 1 => "HighlyRestricted", 2 => "Restricted", 3 => "Normal", 4 => "Experimental", _ => null,
                };
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or InvalidCastException or FormatException or COMException)
        { App.Log("Lecture TCP : " + ex.Message); }
        return null;
    }

    /// <summary>Vrai si la fonction « Ethernet à économie d'énergie » (EEE) est activée sur la carte, faux si désactivée, null si la carte ne l'expose pas.</summary>
    public static bool? ReadEthernetEee(string adapterName) => ReadAdvanced(adapterName, "*EEE") is { } v ? v == "1" : null;

    /// <summary>Valeur d'une propriété avancée standard de la carte (« *LsoV2IPv4 », « *InterruptModeration »…), ou null si la carte ne l'expose pas.</summary>
    public static string? ReadAdvanced(string adapterName, string keyword)
    {
        try
        {
            var name = adapterName.Replace("\\", "\\\\").Replace("'", "\\'");
            using var s = new ManagementObjectSearcher(@"root\StandardCimv2",
                $"SELECT RegistryValue FROM MSFT_NetAdapterAdvancedProperty WHERE Name='{name}' AND RegistryKeyword='{keyword}'");
            foreach (var o in s.Get())
                if (o["RegistryValue"] is string[] { Length: > 0 } v) return v[0];
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or InvalidCastException or COMException)
        { App.Log("Lecture " + keyword + " : " + ex.Message); }
        return null;
    }

    public sealed record ProcessConnections(string Name, int Connections, bool KnownTransferApp);

    /// <summary>Applications dont les transferts de fond sont fréquents (synchronisation, lanceurs de jeux, torrents).</summary>
    private static readonly HashSet<string> TransferApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "onedrive", "dropbox", "googledrivefs", "steam", "steamwebhelper", "epicgameslauncher", "battle.net", "agent",
        "eadesktop", "origin", "ubisoftconnect", "upc", "qbittorrent", "utorrent", "bittorrent", "deluge", "transmission-qt",
    };

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int tableClass, uint reserved);

    /// <summary>
    /// Connexions TCP établies par application (IPv4). C'est un NOMBRE DE CONNEXIONS, pas un débit : Windows ne fournit le débit
    /// par application qu'avec les droits administrateur. Sert à repérer quelles applications communiquent en ce moment.
    /// </summary>
    public static IReadOnlyList<ProcessConnections> ReadConnectionsByProcess()
    {
        const int AfInet = 2, TcpTableOwnerPidAll = 5, StateEstablished = 5, RowSize = 24;
        var size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
        if (size <= 0) return Array.Empty<ProcessConnections>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidAll, 0) != 0) return Array.Empty<ProcessConnections>();
            var count = Marshal.ReadInt32(buffer);
            var perPid = new Dictionary<int, int>();
            for (var i = 0; i < count; i++)
            {
                var row = buffer + 4 + i * RowSize;
                if (Marshal.ReadInt32(row) != StateEstablished) continue;
                var pid = Marshal.ReadInt32(row + 20);
                if (pid is 0 or 4 || pid == Environment.ProcessId) continue;
                perPid[pid] = perPid.GetValueOrDefault(pid) + 1;
            }
            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var (pid, n) in perPid)
            {
                try
                {
                    using var proc = Process.GetProcessById(pid);
                    byName[proc.ProcessName] = byName.GetValueOrDefault(proc.ProcessName) + n;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { /* processus terminé entre-temps */ }
            }
            return byName.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kv => new ProcessConnections(kv.Key, kv.Value, TransferApps.Contains(kv.Key))).ToList();
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
