using System.Text;
using Pulsar.Core.Benchmarks;

namespace Pulsar.App.Services;

/// <summary>
/// Mode <c>--selftest &lt;fichier&gt;</c> (utilisé par l'intégration continue) : exécute réellement les benchmarks courts et
/// l'aller-retour SQLite sur la machine, sans interface. Les valeurs écrites sont celles mesurées, jamais des constantes.
/// </summary>
public static class SelfTest
{
    public static int Run(string outputFile)
    {
        var sb = new StringBuilder();
        var ok = true;
        void Line(string s) => sb.AppendLine(s);
        try
        {
            Line($"CPU 1 thread : {Workloads.CpuMopsPerSecond(1, TimeSpan.FromMilliseconds(500)):0.0} Mops/s");
            Line($"CPU {Environment.ProcessorCount} threads : {Workloads.CpuMopsPerSecond(Environment.ProcessorCount, TimeSpan.FromMilliseconds(500)):0.0} Mops/s");
            Line($"RAM : {Workloads.RamCopyGBps(64, 3):0.0} Go/s");
            var st = Workloads.StorageSequential(Path.Combine(Path.GetTempPath(), "PulsarSelfTest"), 16);
            Line($"Stockage : écriture {st.WriteMBps:0} Mo/s, lecture {st.ReadMBps:0} Mo/s (cache contourné : {st.BypassedSystemCache})");

            var tool = PresentMonTool.TryPrepare(out var pmPath, out var pmError);
            Line("PresentMon : " + (tool ? $"extrait et vérifié (SHA-256) → {pmPath}" : "indisponible : " + pmError));
            ok &= tool;

            var db = Path.Combine(Path.GetTempPath(), "pulsar-selftest-" + Guid.NewGuid().ToString("N") + ".db");
            try
            {
                var store = new SqliteBenchmarkStore(db);
                var id = Guid.NewGuid();
                store.Add(new BenchmarkResult(id, DateTimeOffset.UtcNow.AddDays(-60), BenchmarkKind.Cpu, "ancien", 1, "u", "c", null));
                store.Add(new BenchmarkResult(Guid.NewGuid(), DateTimeOffset.UtcNow, BenchmarkKind.Ram, "récent", 2.5, "Go/s", "c", "après"));
                var purged = store.Purge(TimeSpan.FromDays(30), DateTimeOffset.UtcNow);
                var list = store.List();
                var good = purged == 1 && list.Count == 1 && list[0].Name == "récent" && list[0].Label == "après" && list[0].Score == 2.5;
                Line($"SQLite : purge={purged}, restant={list.Count}, relecture={(good ? "OK" : "ÉCHEC")}");
                ok &= good;
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { File.Delete(db); } catch (IOException) { }
            }
        }
        catch (Exception ex)
        {
            Line("ERREUR : " + ex);
            ok = false;
        }
        File.WriteAllText(outputFile, sb.ToString());
        return ok ? 0 : 1;
    }
}
