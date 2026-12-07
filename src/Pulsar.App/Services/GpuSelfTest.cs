using Pulsar.Core.Benchmarks;

namespace Pulsar.App.Services;

/// <summary>
/// Banc d'essai du benchmark graphique (intégration continue, adaptateur logiciel WARP autorisé) : prouve que les appels Direct3D 11
/// fonctionnent et que le temps mesuré suit la charge réelle (une scène 8 fois plus lourde doit durer nettement plus longtemps).
/// </summary>
public static class GpuSelfTest
{
    public static (bool Ok, List<string> Lines) Run()
    {
        var lines = new List<string>();
        using var gpu = new GpuBenchmark(allowSoftware: true);
        var err = gpu.Open();
        if (err is not null) { lines.Add("ECHEC ouverture : " + err); return (false, lines); }
        lines.Add($"Adaptateur : {gpu.Info!.Name} (logiciel : {gpu.Info.IsSoftware}, niveau {gpu.Info.FeatureLevel})");

        var small = new GpuScene("CI petite", 320, 180, 60, 2);
        var big = new GpuScene("CI grande", 640, 360, 120, 3);
        var a = gpu.RunScene(small, CancellationToken.None, out var ea);
        var b = gpu.RunScene(big, CancellationToken.None, out var eb);
        if (a is null || b is null) { lines.Add($"ECHEC scène : {ea} / {eb}"); return (false, lines); }
        lines.Add($"Petite : {a.Frames} images, médiane {a.FrameMs.OrderBy(x => x).ElementAt(a.Frames / 2):0.###} ms, {a.MedianFps:0.#} FPS");
        lines.Add($"Grande : {b.Frames} images, médiane {b.FrameMs.OrderBy(x => x).ElementAt(b.Frames / 2):0.###} ms, {b.MedianFps:0.#} FPS");
        var ratio = a.MedianFps / b.MedianFps; // charge ×8 attendue
        lines.Add($"Rapport des durées (grande/petite) : {ratio:0.##} (attendu entre 2 et 30 pour une charge ×8)");
        var ok = a.Frames >= 5 && b.Frames >= 5 && double.IsFinite(ratio) && ratio is > 2 and < 30;
        lines.Add(ok ? "VERDICT : Pass" : "VERDICT : Fail");
        return (ok, lines);
    }

    public static async Task RunCliAsync(string outFile)
    {
        var (ok, lines) = await Task.Run(Run);
        foreach (var l in lines) Console.WriteLine("GPUVAL " + l);
        try { File.WriteAllLines(outFile, lines); } catch (IOException) { }
        Environment.ExitCode = ok ? 0 : 1;
        System.Windows.Application.Current.Shutdown();
    }
}
