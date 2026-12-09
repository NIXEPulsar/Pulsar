using System.Net.Http;
using System.Net.NetworkInformation;
using Pulsar.Core.Network;

namespace Pulsar.App.Services;

/// <summary>
/// Mesure le ping au repos, puis pendant que la ligne est occupée (téléchargement, puis envoi) vers le service public de test de débit de Cloudflare.
/// Consomme environ 50 Mo en tout. Rien n'est enregistré ni envoyé d'autre que des octets aléatoires.
/// </summary>
public static class BufferbloatTest
{
    private const string DownUrl = "https://speed.cloudflare.com/__down?bytes=100000000";
    private const string UpUrl = "https://speed.cloudflare.com/__up";
    private static readonly System.Net.IPAddress Target = NetworkMonitorService.InternetTarget;

    public static async Task<BloatResult?> RunAsync(Action<string> progress, CancellationToken ct)
    {
        var idle = await PingSeriesAsync(12, 250, ct);
        if (idle.Count < BufferbloatRules.MinSamples) return null;

        progress(Pulsar.Core.Localization.Loc.T("Ping sous charge : téléchargement…"));
        var down = await UnderLoadAsync(download: true, idle, ct);
        progress(Pulsar.Core.Localization.Loc.T("Ping sous charge : envoi…"));
        var up = await UnderLoadAsync(download: false, idle, ct);
        return BufferbloatRules.Worst(down, up);
    }

    private static async Task<BloatResult?> UnderLoadAsync(bool download, List<double> idle, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var loads = Enumerable.Range(0, 3).Select(_ => download ? DrainAsync(http, stop.Token) : FloodAsync(http, stop.Token)).ToList();
        try
        {
            await Task.Delay(2500, ct);                       // laisse la ligne se remplir avant de mesurer
            var loaded = await PingSeriesAsync(16, 300, ct);
            return BufferbloatRules.Evaluate(idle, loaded, download ? Pulsar.Core.Localization.Loc.T("un téléchargement") : Pulsar.Core.Localization.Loc.T("un envoi"));
        }
        finally
        {
            stop.Cancel();
            try { await Task.WhenAll(loads); } catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException) { }
        }
    }

    private static async Task DrainAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            using var resp = await http.GetAsync(DownUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            await using var s = await resp.Content.ReadAsStreamAsync(ct);
            var buf = new byte[64 * 1024];
            while (await s.ReadAsync(buf, ct) > 0) { }
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException) { }
    }

    private static async Task FloodAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                using var content = new ByteArrayContent(new byte[4_000_000]);
                using var resp = await http.PostAsync(UpUrl, content, ct);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException) { }
    }

    private static async Task<List<double>> PingSeriesAsync(int count, int gapMs, CancellationToken ct)
    {
        var list = new List<double>();
        using var ping = new Ping();
        for (var i = 0; i < count && !ct.IsCancellationRequested; i++)
        {
            try
            {
                var r = await ping.SendPingAsync(Target, 1500);
                if (r.Status == IPStatus.Success) list.Add(r.RoundtripTime);
            }
            catch (PingException) { }
            await Task.Delay(gapMs, ct);
        }
        return list;
    }
}
