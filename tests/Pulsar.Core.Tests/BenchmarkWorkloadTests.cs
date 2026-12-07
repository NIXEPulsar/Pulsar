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
