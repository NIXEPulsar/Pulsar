using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Pulsar.Core.Network;

/// <summary>Résultat de mesure d'un serveur DNS : latence médiane de vraies requêtes (UDP, port 53).</summary>
public sealed record DnsResult(string Name, string Address, double? MedianMs, int Answered, int Asked, bool IsCurrent);

/// <summary>
/// Mesure du temps de réponse d'un serveur DNS avec de vraies requêtes « A » (RFC 1035). Aucune réponse inventée :
/// une requête sans réponse valide dans le délai compte comme perdue.
/// </summary>
public static class DnsProbe
{
    public static byte[] BuildQuery(ushort id, string host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253) throw new ArgumentException("Nom de domaine invalide.", nameof(host));
        var ms = new MemoryStream();
        ms.WriteByte((byte)(id >> 8)); ms.WriteByte((byte)id);
        ms.WriteByte(0x01); ms.WriteByte(0x00);   // drapeaux : requête standard, récursion demandée
        ms.WriteByte(0); ms.WriteByte(1);         // une question
        ms.Write(new byte[6]);                    // aucune réponse / autorité / information supplémentaire
        foreach (var label in host.TrimEnd('.').Split('.'))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            if (bytes.Length is 0 or > 63) throw new ArgumentException("Nom de domaine invalide.", nameof(host));
            ms.WriteByte((byte)bytes.Length);
            ms.Write(bytes);
        }
        ms.WriteByte(0);
        ms.WriteByte(0); ms.WriteByte(1);         // type A
        ms.WriteByte(0); ms.WriteByte(1);         // classe IN
        return ms.ToArray();
    }

    /// <summary>Vrai si le paquet est la réponse à la requête <paramref name="expectedId"/>. Retourne le code de réponse (0 = succès) et le nombre de réponses.</summary>
    public static bool TryParseResponse(byte[] data, int length, ushort expectedId, out int rcode, out int answers)
    {
        rcode = -1; answers = 0;
        if (length < 12) return false;
        var id = (ushort)((data[0] << 8) | data[1]);
        if (id != expectedId) return false;
        var flags = (data[2] << 8) | data[3];
        if ((flags & 0x8000) == 0) return false;  // ce n'est pas une réponse
        rcode = flags & 0x000F;
        answers = (data[6] << 8) | data[7];
        return true;
    }

    /// <summary>Temps de réponse en millisecondes, ou null (pas de réponse valide : délai dépassé, erreur, réponse vide).</summary>
    public static async Task<double?> MeasureAsync(IPAddress server, string host, TimeSpan timeout, CancellationToken ct = default)
    {
        try
        {
            var id = (ushort)Random.Shared.Next(1, ushort.MaxValue);
            var query = BuildQuery(id, host);
            using var udp = new UdpClient(server.AddressFamily);
            udp.Connect(server, 53);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            var sw = Stopwatch.StartNew();
            await udp.SendAsync(query, cts.Token).ConfigureAwait(false);
            while (true)
            {
                var received = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
                var elapsed = sw.Elapsed.TotalMilliseconds;
                if (!TryParseResponse(received.Buffer, received.Buffer.Length, id, out var rcode, out var answers)) continue;
                return rcode == 0 && answers > 0 ? elapsed : null;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException or ArgumentException)
        {
            return null;
        }
    }

    public static double? Median(IEnumerable<double?> values)
    {
        var v = values.Where(x => x.HasValue).Select(x => x!.Value).OrderBy(x => x).ToList();
        if (v.Count == 0) return null;
        var mid = v.Count / 2;
        return v.Count % 2 == 1 ? v[mid] : (v[mid - 1] + v[mid]) / 2;
    }

    /// <summary>Mesure un serveur : <paramref name="rounds"/> passes sur chaque domaine, médiane des réponses valides.</summary>
    public static async Task<DnsResult> MeasureServerAsync(string name, IPAddress server, bool isCurrent,
        IReadOnlyList<string> hosts, int rounds, TimeSpan timeout, CancellationToken ct = default)
    {
        var times = new List<double?>();
        for (var r = 0; r < rounds; r++)
            foreach (var h in hosts)
            {
                ct.ThrowIfCancellationRequested();
                times.Add(await MeasureAsync(server, h, timeout, ct).ConfigureAwait(false));
            }
        return new DnsResult(name, server.ToString(), Median(times), times.Count(t => t.HasValue), times.Count, isCurrent);
    }
}
