using Pulsar.Core.Benchmarks;
using Xunit;

namespace Pulsar.Core.Tests;

public class BenchmarkWorkloadTests
{
    [Fact]
    public void Cpu_score_is_positive_and_scales_with_duration_not_threads_count_error()
    {
        var one = Workloads.CpuMopsPerSecond(1, TimeSpan.FromMilliseconds(300));
        Assert.True(one > 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => Workloads.CpuMopsPerSecond(0, TimeSpan.FromMilliseconds(10)));
    }

    [Fact]
    public void Cpu_run_can_be_cancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => Workloads.CpuMopsPerSecond(1, TimeSpan.FromSeconds(5), cts.Token));
    }

    [Fact]
    public void Ram_bandwidth_is_positive()
    {
        Assert.True(Workloads.RamCopyGBps(16, 3) > 0);
    }

    [Fact]
    public void Storage_test_measures_and_cleans_up_its_temp_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pulsar-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = Workloads.StorageSequential(dir, 8);
            Assert.True(r.WriteMBps > 0);
            Assert.True(r.ReadMBps > 0);
            Assert.Equal(0, Directory.GetFiles(dir).Length);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void InMemory_store_purges_by_retention()
    {
        var s = new InMemoryBenchmarkStore();
        var now = DateTimeOffset.UtcNow;
        s.Add(new BenchmarkResult(Guid.NewGuid(), now.AddDays(-40), BenchmarkKind.Cpu, "a", 1, "x", "c", null));
        s.Add(new BenchmarkResult(Guid.NewGuid(), now.AddDays(-1), BenchmarkKind.Cpu, "b", 1, "x", "c", null));
        Assert.Equal(1, s.Purge(TimeSpan.FromDays(30), now));
        Assert.Equal(1, s.List().Count);
    }
}

public class ScoringTests
{
    [Fact]
    public void ReferenceMeasurement_GivesReferencePoints()
    {
        Assert.Equal(5000, Scoring.Cpu(Scoring.CpuSingleRef, Scoring.CpuMultiRef));
        Assert.Equal(5000, Scoring.Ram(Scoring.RamCopyRef, Scoring.RamReadRef, Scoring.RamWriteRef, Scoring.RamLatencyRefNs));
        Assert.Equal(5000, Scoring.Gpu(new double?[] { 120, 60, 30 }));
    }

    [Fact]
    public void LatencyLowerIsBetter_AndMissingMetricsIgnored()
    {
        Assert.True(Scoring.Ram(null, null, null, 40) > Scoring.Ram(null, null, null, 80));
        Assert.Equal(10000, Scoring.Cpu(400, null)); // une seule mesure : poids renormalisés
        Assert.Null(Scoring.Cpu(null, null));
        Assert.Null(Scoring.Gpu(new double?[] { null, null, null }));
        Assert.Equal(0, Scoring.Cpu(-5, double.NaN)); // valeur invalide : 0 point, jamais d'exception
    }

    [Fact]
    public void Total_IsWeightedAndFlagsPartial()
    {
        var full = Scoring.Total(5000, 5000, 5000, 5000);
        Assert.Equal(5000, full.Points); Assert.False(full.Partial);
        var partial = Scoring.Total(6000, null, 4000, null);
        Assert.True(partial.Partial);
        Assert.Equal(Math.Round((6000 * 0.30 + 4000 * 0.15) / 0.45), partial.Points);
        Assert.Null(Scoring.Total(null, null, null, null).Points);
    }

    [Fact]
    public void Ratio_IsCapped() => Assert.Equal(50000, Scoring.Cpu(1e9, 1e12));

    [Fact]
    public void ExtraWorkloads_ProduceFiniteValues()
    {
        Assert.InRange(Workloads.RamLatencyNs(16, 2), 0.1, 100000);
        var (r, w) = Workloads.RamReadWriteGBps(32, 3);
        Assert.True(r > 0 && w > 0);
        var dir = Path.Combine(Path.GetTempPath(), "pulsar-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var s = Workloads.StorageRandom4K(dir, 16, TimeSpan.FromMilliseconds(300));
            Assert.True(s.ReadIops > 0 && s.WriteIops > 0 && s.ReadLatencyUs > 0);
            Assert.Empty(Directory.GetFiles(dir)); // fichier temporaire supprimé
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void GpuScenes_AreOrderedByLoad()
    {
        var a = GpuScene.All;
        Assert.Equal(3, a.Count);
        Assert.True(a[0].Width * a[0].Height * a[0].Iterations < a[1].Width * a[1].Height * a[1].Iterations);
        Assert.True(a[1].Width * a[1].Height * a[1].Iterations < a[2].Width * a[2].Height * a[2].Iterations);
    }
}

public class BenchmarkReportTests
{
    [Fact]
    public void EmptyReport_HasNoScoresAndNoTemps()
    {
        var r = new BenchmarkReport();
        Assert.Null(r.CpuPoints); Assert.Null(r.GpuPoints); Assert.Null(r.RamPoints); Assert.Null(r.StoragePoints);
        Assert.Null(r.Total.Points); Assert.Null(r.MaxCpuTemp);
    }

    [Fact]
    public void Report_UsesOnlyMeasuredScenes_AndSensorPeaks()
    {
        var r = new BenchmarkReport { CpuSingleMops = 200, CpuMultiMops = 1600 };
        var scene = GpuScene.All[2];
        r.GpuScenes.Add(new GpuSceneResult(scene, 100, 30, 30, 25, 33, 40, new[] { 33.0 }));
        Assert.Equal(5000, r.GpuPoints);
        var acc = new SensorAccumulatorBench();
        acc.Add(60, null, null, null, null, null, null); acc.Add(70, null, null, null, null, null, null);
        r.Steps.Add(new StepReport("x", "", acc.ToResult()));
        Assert.Equal(70, r.MaxCpuTemp); Assert.Null(r.MaxGpuTemp);
        Assert.True(r.Total.Partial);
        Assert.Equal(5, new BenchmarkOptions(true, true, false, false).StepCount);
    }
}
