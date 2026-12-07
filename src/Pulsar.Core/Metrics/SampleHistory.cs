namespace Pulsar.Core.Metrics;

public readonly record struct Sample(DateTimeOffset Time, double? Value);

/// <summary>
/// Historique d'une mesure. Conserve au plus <see cref="MaxAge"/> de données et <see cref="MaxSamples"/> points,
/// pour garder la mémoire de PULSAR faible quelle que soit la fréquence d'actualisation.
/// </summary>
public sealed class SampleHistory
{
    private readonly object _gate = new();
    private readonly Queue<Sample> _samples = new();

    public TimeSpan MaxAge { get; }
    public int MaxSamples { get; }

    public SampleHistory(TimeSpan? maxAge = null, int maxSamples = 20_000)
    {
        MaxAge = maxAge ?? TimeSpan.FromHours(1);
        MaxSamples = maxSamples;
    }

    public void Add(DateTimeOffset time, double? value)
    {
        lock (_gate)
        {
            _samples.Enqueue(new Sample(time, value));
            while (_samples.Count > MaxSamples || (_samples.Count > 0 && time - _samples.Peek().Time > MaxAge))
                _samples.Dequeue();
        }
    }

    public int Count { get { lock (_gate) return _samples.Count; } }

    public void Clear() { lock (_gate) _samples.Clear(); }

    /// <summary>
    /// Valeurs de la période demandée, ramenées à <paramref name="maxPoints"/> points maximum
    /// (moyenne par tranche). Une tranche sans aucune mesure disponible vaut null (trou dans le graphique).
    /// </summary>
    public IReadOnlyList<double?> Values(TimeSpan span, int maxPoints, DateTimeOffset? now = null)
    {
        Sample[] window;
        var reference = now ?? DateTimeOffset.UtcNow;
        lock (_gate) window = _samples.Where(s => reference - s.Time <= span).ToArray();

        if (window.Length <= maxPoints || maxPoints <= 0)
            return window.Select(s => s.Value).ToArray();

        var result = new double?[maxPoints];
        for (var i = 0; i < maxPoints; i++)
        {
            var from = (int)((long)i * window.Length / maxPoints);
            var to = (int)((long)(i + 1) * window.Length / maxPoints);
            var values = new List<double>();
            for (var j = from; j < to; j++)
                if (window[j].Value is { } v) values.Add(v);
            result[i] = values.Count == 0 ? null : values.Average();
        }
        return result;
    }
}
