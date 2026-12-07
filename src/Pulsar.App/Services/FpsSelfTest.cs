using System.Diagnostics;
using System.Globalization;
using Pulsar.Core.Gaming;

namespace Pulsar.App.Services;

public sealed record SelfTestResult(FpsValidator.Verdict Overall, IReadOnlyList<string> Lines);

/// <summary>
/// Banc d'essai de la chaîne FPS sans jeu. Une source d'images de cadence connue (PresentTestWindow) alimente PresentMon ;
/// on vérifie ensuite chaque étape : découverte des programmes, absence de mesure quand le programme visé n'existe pas
/// (contrôle négatif), puis exactitude du nombre d'images, du FPS moyen, du frametime et des statistiques.
/// Si l'environnement ne produit aucune image, le verdict est « non concluant » : jamais de FPS inventé.
/// </summary>
public static class FpsSelfTest
{
    private const double TargetFps = 60;

    public static async Task<SelfTestResult> RunAsync(FpsCaptureService fps, Action<string>? progress = null)
    {
        var lines = new List<string>();
        var checks = new List<FpsValidator.Check>();
        void Say(string m) { lines.Add(m); progress?.Invoke(m); App.Log("Banc d'essai FPS : " + m); }
        void Add(FpsValidator.Check c) { checks.Add(c); Say($"[{c.Verdict}] {c.Name} — {c.Detail}"); }
        SelfTestResult Done()
        {
            var overall = FpsValidator.Overall(checks);
            Say($"VERDICT : {overall}" + (overall == FpsValidator.Verdict.Inconclusive ? " (l'environnement n'a pas permis de conclure ; aucun FPS n'est affirmé)" : ""));
            return new SelfTestResult(overall, lines);
        }

        Say($"PULSAR {System.Reflection.Assembly.GetExecutingAssembly().GetName().Version} — Windows {Environment.OSVersion.Version} — administrateur : {FpsCaptureService.IsAdministrator()}");
        if (!PresentMonTool.TryPrepare(out var pm, out var err)) { Add(new("PresentMon disponible", FpsValidator.Verdict.Fail, err)); return Done(); }
        Add(new("PresentMon disponible", FpsValidator.Verdict.Pass, pm));

        using var source = PresentTestWindow.Launch(TargetFps, 30, out var launchError);
        if (source is null) { Add(new("Source d'images de test", FpsValidator.Verdict.Inconclusive, "Lancement impossible : " + launchError)); return Done(); }
        await Task.Delay(2500);
        if (source.HasExited)
        {
            var why = (await source.StandardError.ReadToEndAsync()).Trim();
            Add(new("Source d'images de test", FpsValidator.Verdict.Inconclusive,
                $"La source s'est arrêtée (code {source.ExitCode}) : {(why.Length == 0 ? "pas de détail" : why)}. Cet environnement ne peut pas créer de fenêtre/périphérique graphique."));
            return Done();
        }
        Add(new("Source d'images de test", FpsValidator.Verdict.Pass, $"{PresentTestWindow.ExeName} présente {TargetFps:0} images/s via DXGI (WARP)."));

        try
        {
            // ---- Contrôle négatif : un programme inexistant ne doit jamais produire de FPS.
            Say("Contrôle négatif : mesure d'un programme qui n'existe pas…");
            if (!await fps.StartAsync("PulsarNoSuchGame.exe"))
            {
                Add(new("Démarrage de la capture", FpsValidator.Verdict.Fail, fps.Diagnosis.Headline + " " + fps.Diagnosis.Reason));
                return Done();
            }
            await Task.Delay(7000);
            var control = fps.Diagnosis;
            var seen = fps.SeenPrograms;
            Say("Programmes vus : " + (seen.Count == 0 ? "aucun" : string.Join(", ", seen.Select(s => $"{s.App}={s.Frames}"))));
            fps.Stop();
            Add(new("Aucun FPS sans jeu", control.Measured ? FpsValidator.Verdict.Fail : FpsValidator.Verdict.Pass,
                control.Measured ? "Des FPS ont été « mesurés » pour un programme inexistant : bug grave." : $"Aucune mesure affirmée ({control.Headline})."));
            if (seen.Count == 0)
            {
                Add(new("PresentMon reçoit des événements d'image", FpsValidator.Verdict.Inconclusive,
                    "Aucun programme n'a affiché d'image pendant la capture : PresentMon ne reçoit rien dans cet environnement."));
                return Done();
            }
            Add(new("Découverte des programmes qui affichent des images",
                seen.Any(s => s.App.Equals(PresentTestWindow.ExeName, StringComparison.OrdinalIgnoreCase)) ? FpsValidator.Verdict.Pass : FpsValidator.Verdict.Fail,
                seen.Any(s => s.App.Equals(PresentTestWindow.ExeName, StringComparison.OrdinalIgnoreCase))
                    ? $"{PresentTestWindow.ExeName} figure bien dans la liste."
                    : $"{PresentTestWindow.ExeName} présente des images mais n'apparaît pas dans la liste."));

            // ---- Mesure réelle de la source connue.
            Say($"Mesure de {PresentTestWindow.ExeName} (cadence connue : {TargetFps:0} FPS)…");
            if (!await fps.StartAsync(PresentTestWindow.ExeName)) { Add(new("Démarrage de la capture", FpsValidator.Verdict.Fail, fps.Diagnosis.Headline)); return Done(); }
            var waited = Stopwatch.StartNew();
            while (waited.Elapsed < TimeSpan.FromSeconds(12) && fps.SessionFrames().Length == 0) await Task.Delay(300);
            var start = fps.SessionFrames().Length;
            var window = Stopwatch.StartNew();
            await Task.Delay(10000);
            var frames = fps.SessionFrames();
            var seconds = window.Elapsed.TotalSeconds;
            var diag = fps.Diagnosis;
            fps.Stop();

            Add(new("Chaîne complète : étapes validées",
                diag.Measured ? FpsValidator.Verdict.Pass : FpsValidator.Verdict.Fail,
                $"détecté={diag.Detected} capture={diag.CaptureActive} images={diag.FramesReceived} mesuré={diag.Measured} — {diag.Headline}"));
            var measured = frames.Skip(start).ToArray();
            foreach (var c in FpsValidator.Validate(measured, TargetFps, seconds)) Add(c);
            if (FrameStats.Compute(measured) is { } st)
                Say($"Statistiques : {st.AverageFps:0.0} FPS moy., min {st.MinFps:0.0}, 1% low {st.OnePercentLowFps:0.0}, frametime moy. {st.AverageFrametimeMs:0.00} ms, max {st.MaxFrametimeMs:0.00} ms ({st.FrameCount} images).");
        }
        finally
        {
            if (fps.IsRunning) fps.Stop();
            try { if (!source.HasExited) source.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        return Done();
    }

    /// <summary>Mode CI : « Pulsar.exe --fps-selftest &lt;fichier&gt; ». Écrit le rapport puis quitte (code 0 = non échec).</summary>
    public static async Task RunCliAsync(PulsarContext ctx, string outFile)
    {
        var result = await RunAsync(ctx.Fps, m => Console.WriteLine("FPSVAL " + m));
        try { File.WriteAllLines(outFile, result.Lines); } catch (IOException) { }
        Environment.ExitCode = result.Overall == FpsValidator.Verdict.Fail ? 1 : 0;
        System.Windows.Application.Current.Shutdown();
    }
}
