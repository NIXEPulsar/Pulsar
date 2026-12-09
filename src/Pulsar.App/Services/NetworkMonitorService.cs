using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using Pulsar.Core.Network;

namespace Pulsar.App.Services;

/// <summary>
/// Mesures réseau en direct (une par seconde) : ping vers la box et vers Internet, gigue, pertes, débit montant et descendant,
/// carte réseau utilisée et Wi-Fi. Ne tourne que lorsque la page Network est affichée : aucun coût ailleurs.
/// Toutes les valeurs viennent de vraies mesures (ICMP, compteurs Windows) ; sans réponse, il n'y a pas de valeur.
/// </summary>
public sealed class NetworkMonitorService : IDisposable
{
    /// <summary>Serveur public stable (Cloudflare) servant de référence « Internet ». Ce n'est pas le serveur d'un jeu.</summary>
    public static readonly IPAddress InternetTarget = IPAddress.Parse("1.1.1.1");
    public const int PingTimeoutMs = 1000;

    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private NetworkInterface? _nic;
    private string? _nicId;
    private TransferSample? _previous;
    private DateTime _lastAdapterRefresh = DateTime.MinValue;
    private int _tick;

    public PingWindow Gateway { get; } = new(60);
    public PingWindow Internet { get; } = new(60);
    public AdapterInfo? Adapter { get; private set; }
    public Throughput? Throughput { get; private set; }
    public WifiInfo? Wifi { get; private set; }
    public bool Running => _loop is { IsCompleted: false };

    /// <summary>Levé sur un thread d'arrière-plan à chaque mesure.</summary>
    public event Action? Updated;

    public void Start()
    {
        lock (_gate)
        {
            if (Running) return;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _loop = Task.Run(() => LoopAsync(token));
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_gate) { cts = _cts; _cts = null; }
        try { cts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        while (!ct.IsCancellationRequested)
        {
            var started = clock.ElapsedMilliseconds;
            try { await TickAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { App.Log("Mesure réseau : " + ex.Message); }
            var wait = 1000 - (int)(clock.ElapsedMilliseconds - started);
            try { if (wait > 0) await Task.Delay(wait, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow - _lastAdapterRefresh > TimeSpan.FromSeconds(5)) RefreshAdapter();

        var gateway = Adapter?.Gateway is { } g && IPAddress.TryParse(g, out var gwIp) ? gwIp : null;
        var gwTask = gateway is null ? Task.FromResult<double?>(null) : PingAsync(gateway, ct);
        var netTask = PingAsync(InternetTarget, ct);
        await Task.WhenAll(gwTask, netTask).ConfigureAwait(false);
        if (gateway is not null) Gateway.Add(gwTask.Result);
        Internet.Add(netTask.Result);

        ReadThroughput();
        if (_tick++ % 5 == 0 && Adapter?.Kind == AdapterKind.WiFi) Wifi = NetworkSystem.ReadWifi();
        else if (Adapter?.Kind != AdapterKind.WiFi) Wifi = null;
        Updated?.Invoke();
    }

    private void RefreshAdapter()
    {
        _lastAdapterRefresh = DateTime.UtcNow;
        try
        {
            var primary = NetworkAdapters.PickPrimary(NetworkAdapters.List());
            if (primary?.Id != _nicId)
            {
                // Autre carte (câble branché, Wi-Fi coupé…) : les anciennes mesures ne la concernent plus.
                Gateway.Clear(); Internet.Clear(); _previous = null; Throughput = null;
                _nicId = primary?.Id;
                _nic = primary is null ? null : NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id == primary.Id);
            }
            Adapter = primary;
        }
        catch (Exception ex) when (ex is NetworkInformationException or InvalidOperationException) { App.Log("Carte réseau : " + ex.Message); }
    }

    private void ReadThroughput()
    {
        if (_nic is null) { Throughput = null; return; }
        try
        {
            var s = _nic.GetIPv4Statistics();
            var now = new TransferSample(s.BytesReceived, s.BytesSent, Environment.TickCount64);
            if (_previous is { } prev) Throughput = ThroughputCalculator.Compute(prev, now);
            _previous = now;
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException) { Throughput = null; }
    }

    private static async Task<double?> PingAsync(IPAddress target, CancellationToken ct)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(target, PingTimeoutMs).WaitAsync(ct).ConfigureAwait(false);
            return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
        }
        catch (PingException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    public void Dispose() => Stop();
}
