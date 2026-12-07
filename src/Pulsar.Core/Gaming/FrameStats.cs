namespace Pulsar.Core.Gaming;

public sealed record FrameStatistics(
    int FrameCount, double AverageFps, double AverageFrametimeMs, double OnePercentLowFps, double MaxFrametimeMs,
    double MinFps = 0, double? PointOneLowFps = null);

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
        var worstCount = Math.Max(1, (valid.Length + 99) / 100); // plafond de 1 %
        var worstAvg = valid.OrderByDescending(f => f).Take(worstCount).Average();

        // 0,1 % low : seulement s'il y a au moins 1000 images (sinon une seule image ferait la statistique : non fiable).
        double? pointOne = null;
        if (valid.Length >= 1000)
        {
            var n = (valid.Length + 999) / 1000; // plafond de 0,1 %
            pointOne = 1000.0 / valid.OrderByDescending(f => f).Take(n).Average();
        }

        return new FrameStatistics(valid.Length, 1000.0 / avg, avg, 1000.0 / worstAvg, valid.Max(), 1000.0 / valid.Max(), pointOne);
    }
}
