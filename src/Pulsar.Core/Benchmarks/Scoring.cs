namespace Pulsar.Core.Benchmarks;

/// <summary>
/// Système de points PULSAR v1 (transparent et documenté, voir docs/BENCHMARK.md).
/// Chaque composant : points = 5000 × somme pondérée des rapports « mesure / référence » (les mesures manquantes sont
/// ignorées et les poids renormalisés). Les références sont une ÉCHELLE ARBITRAIRE choisie par PULSAR : elles ne
/// représentent pas un PC « moyen » et ne servent qu'à comparer ce PC à lui-même, dans les mêmes conditions.
/// Aucune valeur n'est jamais inventée : sans mesure, le score est N/D.
/// </summary>
public static class Scoring
{
    public const double PointsAtReference = 5000;
    public const double MaxRatio = 10; // plafonne un rapport aberrant

    // Références (échelle PULSAR v1).
    public const double CpuSingleRef = 200;      // Mops/s, 1 thread
    public const double CpuMultiRef = 1600;      // Mops/s, tous threads
    public const double RamCopyRef = 20;         // Go/s
    public const double RamReadRef = 20, RamWriteRef = 20; // Go/s
    public const double RamLatencyRefNs = 80;    // ns (plus bas = mieux)
    public const double SeqReadRef = 2000, SeqWriteRef = 1500; // Mo/s
    public const double RandReadRef = 12000, RandWriteRef = 10000; // IOPS 4 Ko, profondeur 1
    public const double StorageLatencyRefUs = 100; // µs (plus bas = mieux)
    public static readonly double[] GpuSceneRefFps = { 120, 60, 30 };     // léger, intermédiaire, intensif
    public static readonly double[] GpuSceneWeights = { 0.2, 0.3, 0.5 };

    public const double WCpu = 0.30, WGpu = 0.35, WRam = 0.15, WStorage = 0.20;

    private static double Ratio(double value, double reference, bool lowerIsBetter = false)
    {
        if (!double.IsFinite(value) || value <= 0 || reference <= 0) return 0;
        var r = lowerIsBetter ? reference / value : value / reference;
        return Math.Min(r, MaxRatio);
    }

    /// <summary>Somme pondérée des critères mesurés ; null si aucun critère n'a été mesuré.</summary>
    private static double? Weighted(params (double? Value, double Reference, double Weight, bool LowerIsBetter)[] items)
    {
        double sum = 0, w = 0;
        foreach (var (v, r, wt, low) in items)
        {
            if (v is not { } x) continue;
            sum += wt * Ratio(x, r, low); w += wt;
        }
        return w == 0 ? null : Math.Round(PointsAtReference * sum / w);
    }

    public static double? Cpu(double? singleMops, double? multiMops) =>
        Weighted((singleMops, CpuSingleRef, 0.35, false), (multiMops, CpuMultiRef, 0.65, false));

    public static double? Ram(double? copyGBps, double? readGBps, double? writeGBps, double? latencyNs) =>
        Weighted((copyGBps, RamCopyRef, 0.25, false), (readGBps, RamReadRef, 0.25, false), (writeGBps, RamWriteRef, 0.25, false),
                 (latencyNs, RamLatencyRefNs, 0.25, true));

    public static double? Storage(double? seqRead, double? seqWrite, double? randRead, double? randWrite, double? latencyUs) =>
        Weighted((seqRead, SeqReadRef, 0.20, false), (seqWrite, SeqWriteRef, 0.20, false),
                 (randRead, RandReadRef, 0.25, false), (randWrite, RandWriteRef, 0.20, false),
                 (latencyUs, StorageLatencyRefUs, 0.15, true));

    /// <summary>Scènes GPU dans l'ordre léger / intermédiaire / intensif ; les scènes non mesurées sont ignorées.</summary>
    public static double? Gpu(double?[] sceneFps)
    {
        var items = new List<(double?, double, double, bool)>();
        for (var i = 0; i < GpuSceneRefFps.Length; i++)
            items.Add((i < sceneFps.Length ? sceneFps[i] : null, GpuSceneRefFps[i], GpuSceneWeights[i], false));
        return Weighted(items.ToArray());
    }

    public sealed record TotalScore(double? Points, bool Partial, string Formula);

    /// <summary>Score total : moyenne pondérée des composants mesurés ; « partiel » si un composant manque.</summary>
    public static TotalScore Total(double? cpu, double? gpu, double? ram, double? storage)
    {
        double sum = 0, w = 0; var missing = 0;
        void Add(double? v, double wt) { if (v is { } x) { sum += x * wt; w += wt; } else missing++; }
        Add(cpu, WCpu); Add(gpu, WGpu); Add(ram, WRam); Add(storage, WStorage);
        var formula = $"TOTAL = {WCpu:0.00}×CPU + {WGpu:0.00}×GPU + {WRam:0.00}×RAM + {WStorage:0.00}×STOCKAGE (composants mesurés seulement, poids renormalisés)";
        return w == 0 ? new TotalScore(null, true, formula) : new TotalScore(Math.Round(sum / w), missing > 0, formula);
    }
}

/// <summary>Une scène du benchmark graphique : charge de calcul reproductible (compute shader), définie par sa taille et son nombre d'itérations.</summary>
public sealed record GpuScene(string Name, int Width, int Height, int Iterations, double TargetSeconds)
{
    public static readonly IReadOnlyList<GpuScene> All = new[]
    {
        new GpuScene("Test graphique léger", 1280, 720, 150, 5),
        new GpuScene("Test graphique intermédiaire", 1920, 1080, 400, 6),
        new GpuScene("Test graphique intensif", 2560, 1440, 900, 8),
    };

    public long BufferBytes => (long)Width * Height * 4;
}

public sealed record GpuSceneResult(GpuScene Scene, int Frames, double AvgFps, double MedianFps, double Low1PercentFps, double AvgFrameMs, double MaxFrameMs, IReadOnlyList<double> FrameMs);
