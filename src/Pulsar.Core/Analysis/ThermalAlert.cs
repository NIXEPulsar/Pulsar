namespace Pulsar.Core.Analysis;

/// <summary>État d'alerte de température affiché dans l'overlay.</summary>
public sealed record ThermalState(bool CpuHot, double? CpuCelsius, bool GpuHot, double? GpuCelsius)
{
    public bool Any => CpuHot || GpuHot;
}

/// <summary>
/// Alerte de surchauffe pendant le jeu. Seuils prudents, en dessous des limites où les processeurs (environ 95 à 100 °C) et
/// les cartes graphiques (environ 83 à 90 °C) baissent leur fréquence pour se protéger. Pour éviter le clignotement :
/// l'alerte s'allume après plusieurs mesures chaudes d'affilée et ne s'éteint qu'une fois redescendue nettement sous le seuil.
/// Une température absente (capteur illisible) ne déclenche jamais d'alerte.
/// </summary>
public sealed class ThermalAlertTracker
{
    public const double CpuLimit = PcAnalyzer.CpuTempWarningC, GpuLimit = PcAnalyzer.GpuTempWarningC, Hysteresis = 5;
    public const int ReadingsToConfirm = 5;

    private int _cpuCount, _gpuCount;
    private bool _cpuOn, _gpuOn;

    public ThermalState Update(double? cpu, double? gpu)
    {
        _cpuOn = Step(cpu, CpuLimit, ref _cpuCount, _cpuOn);
        _gpuOn = Step(gpu, GpuLimit, ref _gpuCount, _gpuOn);
        return new ThermalState(_cpuOn, cpu, _gpuOn, gpu);
    }

    public void Reset() { _cpuCount = _gpuCount = 0; _cpuOn = _gpuOn = false; }

    private static bool Step(double? t, double limit, ref int count, bool on)
    {
        if (t is not { } v || !double.IsFinite(v)) { count = 0; return false; }
        if (on) return v >= limit - Hysteresis;
        count = v >= limit ? count + 1 : 0;
        return count >= ReadingsToConfirm;
    }
}
