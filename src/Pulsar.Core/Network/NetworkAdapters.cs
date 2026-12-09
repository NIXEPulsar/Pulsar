using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Pulsar.Core.Network;

public enum AdapterKind { Ethernet, WiFi, Other }

public sealed record AdapterInfo(string Id, string Name, string Description, AdapterKind Kind, long SpeedBitsPerSecond,
    string? IPv4, string? Gateway, IReadOnlyList<string> DnsServers, bool IsUp);

public static class NetworkAdapters
{
    private static readonly Regex VirtualName = new(@"virtual|vmware|vbox|hyper-v|vethernet|loopback|tap-|wintun|tailscale|zerotier|vpn|bluetooth|pseudo",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IReadOnlyList<AdapterInfo> List()
    {
        var result = new List<AdapterInfo>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            var kind = n.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernet => AdapterKind.Ethernet,
                NetworkInterfaceType.Wireless80211 => AdapterKind.WiFi,
                _ => AdapterKind.Other,
            };
            string? ipv4 = null, gateway = null;
            var dns = new List<string>();
            try
            {
                var props = n.GetIPProperties();
                ipv4 = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
                gateway = props.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork
                    && !g.Address.Equals(System.Net.IPAddress.Any))?.Address.ToString();
                dns.AddRange(props.DnsAddresses.Where(d => d.AddressFamily == AddressFamily.InterNetwork).Select(d => d.ToString()));
            }
            catch (NetworkInformationException) { /* carte en cours de changement : champs vides */ }
            long speed = 0;
            try { speed = n.Speed; } catch (Exception ex) when (ex is PlatformNotSupportedException or NetworkInformationException) { }
            result.Add(new AdapterInfo(n.Id, n.Name, n.Description, kind, speed, ipv4, gateway, dns, n.OperationalStatus == OperationalStatus.Up));
        }
        return result;
    }

    /// <summary>Carte réellement utilisée pour Internet : active, avec une passerelle IPv4, de préférence physique (Ethernet ou Wi-Fi), la plus rapide.</summary>
    public static AdapterInfo? PickPrimary(IReadOnlyList<AdapterInfo> adapters) =>
        adapters.Where(a => a.IsUp && a.Gateway is not null && a.IPv4 is not null)
            .OrderBy(a => VirtualName.IsMatch(a.Name + " " + a.Description) ? 1 : 0)
            .ThenBy(a => a.Kind == AdapterKind.Other ? 1 : 0)
            .ThenByDescending(a => a.SpeedBitsPerSecond)
            .FirstOrDefault();
}
