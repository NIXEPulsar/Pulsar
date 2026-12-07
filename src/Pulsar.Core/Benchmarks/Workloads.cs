using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Pulsar.Core.Benchmarks;

public interface IBenchmarkStore
{
    void Add(BenchmarkResult result);
    IReadOnlyList<BenchmarkResult> List();
    void Delete(Guid id);
    /// <summary>Supprime les résultats plus anciens que la durée de conservation ; retourne le nombre supprimé.</summary>
    int Purge(TimeSpan retention, DateTimeOffset now);
    void Clear();
}

public sealed class InMemoryBenchmarkStore : IBenchmarkStore
{
    private readonly List<BenchmarkResult> _items = new();
    public void Add(BenchmarkResult result) => _items.Add(result);
    public IReadOnlyList<BenchmarkResult> List() => _items.OrderByDescending(r => r.Timestamp).ToList();
    public void Delete(Guid id) => _items.RemoveAll(r => r.Id == id);
    public int Purge(TimeSpan retention, DateTimeOffset now) => _items.RemoveAll(r => now - r.Timestamp > retention);
    public void Clear() => _items.Clear();
}

/// <summary>
/// Charges de travail réelles, mesurées au chronomètre. Les scores sont des débits (plus haut = mieux) :
/// ils ne sont comparables qu'entre eux, sur la même machine et dans les mêmes conditions.
/// </summary>
public static class Workloads
{
    private static long _sink;

    /// <summary>Millions d'itérations (entiers + virgule flottante) par seconde, sur <paramref name="threads"/> threads.</summary>
    public static double CpuMopsPerSecond(int threads, TimeSpan duration, CancellationToken ct = default)
    {
        if (threads < 1) throw new ArgumentOutOfRangeException(nameof(threads));
        Spin(TimeSpan.FromMilliseconds(Math.Min(300, duration.TotalMilliseconds / 4)), ct); // échauffement (JIT, fréquence)

        var total = 0L;
        var sw = Stopwatch.StartNew();
        var tasks = Enumerable.Range(0, threads).Select(i => Task.Factory.StartNew(
            () => Interlocked.Add(ref total, Spin(duration, ct)), TaskCreationOptions.LongRunning)).ToArray();
        Task.WaitAll(tasks);
        sw.Stop();
        ct.ThrowIfCancellationRequested();
        return total / sw.Elapsed.TotalSeconds / 1e6;
    }

    private static long Spin(TimeSpan duration, CancellationToken ct)
    {
        const int Batch = 50_000;
        ulong x = 88172645463325252UL;
        double f = 1.0;
        long ops = 0;
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < duration && !ct.IsCancellationRequested)
        {
            for (var i = 0; i < Batch; i++)
            {
                x ^= x << 13; x ^= x >> 7; x ^= x << 17;
                f = f * 1.0000001 + (x & 0xFF) * 1e-9;
            }
            ops += Batch;
        }
        Interlocked.Add(ref _sink, (long)(x ^ (ulong)f)); // empêche l'élimination du calcul
        return ops;
    }

    /// <summary>Débit de copie mémoire en Go/s (médiane de plusieurs passes sur deux tampons bien plus grands que les caches).</summary>
    public static double RamCopyGBps(int megabytes, int passes = 7, CancellationToken ct = default)
    {
        if (megabytes < 1) throw new ArgumentOutOfRangeException(nameof(megabytes));
        var size = megabytes * 1024L * 1024L;
        var src = new byte[size];
        var dst = new byte[size];
        Random.Shared.NextBytes(src);
        src.AsSpan().CopyTo(dst); // première passe : pages réellement allouées

        var times = new List<double>();
        for (var p = 0; p < passes; p++)
        {
            ct.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();
            src.AsSpan().CopyTo(dst);
            sw.Stop();
            times.Add(sw.Elapsed.TotalSeconds);
        }
        times.Sort();
        var median = times[times.Count / 2];
        GC.KeepAlive(dst);
        return size / 1e9 / median;
    }

    public sealed record StorageSpeed(double WriteMBps, double ReadMBps, bool BypassedSystemCache);

    /// <summary>
    /// Écriture puis lecture séquentielles d'un fichier temporaire créé par PULSAR (et supprimé ensuite).
    /// Sous Windows, le cache système est contourné (FILE_FLAG_NO_BUFFERING + WRITE_THROUGH) pour mesurer le disque
    /// et non la mémoire ; ailleurs, le résultat peut être faussé par le cache et <c>BypassedSystemCache</c> vaut false.
    /// </summary>
    public static unsafe StorageSpeed StorageSequential(string directory, int megabytes, CancellationToken ct = default)
    {
        const int Block = 4 * 1024 * 1024;
        if (megabytes < 8) throw new ArgumentOutOfRangeException(nameof(megabytes));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "pulsar-bench-" + Guid.NewGuid().ToString("N") + ".tmp");
        var noCache = OperatingSystem.IsWindows();
        var options = FileOptions.WriteThrough | (noCache ? (FileOptions)0x20000000 : FileOptions.None);
        var blocks = megabytes * 1024 * 1024 / Block;
        if (blocks < 2) blocks = 2;

        var ptr = NativeMemory.AlignedAlloc((nuint)Block, 4096); // tampon aligné : exigé par NO_BUFFERING
        try
        {
            var buffer = new Span<byte>(ptr, Block);
            Random.Shared.NextBytes(buffer);

            double write, read;
            using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, options))
            {
                var sw = Stopwatch.StartNew();
                for (var i = 0; i < blocks; i++) { ct.ThrowIfCancellationRequested(); fs.Write(buffer); }
                fs.Flush(true);
                sw.Stop();
                write = blocks * (double)Block / 1e6 / sw.Elapsed.TotalSeconds;
            }
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 1, options))
            {
                var sw = Stopwatch.StartNew();
                long got = 0;
                int n;
                while ((n = fs.Read(buffer)) > 0) { ct.ThrowIfCancellationRequested(); got += n; }
                sw.Stop();
                read = got / 1e6 / sw.Elapsed.TotalSeconds;
            }
            return new StorageSpeed(write, read, noCache);
        }
        finally
        {
            NativeMemory.AlignedFree(ptr);
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
