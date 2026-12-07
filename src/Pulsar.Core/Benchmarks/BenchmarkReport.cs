namespace Pulsar.Core.Benchmarks;

public sealed record BenchmarkOptions(bool Cpu, bool Gpu, bool Ram, bool Storage)
{
    public static readonly BenchmarkOptions All = new(true, true, true, true);
    public int StepCount => (Cpu ? 2 : 0) + (Gpu ? GpuScene.All.Count : 0) + (Ram ? 3 : 0) + (Storage ? 2 : 0);
}

/// <summary>Capteurs relevés pendant une étape (valeurs réellement lues ; null = indisponible).</summary>
public sealed record StepSensors(double? CpuTempMax, double? CpuTempAvg, double? GpuTempMax, double? GpuTempAvg,
    double? GpuLoadAvg, double? GpuClockAvgMHz, double? CpuClockAvgMHz, double? CpuLoadAvg, double? VramUsedMaxBytes, int Samples);

public sealed record StepReport(string Name, string Detail, StepSensors Sensors);

/// <summary>Mesures brutes d'un passage complet : toutes les valeurs absentes restent null (« N/D »), jamais estimées.</summary>
public sealed class BenchmarkReport
{
    public DateTimeOffset Date { get; init; } = DateTimeOffset.Now;
    public string Conditions { get; set; } = "";
    public double? CpuSingleMops, CpuMultiMops;
    public double? RamCopyGBps, RamReadGBps, RamWriteGBps, RamLatencyNs;
    public double? SeqReadMBps, SeqWriteMBps, RandReadIops, RandWriteIops, StorageLatencyUs;
    public string? GpuName; public long GpuVramBytes;
    public List<GpuSceneResult> GpuScenes { get; } = new();
    public List<StepReport> Steps { get; } = new();
    public List<string> Notes { get; } = new();
    public bool StorageCacheBypassed = true;

    public double? CpuPoints => Scoring.Cpu(CpuSingleMops, CpuMultiMops);
    public double? RamPoints => Scoring.Ram(RamCopyGBps, RamReadGBps, RamWriteGBps, RamLatencyNs);
    public double? StoragePoints => Scoring.Storage(SeqReadMBps, SeqWriteMBps, RandReadIops, RandWriteIops, StorageLatencyUs);
    public double? GpuPoints
    {
        get
        {
            var fps = new double?[GpuScene.All.Count];
            for (var i = 0; i < fps.Length; i++)
                fps[i] = GpuScenes.FirstOrDefault(r => r.Scene.Name == GpuScene.All[i].Name)?.MedianFps;
            return Scoring.Gpu(fps);
        }
    }
    public Scoring.TotalScore Total => Scoring.Total(CpuPoints, GpuPoints, RamPoints, StoragePoints);

    /// <summary>Plus haute / moyenne des températures vues pendant tout le test, ou null si aucun capteur n'a répondu.</summary>
    public double? MaxCpuTemp => Steps.Select(s => s.Sensors.CpuTempMax).Where(v => v.HasValue).DefaultIfEmpty().Max();
    public double? MaxGpuTemp => Steps.Select(s => s.Sensors.GpuTempMax).Where(v => v.HasValue).DefaultIfEmpty().Max();
}

/// <summary>Accumulateur de capteurs : moyenne et pic des valeurs réellement reçues.</summary>
public sealed class SensorAccumulatorBench
{
    private sealed class Acc { public double Sum, Max = double.MinValue; public int N; public void Add(double? v) { if (v is not { } x || !double.IsFinite(x)) return; Sum += x; N++; if (x > Max) Max = x; } public double? Avg => N == 0 ? null : Sum / N; public double? Peak => N == 0 ? null : Max; }
    private readonly Acc _ct = new(), _gt = new(), _gl = new(), _gc = new(), _cc = new(), _cl = new(), _vr = new();
    public int Samples { get; private set; }
    public void Add(double? cpuTemp, double? gpuTemp, double? gpuLoad, double? gpuClock, double? cpuClock, double? cpuLoad, double? vram)
    {
        Samples++; _ct.Add(cpuTemp); _gt.Add(gpuTemp); _gl.Add(gpuLoad); _gc.Add(gpuClock); _cc.Add(cpuClock); _cl.Add(cpuLoad); _vr.Add(vram);
    }
    public StepSensors ToResult() => new(_ct.Peak, _ct.Avg, _gt.Peak, _gt.Avg, _gl.Avg, _gc.Avg, _cc.Avg, _cl.Avg, _vr.Peak, Samples);
}
