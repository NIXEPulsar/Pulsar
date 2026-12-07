using Pulsar.Core.Benchmarks;
using Pulsar.Core.Gaming;
using Xunit;

namespace Pulsar.Core.Tests;

public class HistoryAnalyticsTests
{
    private static GameSessionRecord S(string game, DateTimeOffset at, double fps, int frames = 1000, double? gpuMax = null, double low = 50) =>
        new(Guid.NewGuid(), at, game, game + ".exe", 600, fps, low, 1000 / fps, 40, frames, 50, 60, 55, gpuMax, null, null);

    [Fact]
    public void Filter_RespectsPeriod()
    {
        var now = DateTimeOffset.Now;
        var all = new[] { S("A", now.AddDays(-2), 100), S("A", now.AddDays(-20), 90), S("A", now.AddDays(-200), 80) };
        Assert.Single(HistoryAnalytics.Filter(all, HistoryPeriod.Days7, now));
        Assert.Equal(2, HistoryAnalytics.Filter(all, HistoryPeriod.Days30, now).Count);
        Assert.Equal(3, HistoryAnalytics.Filter(all, HistoryPeriod.All, now).Count);
    }

    [Fact]
    public void PerGame_WeightsByFrames_AndKeepsMissingTempsNull()
    {
        var now = DateTimeOffset.Now;
        var r = HistoryAnalytics.PerGame(new[] { S("A", now, 100, 3000), S("A", now, 50, 1000, 70, 30), S("B", now, 60) });
        var a = r.Single(g => g.Game == "A");
        Assert.Equal(87.5, a.AverageFps, 3);
        Assert.Equal(30, a.WorstOnePercentLow);
        Assert.Equal(70, a.MaxGpuTemp);
        Assert.Null(r.Single(g => g.Game == "B").MaxGpuTemp);
    }

    [Fact]
    public void Timeline_MatchesKnownCadence_AndIsEmptyWithoutFrames()
    {
        var frames = Enumerable.Repeat(10.0, 6000).ToList(); // 100 FPS pendant 60 s
        var t = HistoryAnalytics.Timeline(frames, 30);
        Assert.NotEmpty(t);
        Assert.All(t, v => Assert.InRange(v, 99, 101));
        Assert.True(t.Length <= 61);
        Assert.Empty(HistoryAnalytics.Timeline(Array.Empty<double>()));
        Assert.Empty(HistoryAnalytics.Timeline(new[] { double.NaN, -1.0, 0.0 }));
    }

    [Fact]
    public void Csv_HasHeaderAndRows_AndEscapesQuotes()
    {
        var csv = HistoryAnalytics.ToCsv(new[] { S("Le \"jeu\"", DateTimeOffset.Now, 100) });
        var lines = csv.TrimEnd().Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"Le \"\"jeu\"\"\"", lines[1]);
        Assert.StartsWith("date;jeu", lines[0]);
    }

    [Fact]
    public void Report_NeverInventsMissingValues()
    {
        var r = new GameSessionRecord(Guid.NewGuid(), DateTimeOffset.Now, "Valorant", "v.exe", 7200, 240, 180, 4.2, 12, 100000, null, null, null, null, null, null);
        var text = HistoryAnalytics.SessionReport(r, null);
        Assert.Contains("SESSION : VALORANT", text);
        Assert.Contains("Durée : 2 h 00", text);
        Assert.Contains("Température CPU : moyenne non mesuré", text);
        Assert.Contains("non enregistrée", text);
    }

    [Fact]
    public void BeforeAfter_PairsOnlySameTestAndChronological()
    {
        var t0 = DateTimeOffset.Now.AddHours(-2);
        BenchmarkResult R(string name, double score, string label, int min) =>
            new(Guid.NewGuid(), t0.AddMinutes(min), BenchmarkKind.Gpu, name, score, "FPS", "cond", label);
        var pairs = BeforeAfter.Pairs(new[]
        {
            R("GPU x", 80, "Avant optimisation", 0), R("GPU x", 92, "Après optimisation", 30),
            R("GPU y", 50, "Après optimisation", 0), R("GPU y", 40, "Avant optimisation", 30), // après antérieur à l'avant : ignoré
            R("GPU z", 10, "Avant optimisation", 0),                                          // pas d'après
        });
        var p = Assert.Single(pairs);
        Assert.Equal("GPU x", p.After.Name);
        Assert.Equal(15, p.Comparison.DeltaPercent, 3);
    }
}
