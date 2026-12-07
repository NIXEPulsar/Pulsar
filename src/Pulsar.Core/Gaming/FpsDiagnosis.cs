namespace Pulsar.Core.Gaming;

/// <summary>Où en est la chaîne de mesure FPS. Les étapes sont strictement ordonnées : une étape n'est « validée » que si la précédente l'est.</summary>
public enum FpsStage
{
    /// <summary>Aucune mesure demandée.</summary>
    Idle,
    /// <summary>La capture est lancée, on attend des événements.</summary>
    Starting,
    /// <summary>La capture a échoué : voir <see cref="FpsDiagnosis.Reason"/>.</summary>
    Failed,
    /// <summary>Capture active mais le programme visé n'affiche aucune image.</summary>
    WaitingForFrames,
    /// <summary>Images reçues du programme visé, pas encore assez pour des statistiques.</summary>
    ReceivingFrames,
    /// <summary>FPS réellement mesurés.</summary>
    Measured,
}

/// <summary>Faits observés (jamais supposés) sur la chaîne de mesure à un instant donné.</summary>
public sealed record FpsDiagnosisInput(
    string Target,
    bool CaptureRequested,
    bool ElevationDeclined,
    bool HelperStarted,
    bool HelperExited,
    int? HelperExitCode,
    bool PresentMonAlive,
    string? PresentMonMessage,
    bool TargetRunning,
    long RawLines,
    long TargetFrames,
    long ValidFrames,
    double SecondsSinceStart,
    IReadOnlyList<(string App, int Frames)> Seen,
    string? MeasuredProgram = null);

/// <summary>Résultat lisible : quatre étapes (détecté, capture active, images reçues, FPS mesurés) et la cause précise d'un échec.</summary>
public sealed record FpsDiagnosis(
    FpsStage Stage, bool Detected, bool CaptureActive, bool FramesReceived, bool Measured,
    string Headline, string? Reason, string? Advice)
{
    public const double PatienceSeconds = 10;
    public const int MinFramesForStatistics = 30;

    public static FpsDiagnosis Idle { get; } =
        new(FpsStage.Idle, false, false, false, false, "Aucune mesure en cours.", null, null);

    public static FpsDiagnosis Classify(FpsDiagnosisInput i)
    {
        if (!i.CaptureRequested) return Idle with { Detected = i.TargetRunning };

        var seenText = i.Seen.Count == 0
            ? "aucun"
            : string.Join(", ", i.Seen.Take(6).Select(s => $"{s.App} ({s.Frames} images)"));

        if (i.ElevationDeclined)
            return Failed(i, "Autorisation administrateur refusée : la mesure FPS ne peut pas démarrer.",
                "Windows exige l'autorisation administrateur pour lire les événements d'affichage (ETW). Relancez la mesure et acceptez la demande.", false, false);

        if (i.HelperExited)
            return Failed(i, $"L'assistant de mesure s'est arrêté{(i.HelperExitCode is { } c ? $" (code {c})" : "")}.",
                i.PresentMonMessage ?? "Consultez le journal %LOCALAPPDATA%\\Pulsar\\fps\\last-diagnostic.txt.", false, false);

        if (!i.HelperStarted)
        {
            return i.SecondsSinceStart > PatienceSeconds
                ? Failed(i, "L'assistant élevé ne s'est pas lancé.",
                    "Aucun journal d'assistant après 10 s : la demande UAC est restée sans réponse ou l'exécutable est bloqué (antivirus, dossier protégé).", false, false)
                : new FpsDiagnosis(FpsStage.Starting, i.TargetRunning, false, false, false, "Démarrage de la capture…", null, null);
        }

        if (!i.PresentMonAlive)
            return Failed(i, "PresentMon s'est arrêté.", i.PresentMonMessage ?? "Aucun message d'erreur fourni par PresentMon.", true, false);

        // La capture tourne. Les images arrivent-elles ?
        if (i.RawLines == 0)
        {
            return i.SecondsSinceStart > PatienceSeconds
                ? Failed(i, "La capture est active mais aucun programme n'affiche d'images (même le bureau).",
                    "Session ETW sans événements : un autre outil de capture (MSI Afterburner/RTSS, Xbox Game Bar, NVIDIA App) peut occuper la session, ou le compte n'a pas le droit de lire les événements.", true, false)
                : new FpsDiagnosis(FpsStage.Starting, i.TargetRunning, true, false, false, "Capture active, en attente des premiers événements…", null, null);
        }

        if (i.TargetFrames == 0)
        {
            if (i.SecondsSinceStart <= PatienceSeconds)
                return new FpsDiagnosis(FpsStage.WaitingForFrames, i.TargetRunning, true, false, false,
                    $"Capture active. En attente d'images de {i.Target}…", null, null);

            if (!i.TargetRunning)
                return new FpsDiagnosis(FpsStage.WaitingForFrames, false, true, false, false,
                    $"{i.Target} n'est pas lancé.", $"Programmes qui affichent des images : {seenText}.", "Lancez le jeu, puis relancez la mesure.");

            return new FpsDiagnosis(FpsStage.WaitingForFrames, true, true, false, false,
                $"{i.Target} tourne mais n'affiche aucune image détectée.",
                $"Programmes qui affichent des images : {seenText}.",
                "Causes possibles : jeu encore sur l'écran de chargement, nom de processus différent (utilisez « Mesurer un autre programme »), ou mode d'affichage non suivi. Essayez le mode fenêtré sans bordure.");
        }

        if (i.ValidFrames < MinFramesForStatistics)
            return new FpsDiagnosis(FpsStage.ReceivingFrames, true, true, true, false,
                $"Images reçues de {i.MeasuredProgram ?? i.Target} ({i.ValidFrames}) : calcul des statistiques en attente.", null, null);

        var fallback = i.MeasuredProgram is not null && !i.MeasuredProgram.Equals(i.Target, StringComparison.OrdinalIgnoreCase);
        return new FpsDiagnosis(FpsStage.Measured, true, true, true, true,
            fallback ? $"FPS mesurés sur {i.MeasuredProgram} (et non {i.Target})." : $"FPS mesurés sur {i.Target}.",
            fallback ? $"{i.Target} n'affichait aucune image ; PULSAR a retenu le programme qui en affiche le plus. Vérifiez que c'est bien votre jeu." : null,
            null);
    }

    private static FpsDiagnosis Failed(FpsDiagnosisInput i, string headline, string reason, bool captureActive, bool frames) =>
        new(FpsStage.Failed, i.TargetRunning, captureActive, frames, false, headline, reason, null);
}

/// <summary>
/// Contrôles d'exactitude sur des frametimes mesurés face à une source d'images de cadence connue (banc d'essai).
/// Ne dit jamais qu'un test réussit sans données : sans images reçues, le verdict est « non concluant ».
/// </summary>
public static class FpsValidator
{
    public enum Verdict { Pass, Fail, Inconclusive }
    public sealed record Check(string Name, Verdict Verdict, string Detail);

    public static IReadOnlyList<Check> Validate(IReadOnlyList<double> frametimesMs, double targetFps, double durationSeconds)
    {
        var checks = new List<Check>();
        if (frametimesMs.Count < 30)
        {
            checks.Add(new Check("Images reçues", Verdict.Inconclusive,
                $"{frametimesMs.Count} image(s) reçue(s) : pas assez pour valider (minimum 30). Aucun FPS n'est affirmé."));
            return checks;
        }

        var stats = FrameStats.Compute(frametimesMs)!;
        var expectedFrames = targetFps * durationSeconds;
        var ratio = frametimesMs.Count / expectedFrames;
        checks.Add(new Check("Nombre d'images", ratio is > 0.85 and < 1.15 ? Verdict.Pass : Verdict.Fail,
            $"{frametimesMs.Count} images reçues pour ~{expectedFrames:0} attendues ({ratio:P0})."));

        var fpsError = Math.Abs(stats.AverageFps - targetFps) / targetFps;
        checks.Add(new Check("FPS moyen", fpsError < 0.08 ? Verdict.Pass : Verdict.Fail,
            $"{stats.AverageFps:0.0} FPS mesurés pour {targetFps:0} FPS produits (écart {fpsError:P1})."));

        // Recoupement indépendant : la somme des frametimes doit représenter la durée réelle.
        var sumSeconds = frametimesMs.Sum() / 1000.0;
        var sumError = Math.Abs(sumSeconds - durationSeconds) / durationSeconds;
        checks.Add(new Check("Somme des frametimes = durée", sumError < 0.15 ? Verdict.Pass : Verdict.Fail,
            $"{sumSeconds:0.0} s cumulées pour {durationSeconds:0.0} s écoulées (écart {sumError:P1})."));

        var expectedMs = 1000.0 / targetFps;
        var median = frametimesMs.OrderBy(f => f).ElementAt(frametimesMs.Count / 2);
        checks.Add(new Check("Frametime médian", Math.Abs(median - expectedMs) / expectedMs < 0.10 ? Verdict.Pass : Verdict.Fail,
            $"{median:0.00} ms mesurés pour {expectedMs:0.00} ms attendus."));

        checks.Add(new Check("Cohérence des statistiques",
            stats.OnePercentLowFps <= stats.AverageFps + 0.01 && stats.MinFps <= stats.OnePercentLowFps + 0.01 ? Verdict.Pass : Verdict.Fail,
            $"min {stats.MinFps:0.0} ≤ 1% low {stats.OnePercentLowFps:0.0} ≤ moyenne {stats.AverageFps:0.0} FPS."));
        return checks;
    }

    public static Verdict Overall(IReadOnlyList<Check> checks) =>
        checks.Any(c => c.Verdict == Verdict.Fail) ? Verdict.Fail
        : checks.Any(c => c.Verdict == Verdict.Inconclusive) ? Verdict.Inconclusive : Verdict.Pass;
}
