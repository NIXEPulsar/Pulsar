using Pulsar.Core.Analysis;
using Pulsar.Core.Gaming;
using Xunit;

namespace Pulsar.Core.Tests;

public class ScoreAndBottleneckTests
{
    private static AnalysisReport Report(params Finding[] f) => new(DateTimeOffset.Now, f, new[] { "a", "b", "c" });

    [Fact]
    public void Score_is_100_without_findings()
    {
        var r = HealthScore.Compute(Report());
        Assert.Equal(100, r.Score);
        Assert.Empty(r.Deductions);
    }

    [Fact]
    public void Score_subtracts_visible_penalties()
    {
        var r = HealthScore.Compute(Report(
            new(FindingSeverity.Critical, "Disque", "", ""),
            new(FindingSeverity.Warning, "RAM", "", ""),
            new(FindingSeverity.Info, "Info", "", "")));
        Assert.Equal(100 - 25 - 10 - 2, r.Score);
        Assert.Equal(3, r.Deductions.Count);
    }

    [Fact]
    public void Unavailable_data_is_not_penalised()
    {
        var r = HealthScore.Compute(Report(new Finding(FindingSeverity.Info, "Température du processeur non disponible", "", "")));
        Assert.Equal(100, r.Score);
        Assert.Equal(1, r.NotEvaluated);
    }

    [Fact]
    public void Score_never_goes_below_zero()
    {
        var many = Enumerable.Range(0, 10).Select(i => new Finding(FindingSeverity.Critical, "x" + i, "", "")).ToArray();
        Assert.Equal(0, HealthScore.Compute(Report(many)).Score);
    }

    [Fact]
    public void Gpu_bound_and_cpu_bound_are_distinguished()
    {
        Assert.Contains(BottleneckDetector.Analyze(new(50, 99, 40, null, null, null)), f => f.Title.Contains("carte graphique"));
        Assert.Contains(BottleneckDetector.Analyze(new(96, 60, 40, null, null, null)), f => f.Title.Contains("processeur"));
    }

    [Fact]
    public void Missing_load_gives_no_verdict()
    {
        var r = BottleneckDetector.Analyze(new(null, 90, null, null, null, null));
        Assert.Single(r);
        Assert.Contains("non disponible", r[0].Title);
    }

    [Fact]
    public void Memory_and_thermal_findings()
    {
        var r = BottleneckDetector.Analyze(new(50, 50, 95, 97, 92, 88));
        Assert.Contains(r, f => f.Title.Contains("RAM"));
        Assert.Contains(r, f => f.Title.Contains("VRAM"));
        Assert.Contains(r, f => f.Title.Contains("Processeur très chaud"));
        Assert.Contains(r, f => f.Title.Contains("Carte graphique très chaude"));
    }

    [Fact]
    public void Accumulator_ignores_missing_values()
    {
        var a = new SensorAccumulator();
        a.Add(60, null, null, null); a.Add(80, null, 10, null); a.Add(null, null, null, null);
        Assert.Equal(70, a.AvgCpuTemp);
        Assert.Equal(80, a.MaxCpuTemp);
        Assert.Null(a.AvgGpuTemp);
        Assert.Equal(10, a.AvgCpuPower);
    }
}
