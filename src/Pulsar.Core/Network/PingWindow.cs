namespace Pulsar.Core.Network;

/// <summary>Statistiques d'une série de pings. Toutes les valeurs viennent de mesures réelles ; une série vide n'a aucune valeur.</summary>
public sealed record PingStats(int Sent, int Lost, double? LastMs, double? AvgMs, double? MinMs, double? MaxMs, double? JitterMs)
{
    public static readonly PingStats Empty = new(0, 0, null, null, null, null, null);
    public bool HasData => Sent > 0;
    /// <summary>Aucune réponse sur toute la fenêtre : la cible est injoignable.</summary>
    public bool Unreachable => Sent > 0 && Lost == Sent;
    public double LossPercent => Sent == 0 ? 0 : 100.0 * Lost / Sent;
}

/// <summary>
/// Fenêtre glissante de pings (une valeur par envoi, null = pas de réponse dans le délai).
/// Gigue (« jitter ») = moyenne des écarts absolus entre deux réponses consécutives : un ping stable a une gigue proche de 0.
/// </summary>
public sealed class PingWindow
{
    private readonly object _gate = new();
    private readonly Queue<double?> _samples = new();
    private readonly int _capacity;

    public PingWindow(int capacity = 60)
    {
        if (capacity < 2) throw new ArgumentOutOfRangeException(nameof(capacity), "Au moins 2 mesures.");
        _capacity = capacity;
    }

    public void Add(double? rttMs)
    {
        lock (_gate)
        {
            _samples.Enqueue(rttMs is { } v && double.IsFinite(v) && v >= 0 ? v : null);
            while (_samples.Count > _capacity) _samples.Dequeue();
        }
    }

    public void Clear() { lock (_gate) _samples.Clear(); }

    public IReadOnlyList<double?> Samples() { lock (_gate) return _samples.ToList(); }

    public PingStats Stats()
    {
        List<double?> copy;
        lock (_gate) copy = _samples.ToList();
        return Compute(copy);
    }

    public static PingStats Compute(IReadOnlyList<double?> samples)
    {
        if (samples.Count == 0) return PingStats.Empty;
        var ok = samples.Where(s => s.HasValue).Select(s => s!.Value).ToList();
        var lost = samples.Count - ok.Count;
        if (ok.Count == 0) return new PingStats(samples.Count, lost, null, null, null, null, null);
        double? jitter = null;
        if (ok.Count >= 2)
        {
            double sum = 0;
            for (var i = 1; i < ok.Count; i++) sum += Math.Abs(ok[i] - ok[i - 1]);
            jitter = sum / (ok.Count - 1);
        }
        return new PingStats(samples.Count, lost, samples[^1], ok.Average(), ok.Min(), ok.Max(), jitter);
    }
}

public enum NetworkQuality { Unknown, Excellent, Good, Fair, Poor }

public static class NetworkQualityRules
{
    // Seuils documentés (jeux en ligne) : ils jugent la connexion vers un serveur public stable (1.1.1.1), pas vers le serveur d'un jeu précis.
    public const double PoorLossPercent = 5, FairLossPercent = 1;
    public const double PoorLatencyMs = 150, FairLatencyMs = 80, GoodLatencyMs = 40;
    public const double PoorJitterMs = 40, FairJitterMs = 20, GoodJitterMs = 10;

    public static NetworkQuality Classify(PingStats internet)
    {
        if (!internet.HasData) return NetworkQuality.Unknown;
        if (internet.Unreachable) return NetworkQuality.Poor;
        var avg = internet.AvgMs ?? 0;
        var jitter = internet.JitterMs ?? 0;
        if (internet.LossPercent >= PoorLossPercent || avg >= PoorLatencyMs || jitter >= PoorJitterMs) return NetworkQuality.Poor;
        if (internet.LossPercent >= FairLossPercent || avg >= FairLatencyMs || jitter >= FairJitterMs) return NetworkQuality.Fair;
        if (avg >= GoodLatencyMs || jitter >= GoodJitterMs) return NetworkQuality.Good;
        return NetworkQuality.Excellent;
    }
}

/// <summary>Compteurs d'octets d'une carte réseau à un instant donné.</summary>
public readonly record struct TransferSample(long BytesReceived, long BytesSent, long TimestampMs);

public readonly record struct Throughput(double DownMbps, double UpMbps);

public static class ThroughputCalculator
{
    /// <summary>Débit moyen entre deux lectures. Null si l'intervalle est nul ou si un compteur a diminué (carte réinitialisée) : jamais de valeur inventée.</summary>
    public static Throughput? Compute(TransferSample previous, TransferSample current)
    {
        var ms = current.TimestampMs - previous.TimestampMs;
        if (ms <= 0) return null;
        var rx = current.BytesReceived - previous.BytesReceived;
        var tx = current.BytesSent - previous.BytesSent;
        if (rx < 0 || tx < 0) return null;
        var seconds = ms / 1000.0;
        return new Throughput(rx * 8 / 1_000_000.0 / seconds, tx * 8 / 1_000_000.0 / seconds);
    }
}
