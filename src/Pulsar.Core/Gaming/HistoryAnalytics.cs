using System.Globalization;
using System.Text;
using Pulsar.Core.Benchmarks;

namespace Pulsar.Core.Gaming;

public enum HistoryPeriod { Days7, Days30, Days90, All }

public sealed record GameSummary(string Game, int Sessions, double TotalHours, double AverageFps, double WorstOnePercentLow, double? MaxCpuTemp, double? MaxGpuTemp);

/// <summary>Calculs de l'historique : uniquement à partir des sessions réellement enregistrées. Aucune donnée n'est complétée.</summary>
public static class HistoryAnalytics
{
    public static IReadOnlyList<GameSessionRecord> Filter(IEnumerable<GameSessionRecord> sessions, HistoryPeriod period, DateTimeOffset now)
    {
        TimeSpan? span = period switch { HistoryPeriod.Days7 => TimeSpan.FromDays(7), HistoryPeriod.Days30 => TimeSpan.FromDays(30), HistoryPeriod.Days90 => TimeSpan.FromDays(90), _ => null };
        return sessions.Where(s => span is null || now - s.StartedAt <= span).OrderBy(s => s.StartedAt).ToList();
    }

    /// <summary>Résumé par jeu ; le FPS moyen est pondéré par le nombre d'images de chaque session.</summary>
    public static IReadOnlyList<GameSummary> PerGame(IEnumerable<GameSessionRecord> sessions) =>
        sessions.GroupBy(s => s.Game, StringComparer.CurrentCultureIgnoreCase).Select(g =>
        {
            var frames = g.Sum(s => (double)s.Frames);
            var fps = frames <= 0 ? 0 : g.Sum(s => s.AverageFps * s.Frames) / frames;
            return new GameSummary(g.First().Game, g.Count(), g.Sum(s => s.DurationSeconds) / 3600.0, fps, g.Min(s => s.OnePercentLowFps),
                g.Where(s => s.MaxCpuTemp.HasValue).Select(s => s.MaxCpuTemp).DefaultIfEmpty().Max(),
                g.Where(s => s.MaxGpuTemp.HasValue).Select(s => s.MaxGpuTemp).DefaultIfEmpty().Max());
        }).OrderByDescending(g => g.TotalHours).ToList();

    /// <summary>FPS moyen par jour (moyenne pondérée par images) pour le graphique d'une période ; les jours sans session sont absents.</summary>
    public static IReadOnlyList<(DateOnly Day, double Fps)> DailyAverageFps(IEnumerable<GameSessionRecord> sessions) =>
        sessions.GroupBy(s => DateOnly.FromDateTime(s.StartedAt.LocalDateTime))
            .OrderBy(g => g.Key)
            .Select(g => (g.Key, g.Sum(s => s.Frames) <= 0 ? 0 : g.Sum(s => s.AverageFps * s.Frames) / g.Sum(s => (double)s.Frames))).ToList();

    /// <summary>
    /// Courbe des FPS d'une session : une valeur par fenêtre de temps (images / durée de la fenêtre), réduite à au plus
    /// <paramref name="maxPoints"/> points. Retourne une liste vide s'il n'y a aucune image valide.
    /// </summary>
    public static double[] Timeline(IReadOnlyList<double> frametimesMs, int maxPoints = 240)
    {
        var valid = frametimesMs.Where(f => double.IsFinite(f) && f > 0).ToList();
        if (valid.Count == 0 || maxPoints < 1) return Array.Empty<double>();
        var totalMs = valid.Sum();
        var window = Math.Max(1000.0, totalMs / maxPoints); // au moins 1 s par point
        var points = new List<double>();
        double acc = 0; int n = 0;
        foreach (var f in valid)
        {
            acc += f; n++;
            if (acc >= window) { points.Add(n * 1000.0 / acc); acc = 0; n = 0; }
        }
        if (n > 0 && acc >= 250) points.Add(n * 1000.0 / acc); // dernier morceau seulement s'il est assez long pour être fiable
        return points.ToArray();
    }

    public static string ToCsv(IEnumerable<GameSessionRecord> sessions)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("date;jeu;processus;duree_s;fps_moyen;1pct_low;frametime_moyen_ms;frametime_max_ms;images;cpu_temp_moy;cpu_temp_max;gpu_temp_moy;gpu_temp_max;cpu_w_moy;gpu_w_moy\n");
        string D(double? v) => v is { } x ? x.ToString("0.##", inv) : "";
        string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        foreach (var s in sessions)
            sb.Append(s.StartedAt.ToString("s", inv)).Append(';').Append(Q(s.Game)).Append(';').Append(Q(s.Process)).Append(';')
              .Append(D(s.DurationSeconds)).Append(';').Append(D(s.AverageFps)).Append(';').Append(D(s.OnePercentLowFps)).Append(';')
              .Append(D(s.AverageFrametimeMs)).Append(';').Append(D(s.MaxFrametimeMs)).Append(';').Append(s.Frames).Append(';')
              .Append(D(s.AvgCpuTemp)).Append(';').Append(D(s.MaxCpuTemp)).Append(';').Append(D(s.AvgGpuTemp)).Append(';').Append(D(s.MaxGpuTemp)).Append(';')
              .Append(D(s.AvgCpuPower)).Append(';').Append(D(s.AvgGpuPower)).Append('\n');
        return sb.ToString();
    }

    /// <summary>Rapport de session : seules les valeurs réellement mesurées sont écrites, les autres sont marquées « non mesuré ».</summary>
    public static string SessionReport(GameSessionRecord r, IReadOnlyList<double>? timeline)
    {
        var inv = CultureInfo.CurrentCulture;
        string V(double? v, string unit, string fmt = "0") => v is { } x ? x.ToString(fmt, inv) + " " + unit : "non mesuré";
        var d = TimeSpan.FromSeconds(r.DurationSeconds);
        var sb = new StringBuilder();
        sb.AppendLine("SESSION : " + r.Game.ToUpperInvariant());
        sb.AppendLine("Date : " + r.StartedAt.LocalDateTime.ToString("g", inv));
        sb.AppendLine($"Durée : {(int)d.TotalHours} h {d.Minutes:00} min {d.Seconds:00} s");
        sb.AppendLine("Images mesurées : " + r.Frames.ToString("N0", inv));
        sb.AppendLine();
        sb.AppendLine("FPS moyen : " + V(r.AverageFps, "FPS"));
        sb.AppendLine("1% low : " + V(r.OnePercentLowFps, "FPS"));
        sb.AppendLine("Frametime moyen : " + V(r.AverageFrametimeMs, "ms", "0.0") + " · max : " + V(r.MaxFrametimeMs, "ms", "0.0"));
        sb.AppendLine("Température CPU : moyenne " + V(r.AvgCpuTemp, "°C") + " · max " + V(r.MaxCpuTemp, "°C"));
        sb.AppendLine("Température GPU : moyenne " + V(r.AvgGpuTemp, "°C") + " · max " + V(r.MaxGpuTemp, "°C"));
        sb.AppendLine("Consommation CPU moyenne : " + V(r.AvgCpuPower, "W") + " · GPU : " + V(r.AvgGpuPower, "W"));
        if (timeline is { Count: > 1 })
        {
            sb.AppendLine();
            sb.AppendLine($"Évolution des FPS pendant la partie ({timeline.Count} points) — min {timeline.Min():0}, max {timeline.Max():0} :");
            const string Bars = "▁▂▃▄▅▆▇█";
            var lo = timeline.Min(); var hi = timeline.Max();
            var step = Math.Max(1, timeline.Count / 80);
            sb.AppendLine(string.Concat(timeline.Where((_, i) => i % step == 0).Select(v => Bars[hi - lo < 1e-9 ? 3 : (int)Math.Round((v - lo) / (hi - lo) * 7)])));
        }
        else sb.AppendLine("\nÉvolution des FPS : non enregistrée pour cette session.");
        return sb.ToString();
    }
}

/// <summary>Paires « avant optimisation » / « après optimisation » du même test, comparées par <see cref="BenchmarkComparer"/>.</summary>
public static class BeforeAfter
{
    public sealed record Pair(BenchmarkResult Before, BenchmarkResult After, BenchmarkComparison Comparison);

    public static IReadOnlyList<Pair> Pairs(IEnumerable<BenchmarkResult> results)
    {
        var list = new List<Pair>();
        foreach (var g in results.Where(r => r.Score > 0).GroupBy(r => (r.Kind, r.Name)))
        {
            var before = g.Where(r => r.Label?.Contains("Avant", StringComparison.OrdinalIgnoreCase) == true).OrderByDescending(r => r.Timestamp).FirstOrDefault();
            var after = g.Where(r => r.Label?.Contains("Après", StringComparison.OrdinalIgnoreCase) == true).OrderByDescending(r => r.Timestamp).FirstOrDefault();
            if (before is null || after is null || after.Timestamp <= before.Timestamp) continue; // l'après doit être postérieur à l'avant
            list.Add(new Pair(before, after, BenchmarkComparer.Compare(before, after)));
        }
        return list.OrderBy(p => p.After.Name).ToList();
    }
}
