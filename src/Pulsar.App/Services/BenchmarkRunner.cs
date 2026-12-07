using Pulsar.Core.Benchmarks;
using Pulsar.Core.Models;

namespace Pulsar.App.Services;

public sealed record BenchmarkProgress(int Step, int Total, string Name, string Info, double Fraction);

/// <summary>
/// Passage de benchmark complet : CPU (1 thread, tous threads), GPU (3 scènes), mémoire (copie, lecture/écriture, latence),
/// stockage (séquentiel, 4 Ko aléatoire, latence). Les capteurs réels sont relevés toutes les 500 ms pendant chaque étape.
/// Rien n'est estimé : une étape impossible laisse sa valeur à null et ajoute une note précise.
/// </summary>
public sealed class BenchmarkRunner
{
    private const int RamMb = 256, StorageMb = 256, RandomFileMb = 128;
    private static readonly TimeSpan CpuDuration = TimeSpan.FromSeconds(4);

    private readonly Func<SensorSnapshot?> _sensors;
    public BenchmarkRunner(Func<SensorSnapshot?> sensors) => _sensors = sensors;

    public async Task<BenchmarkReport> RunAsync(BenchmarkOptions o, string conditions, IProgress<BenchmarkProgress> progress, CancellationToken ct,
        bool allowSoftwareGpu = false, IReadOnlyList<GpuScene>? scenes = null)
    {
        var report = new BenchmarkReport { Conditions = conditions };
        var total = o.StepCount;
        var step = 0;

        async Task Step(string name, string info, Func<Task<string>> work)
        {
            step++;
            progress.Report(new BenchmarkProgress(step, total, name, info, (step - 1) / (double)total));
            var acc = new SensorAccumulatorBench();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var sampler = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    if (_sensors() is { } s)
                        acc.Add(s.CpuTemperature.Value, s.GpuTemperature.Value, s.GpuLoad.Value, s.GpuFrequency.Value, s.CpuFrequency.Value, s.CpuLoad.Value, s.VramUsedBytes.Value);
                    try { await Task.Delay(500, stop.Token); } catch (OperationCanceledException) { break; }
                }
            });
            string detail;
            try { detail = await work(); }
            finally { stop.Cancel(); await sampler; }
            report.Steps.Add(new StepReport(name, detail, acc.ToResult()));
            progress.Report(new BenchmarkProgress(step, total, name, detail, step / (double)total));
        }

        if (o.Cpu)
        {
            await Step("CPU – 1 thread", "Boucle entiers + virgule flottante, 1 cœur", async () =>
            {
                report.CpuSingleMops = await Task.Run(() => Math.Round(Workloads.CpuMopsPerSecond(1, CpuDuration, ct), 2), ct);
                return $"{report.CpuSingleMops:0.#} Mops/s";
            });
            await Step($"CPU – {Environment.ProcessorCount} threads", "Même charge sur tous les threads", async () =>
            {
                report.CpuMultiMops = await Task.Run(() => Math.Round(Workloads.CpuMopsPerSecond(Environment.ProcessorCount, CpuDuration, ct), 2), ct);
                return $"{report.CpuMultiMops:0.#} Mops/s";
            });
        }

        if (o.Gpu)
        {
            string? error = null;
            foreach (var scene in scenes ?? GpuScene.All)
            {
                await Step(scene.Name, $"{scene.Width}×{scene.Height}, {scene.Iterations} itérations par pixel (compute shader Direct3D 11)", async () =>
                {
                    if (error is not null) { report.Notes.Add(scene.Name + " : " + error); return "N/D : " + error; }
                    var idx = GpuScene.All.ToList().FindIndex(s => s.Name == scene.Name);
                    // Scène hors catalogue (tests) : exécutée ici ; sinon dans un processus isolé (voir GpuWorker).
                    if (idx < 0) { report.Notes.Add(scene.Name + " : scène inconnue"); return "N/D : scène inconnue"; }
                    var o = await GpuWorker.RunSceneAsync(idx, allowSoftwareGpu, ct);
                    if (o.AdapterName is not null) { report.GpuName = o.AdapterName; report.GpuVramBytes = o.VramBytes; }
                    var res = o.Result;
                    var sceneError = o.Error;
                    if (res is null) { error = sceneError; report.Notes.Add(scene.Name + " : " + sceneError); return "N/D : " + sceneError; }
                    report.GpuScenes.Add(res);
                    return $"{res.MedianFps:0.#} FPS (médiane) · 1 % low {res.Low1PercentFps:0.#} · {res.AvgFrameMs:0.##} ms/image";
                });
            }
        }

        if (o.Ram)
        {
            await Step("Mémoire – copie", $"{RamMb} Mo, médiane de 7 passes", async () =>
            {
                report.RamCopyGBps = await Task.Run(() => Math.Round(Workloads.RamCopyGBps(RamMb, 7, ct), 2), ct);
                return $"{report.RamCopyGBps:0.##} Go/s";
            });
            await Step("Mémoire – lecture / écriture", $"{RamMb} Mo", async () =>
            {
                var (r, w) = await Task.Run(() => Workloads.RamReadWriteGBps(RamMb, 7, ct), ct);
                report.RamReadGBps = Math.Round(r, 2); report.RamWriteGBps = Math.Round(w, 2);
                return $"lecture {r:0.##} Go/s · écriture {w:0.##} Go/s";
            });
            await Step("Mémoire – latence", "Chaînage de pointeurs, 128 Mo", async () =>
            {
                report.RamLatencyNs = await Task.Run(() => Math.Round(Workloads.RamLatencyNs(128, 5, ct), 1), ct);
                return $"{report.RamLatencyNs:0.#} ns";
            });
        }

        if (o.Storage)
        {
            var dir = Path.Combine(Path.GetTempPath(), "PulsarBench");
            var free = 0L;
            try { free = new DriveInfo(Path.GetPathRoot(dir)!).AvailableFreeSpace; } catch (Exception ex) when (ex is IOException or ArgumentException) { }
            var enough = free >= 1024L * 1024 * 1024;
            if (!enough) report.Notes.Add("Stockage ignoré : moins de 1 Go libre sur le disque des fichiers temporaires.");

            await Step("Stockage – séquentiel", $"{StorageMb} Mo, cache système contourné", async () =>
            {
                if (!enough) return "N/D : moins de 1 Go libre";
                var sp = await Task.Run(() => Workloads.StorageSequential(dir, StorageMb, ct), ct);
                report.SeqWriteMBps = Math.Round(sp.WriteMBps, 1); report.SeqReadMBps = Math.Round(sp.ReadMBps, 1);
                report.StorageCacheBypassed &= sp.BypassedSystemCache;
                return $"écriture {sp.WriteMBps:0} Mo/s · lecture {sp.ReadMBps:0} Mo/s";
            });
            await Step("Stockage – 4 Ko aléatoire", $"Fichier temporaire de {RandomFileMb} Mo, profondeur 1", async () =>
            {
                if (!enough) return "N/D : moins de 1 Go libre";
                var rnd = await Task.Run(() => Workloads.StorageRandom4K(dir, RandomFileMb, TimeSpan.FromSeconds(3), ct), ct);
                report.RandReadIops = Math.Round(rnd.ReadIops); report.RandWriteIops = Math.Round(rnd.WriteIops);
                report.StorageLatencyUs = Math.Round((rnd.ReadLatencyUs + rnd.WriteLatencyUs) / 2, 1);
                report.StorageCacheBypassed &= rnd.BypassedSystemCache;
                return $"lecture {rnd.ReadIops:0} IOPS ({rnd.ReadLatencyUs:0} µs) · écriture {rnd.WriteIops:0} IOPS ({rnd.WriteLatencyUs:0} µs)";
            });
            if (!report.StorageCacheBypassed) report.Notes.Add("Le cache système n'a pas pu être contourné : les scores de stockage peuvent être surévalués.");
        }

        progress.Report(new BenchmarkProgress(total, total, "Terminé", "", 1.0));
        return report;
    }
}
