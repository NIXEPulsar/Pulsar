namespace Pulsar.Core.Gaming;

public sealed record FrameStatistics(
    int FrameCount, double AverageFps, double AverageFrametimeMs, double OnePercentLowFps, double MaxFrametimeMs);

public static class FrameStats
{
    /// <summary>
    /// Calcule FPS moyen, frametime moyen et « 1% low » à partir de frametimes en millisecondes.
    /// 1% low = FPS correspondant à la moyenne des 1% d'images les plus lentes (au moins une image).
    /// Retourne null s'il n'y a aucune image valide : on n'invente jamais de FPS.
    /// </summary>
    public static FrameStatistics? Compute(IReadOnlyList<double> frametimesMs)
    {
        var valid = frametimesMs.Where(f => f > 0 && double.IsFinite(f)).ToArray();
        if (valid.Length == 0) return null;

        var avg = valid.Average();
        var worstCount = Math.Max(1, (int)Math.Ceiling(valid.Length * 0.01));
        var worstAvg = valid.OrderByDescending(f => f).Take(worstCount).Average();

        return new FrameStatistics(valid.Length, 1000.0 / avg, avg, 1000.0 / worstAvg, valid.Max());
    }
}
