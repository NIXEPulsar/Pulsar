using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Pulsar.Core.Benchmarks;

namespace Pulsar.App.Services;

/// <summary>
/// Le benchmark graphique appelle Direct3D directement : une erreur du pilote peut y fermer le processus sans exception récupérable.
/// Chaque scène est donc exécutée dans un processus enfant ; si le pilote plante, seul l'enfant disparaît et PULSAR continue.
/// </summary>
public static class GpuWorker
{
    public sealed class Output
    {
        public string? Error { get; set; }
        public string? AdapterName { get; set; }
        public long VramBytes { get; set; }
        public GpuSceneResult? Result { get; set; }
    }

    // ---- côté enfant : « PULSAR.exe --gpu-worker <fichier> <indice de scène> [--allow-software] » ----
    public static int RunChild(string[] args)
    {
        var i = Array.IndexOf(args, "--gpu-worker");
        var file = args[i + 1];
        var idx = int.Parse(args[i + 2]);
        var allowSoft = Array.IndexOf(args, "--allow-software") >= 0;
        var o = new Output();
        try
        {
            using var gpu = new GpuBenchmark(allowSoft);
            o.Error = gpu.Open();
            if (o.Error is null)
            {
                o.AdapterName = gpu.Info?.Name; o.VramBytes = gpu.Info?.DedicatedVramBytes ?? 0;
                o.Result = gpu.RunScene(GpuScene.All[idx], CancellationToken.None, out var err);
                o.Error = err;
            }
        }
        catch (Exception ex) { o.Error = "Erreur du test graphique : " + ex.Message; }
        File.WriteAllText(file, JsonSerializer.Serialize(o));
        return 0;
    }

    // ---- côté application ----
    public static async Task<Output> RunSceneAsync(int sceneIndex, bool allowSoftware, CancellationToken ct)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "pulsar-gpu-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("--gpu-worker"); psi.ArgumentList.Add(tmp); psi.ArgumentList.Add(sceneIndex.ToString());
            if (allowSoftware) psi.ArgumentList.Add("--allow-software");
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("Processus de test graphique non démarré.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(120));
            try { await p.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                ct.ThrowIfCancellationRequested();
                return new Output { Error = "Le test graphique n'a pas répondu en 2 minutes : il a été arrêté." };
            }
            if (File.Exists(tmp))
            {
                var o = JsonSerializer.Deserialize<Output>(await File.ReadAllTextAsync(tmp, CancellationToken.None));
                if (o is not null) return o;
            }
            App.Log($"Test graphique : le processus enfant s'est arrêté brutalement (code 0x{p.ExitCode:X8}).");
            return new Output { Error = $"Le pilote graphique a planté pendant le test (code 0x{p.ExitCode:X8}). PULSAR n'est pas affecté ; ce test est ignoré." };
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or JsonException)
        {
            return new Output { Error = "Test graphique impossible : " + ex.Message };
        }
        finally { try { File.Delete(tmp); } catch (IOException) { } }
    }
}
