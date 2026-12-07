namespace Pulsar.Core.Gaming;

public sealed record GameSessionRecord(
    Guid Id, DateTimeOffset StartedAt, string Game, string Process, double DurationSeconds,
    double AverageFps, double OnePercentLowFps, double AverageFrametimeMs, double MaxFrametimeMs, int Frames,
    double? AvgCpuTemp, double? MaxCpuTemp, double? AvgGpuTemp, double? MaxGpuTemp,
    double? AvgCpuPower, double? AvgGpuPower);

/// <summary>Cumule les mesures de capteurs pendant une session (moyenne et maximum), en ignorant les valeurs absentes.</summary>
public sealed class SensorAccumulator
{
    private sealed class Series
    {
        public double Sum, Max = double.MinValue; public int N;
        public void Add(double? v) { if (v is not { } x || !double.IsFinite(x)) return; Sum += x; N++; if (x > Max) Max = x; }
        public double? Avg => N == 0 ? null : Sum / N;
        public double? Peak => N == 0 ? null : Max;
    }

    private readonly Series _cpuT = new(), _gpuT = new(), _cpuP = new(), _gpuP = new();

    public void Add(double? cpuTemp, double? gpuTemp, double? cpuPower, double? gpuPower)
    {
        _cpuT.Add(cpuTemp); _gpuT.Add(gpuTemp); _cpuP.Add(cpuPower); _gpuP.Add(gpuPower);
    }

    public double? AvgCpuTemp => _cpuT.Avg;
    public double? MaxCpuTemp => _cpuT.Peak;
    public double? AvgGpuTemp => _gpuT.Avg;
    public double? MaxGpuTemp => _gpuT.Peak;
    public double? AvgCpuPower => _cpuP.Avg;
    public double? AvgGpuPower => _gpuP.Avg;
}
