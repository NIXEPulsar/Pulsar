using System.Globalization;
using Pulsar.Core.Analysis;
using Pulsar.Core.Models;
using Xunit;

namespace Pulsar.Core.Tests;

public sealed class AnalyzerTests
{
    private const long Gb = 1024L * 1024 * 1024;
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static PcProfile Profile(DiskInfo[]? disks = null, RamInfo? ram = null, GpuInfo[]? gpus = null) => new(
        new CpuInfo("cpu", "Intel", 8, 16, 4000), gpus ?? Array.Empty<GpuInfo>(),
        ram ?? new RamInfo(16 * Gb, 3200, 2, null),
        new MotherboardInfo(null, null, null, null), disks ?? Array.Empty<DiskInfo>(),
        new OsInfo("Windows 11", "10.0", "X64"), Array.Empty<DisplayInfo>(), Array.Empty<NetworkAdapterInfo>(), Now);

    private static SensorValue U(string unit) => SensorValue.Unavailable(unit);

    private static SensorSnapshot Snap(double? cpuTemp = null, double? used = null, double? avail = null) => new(Now,
        U("%"), new SensorValue(cpuTemp, "°C"), U("MHz"), U("W"), U("%"), U("°C"), U("MHz"), U("W"),
        new SensorValue(used, "B"), new SensorValue(avail, "B"), U("B"));

    [Fact]
    public void LowDisk_IsWarning_AndVeryLowIsCritical()
    {
        var disks = new[]
        {
            new DiskInfo("A", DiskKind.Ssd, 100 * Gb, 8 * Gb, null, null),
            new DiskInfo("B", DiskKind.Ssd, 100 * Gb, 3 * Gb, null, null),
            new DiskInfo("C", DiskKind.Ssd, 100 * Gb, 50 * Gb, null, null),
        };
        var r = PcAnalyzer.Analyze(Profile(disks), null, Now);
        Assert.Equal(FindingSeverity.Warning, r.Findings.Single(f => f.Title.Contains("sur A")).Severity);
        Assert.Equal(FindingSeverity.Critical, r.Findings.Single(f => f.Title.Contains("sur B")).Severity);
        Assert.False(r.Findings.Any(f => f.Title.Contains("sur C")));
    }

    [Fact]
    public void DiskHealth_Failing_IsCritical()
    {
        var disks = new[] { new DiskInfo("D", DiskKind.Hdd, 100 * Gb, 90 * Gb, null, "Santé Windows : Défaillant") };
        var r = PcAnalyzer.Analyze(Profile(disks), null, Now);
        Assert.Equal(FindingSeverity.Critical, Assert.Single(r.Findings).Severity);
    }

    [Fact]
    public void HighRam_IsWarning()
    {
        var r = PcAnalyzer.Analyze(Profile(), Snap(used: 15 * Gb, avail: 1 * Gb), Now);
        Assert.True(r.Findings.Any(f => f.Title.Contains("saturée")));
    }

    [Fact]
    public void UnavailableCpuTemp_IsInfoOnly_NeverInvented()
    {
        var r = PcAnalyzer.Analyze(Profile(), Snap(), Now);
        var f = r.Findings.Single(x => x.Title.Contains("non disponible"));
        Assert.Equal(FindingSeverity.Info, f.Severity);
        Assert.Equal(0, r.WarningCount);
    }

    [Fact]
    public void HotCpu_IsWarning()
    {
        var r = PcAnalyzer.Analyze(Profile(), Snap(cpuTemp: 95), Now);
        Assert.Equal(1, r.WarningCount);
    }

    [Fact]
    public void OldDriver_IsInfo_WithoutDownloadPromise()
    {
        var gpus = new[] { new GpuInfo("GPU", "NVIDIA", null, "1.0", new DateTime(2024, 1, 1)) };
        var f = PcAnalyzer.Analyze(Profile(gpus: gpus), null, Now).Findings.Single();
        Assert.Equal(FindingSeverity.Info, f.Severity);
        Assert.True(f.Recommendation.Contains("ne télécharge ni n'installe"));
    }

    [Fact]
    public void SingleRamModule_IsInfoWithoutPromisingGain()
    {
        var r = PcAnalyzer.Analyze(Profile(ram: new RamInfo(16 * Gb, 3200, 1, null)), null, Now);
        var f = r.Findings.Single(x => x.Title.Contains("Une seule barrette"));
        Assert.True(f.Recommendation.Contains("n'est pas garanti"));
    }

    [Fact]
    public void Report_AlwaysListsChecksPerformed()
    {
        var r = PcAnalyzer.Analyze(Profile(), null, Now);
        Assert.True(r.ChecksPerformed.Count >= 5);
    }

    [Fact]
    public void ByteFormat_UsesBinaryUnits_AndUnavailableText()
    {
        var c = CultureInfo.InvariantCulture;
        Assert.Equal("16.0 Go", ByteFormat.Format(16 * Gb, c));
        Assert.Equal("512 o", ByteFormat.Format(512, c));
        Assert.Equal("Non disponible", ByteFormat.Format(null, c));
    }
}

public sealed class AnalyzerGpuTests
{
    private static PcProfile P(params GpuInfo[] gpus) => new(
        new CpuInfo("cpu", "Intel", 8, 16, 4000), gpus, new RamInfo(16L * 1024 * 1024 * 1024, 3200, 2, null),
        new MotherboardInfo(null, null, null, null), Array.Empty<DiskInfo>(),
        new OsInfo("Windows 11", "10.0", "X64"), Array.Empty<DisplayInfo>(), Array.Empty<NetworkAdapterInfo>(),
        DateTimeOffset.Now);

    [Fact]
    public void MicrosoftOnlyGpu_ReportsGenericDriver_AndNoAgeAdvice()
    {
        var r = PcAnalyzer.Analyze(P(new GpuInfo("Microsoft Hyper-V Video", "Microsoft", null, "10.0", new DateTime(2006, 6, 21))), null);
        Assert.True(r.Findings.Any(f => f.Title.Contains("générique Microsoft")));
        Assert.False(r.Findings.Any(f => f.Title.Contains("ancien")));
    }
}
