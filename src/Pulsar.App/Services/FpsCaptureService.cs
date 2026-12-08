using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Pulsar.Core.Gaming;

namespace Pulsar.App.Services;

public sealed record FpsReading(FrameStatistics? Live, FrameStatistics? Session, double? LastFrameMs);

/// <summary>
/// Mesure des FPS d'un seul processus avec PresentMon (événements Windows ETW : rien n'est injecté dans le jeu,
/// aucune interaction avec l'anti-triche). ETW exige les droits administrateur : PULSAR relance sa propre exécutable
/// en mode « assistant » (UAC) uniquement pour cette mesure ; l'assistant ne lance que PresentMon vérifié, sur un
/// nom de processus validé, et s'arrête à la demande, ou si PULSAR se ferme.
/// </summary>
public sealed class FpsCaptureService : IDisposable
{
    public const string HelperArgument = "--fps-helper";
    private const int MaxSessionFrames = 1_000_000;
    private static readonly Regex SafeProcessName = new(@"^[A-Za-z0-9_\-\. ]{1,100}\.exe$", RegexOptions.Compiled);

    private readonly Dispatcher _dispatcher;
    private readonly object _gate = new();
    private Process? _helper;
    private EventWaitHandle? _stop;
    private Timer? _timer;
    private LineTail? _tail;
    private string? _csv;
    private PresentMonCsvParser _parser = new();
    private FrameWindow _window = new(5000);
    private readonly List<double> _session = new();
    private double? _last;
    private DateTime _startedUtc;
    private bool _gotFrames;
    private bool _declined;
    private FpsDiagnosis _diagnosis = FpsDiagnosis.Idle;
    private IReadOnlyList<(string App, int Frames)> _seen = Array.Empty<(string, int)>();
    private DateTime _lastProcessCheck = DateTime.MinValue;
    private bool _targetRunning;
    private FpsStage _loggedStage = FpsStage.Idle;

    public FpsCaptureService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public bool IsRunning { get; private set; }
    public string? TargetProcess { get; private set; }
    public string Status { get; private set; } = "Mesure FPS arrêtée.";

    /// <summary>Déclenché sur le thread de l'interface environ deux fois par seconde pendant une mesure.</summary>
    public event Action<FpsReading>? Updated;
    public event Action<string>? StatusChanged;
    /// <summary>Déclenché à la fin d'une mesure (arrêt demandé, jeu fermé ou assistant arrêté), avant l'effacement de l'état.</summary>
    public event Action? Stopped;
    public event Action? Started;
    public event Action<FpsDiagnosis>? DiagnosisChanged;

    /// <summary>Dernier diagnostic de la chaîne (conservé après un échec pour pouvoir l'afficher).</summary>
    public FpsDiagnosis Diagnosis => _diagnosis;
    /// <summary>Programmes qui ont affiché des images pendant la dernière capture (diagnostic), du plus actif au moins actif.</summary>
    public IReadOnlyList<(string App, int Frames)> SeenPrograms => _seen;
    /// <summary>Copie des frametimes (ms) de la session en cours.</summary>
    public double[] SessionFrames() { lock (_gate) return _session.ToArray(); }
    public static string DiagnosticFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulsar", "fps", "last-diagnostic.txt");

    public static bool IsAdministrator()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool IsValidProcessName(string name) => SafeProcessName.IsMatch(name);

    /// <summary>Autorisation de mesurer (fonction Premium). Par défaut toujours vraie : seul le contexte de l'application la restreint.</summary>
    public Func<bool> Allowed { get; set; } = () => true;

    public async Task<bool> StartAsync(string processExeName)
    {
        if (!Allowed())
        {
            Fail("La mesure FPS est une fonction PULSAR Premium.", "Activez votre licence dans « Boutique et licence ».", "Mesure FPS refusée : fonction Premium.");
            return false;
        }
        if (IsRunning) Stop();
        _declined = false;
        _seen = Array.Empty<(string, int)>();
        _loggedStage = FpsStage.Idle;
        TargetProcess = processExeName;
        Publish(new FpsDiagnosis(FpsStage.Starting, false, false, false, false, "Démarrage de la capture…", null, null));
        if (!IsValidProcessName(processExeName)) { Fail("Nom de processus invalide.", "Seuls les noms d'exécutables simples (lettres, chiffres, point, tiret) sont acceptés.", "Nom de processus invalide : mesure refusée."); return false; }
        if (!PresentMonTool.TryPrepare(out _, out var err)) { Fail("PresentMon est inutilisable.", err, err); return false; }
        var exe = Environment.ProcessPath;
        if (exe is null) { Fail("Chemin de l'application introuvable.", "Environment.ProcessPath est vide.", "Chemin de l'application introuvable."); return false; }
        App.Log($"FPS : démarrage de la capture sur {processExeName} (administrateur déjà actif : {IsAdministrator()}).");

        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulsar", "fps");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.EnumerateFiles(dir, "capture-*"))
        {
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        _csv = Path.Combine(dir, $"capture-{Guid.NewGuid():N}.csv");
        var eventName = @"Local\PulsarFpsStop-" + Guid.NewGuid().ToString("N");
        _stop = new EventWaitHandle(false, EventResetMode.ManualReset, eventName);

        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            if (!IsAdministrator()) psi.Verb = "runas";
            psi.ArgumentList.Add(HelperArgument);
            psi.ArgumentList.Add(processExeName);
            psi.ArgumentList.Add(_csv);
            psi.ArgumentList.Add(eventName);
            psi.ArgumentList.Add(Environment.ProcessId.ToString());
            SetStatus("Autorisation administrateur demandée (nécessaire pour mesurer les FPS)…");
            _helper = Process.Start(psi);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            CleanUp();
            _declined = true;
            App.Log("FPS : élévation refusée par l'utilisateur (UAC).");
            Publish(FpsDiagnosis.Classify(MakeInput(captureRequested: true)));
            SetStatus("Élévation refusée : la mesure FPS n'a pas été lancée.");
            return false;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            App.Log("Démarrage assistant FPS : " + ex.Message);
            CleanUp();
            Fail("Impossible de lancer l'assistant de mesure.", ex.Message, "Impossible de lancer la mesure FPS : " + ex.Message);
            return false;
        }

        _parser = new PresentMonCsvParser();
        _window = new FrameWindow(5000);
        _session.Clear();
        _last = null;
        _gotFrames = false;
        _startedUtc = DateTime.UtcNow;
        _tail = new LineTail(_csv);
        TargetProcess = processExeName;
        IsRunning = true;
        SetStatus($"Mesure en cours sur {processExeName}… en attente d'images.");
        _timer = new Timer(_ => Poll(), null, 500, 500);
        await Task.CompletedTask;
        Started?.Invoke();
        return true;
    }

    private void Poll()
    {
        try
        {
            FpsReading reading;
            FpsDiagnosis diagnosis;
            string? status = null;
            lock (_gate)
            {
                if (!IsRunning || _tail is null) return;
                foreach (var line in _tail.ReadNewLines())
                {
                    if (!_parser.TryParse(line, out var ft)) continue;
                    _gotFrames = true;
                    _last = ft;
                    _window.Add(ft);
                    if (_session.Count < MaxSessionFrames) _session.Add(ft);
                }
                if (!_gotFrames && DateTime.UtcNow - _startedUtc > TimeSpan.FromSeconds(15))
                    status = $"Aucune image reçue de {TargetProcess} : le jeu est peut-être en plein écran exclusif, fermé, ou ne présente pas d'images. Détail : {DiagnosticTail()}";
                else if (_gotFrames)
                {
                    var actual = ActualProgram();
                    status = actual is not null && !actual.Equals(TargetProcess, StringComparison.OrdinalIgnoreCase)
                        ? Pulsar.Core.Localization.Loc.F("Mesure en cours sur {0} ({1} ne présente pas d'images : repli automatique).", actual, TargetProcess)
                        : $"Mesure en cours sur {TargetProcess}.";
                }
                reading = new FpsReading(_window.Stats(), _gotFrames ? FrameStats.Compute(_session) : null, _last);
                if (_helper is { HasExited: true }) { status = "L'assistant de mesure s'est arrêté : " + DiagnosticTail(); }
                diagnosis = FpsDiagnosis.Classify(MakeInput(captureRequested: true));
                if (diagnosis.Stage is FpsStage.Failed or FpsStage.WaitingForFrames && diagnosis.Reason is not null)
                    status = string.Join(" ", new[] { diagnosis.Headline, diagnosis.Reason, diagnosis.Advice }.Where(x => x is not null));
            }
            _ = _dispatcher.BeginInvoke(new Action(() =>
            {
                if (status is not null) SetStatus(status);
                Publish(diagnosis);
                Updated?.Invoke(reading);
                if (_helper is { HasExited: true } && IsRunning) Stop(keepStatus: true);
            }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            App.Log("Lecture des FPS : " + ex.Message);
        }
    }

    /// <summary>Statistiques de toute la session de mesure (utile pour un rapport de fin de partie).</summary>
    public FrameStatistics? SessionStats() { lock (_gate) return FrameStats.Compute(_session); }

    public void Stop(bool keepStatus = false)
    {
        lock (_gate)
        {
            if (!IsRunning && _helper is null) return;
            IsRunning = false;
        }
        try { _stop?.Set(); } catch (ObjectDisposedException) { }
        CleanUp();
        Stopped?.Invoke();
        if (!keepStatus)
        {
            SetStatus("Mesure FPS arrêtée.");
            Publish(FpsDiagnosis.Idle);
        }
    }

    private void CleanUp()
    {
        _timer?.Dispose(); _timer = null;
        WriteDiagnosticFile();
        try { _helper?.Dispose(); } catch (InvalidOperationException) { }
        _helper = null;
        _stop?.Dispose(); _stop = null;
        IsRunning = false;
    }

    private void SetStatus(string s) { Status = s; StatusChanged?.Invoke(s); }

    public void Dispose() => Stop();

    // ---------------- Mode « assistant » (processus élevé, sans interface) ----------------

    /// <summary>args : processus, fichier CSV, nom de l'événement d'arrêt, PID de PULSAR.</summary>
    public static int RunHelper(IReadOnlyList<string> args)
    {
        if (args.Count != 4 || !IsValidProcessName(args[0]) || !int.TryParse(args[3], out var parentPid)) return 3;
        var csv = args[1];
        void Note(string m) { try { File.AppendAllText(csv + ".log", m + Environment.NewLine); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
        var expectedDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulsar", "fps");
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(csv)), expectedDir, StringComparison.OrdinalIgnoreCase))
        {
            App.Log("Assistant FPS : dossier de capture inattendu (" + csv + ")");
            return 3;
        }
        if (!args[2].StartsWith(@"Local\PulsarFpsStop-", StringComparison.Ordinal)) return 3;
        if (!PresentMonTool.TryPrepare(out var pm, out var err)) { App.Log("Assistant FPS : " + err); Note(err); return 3; }
        EtwSessions.StopStale(Note); // sessions laissées ouvertes par un arrêt forcé précédent (cause de l'erreur 1450)

        try
        {
            using var stop = EventWaitHandle.OpenExisting(args[2]);
            var psi = new ProcessStartInfo(pm)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(csv)!,
            };
            // Tous les programmes sont observés (sortie standard, rien n'est écrit sur le disque pour les autres) :
            // seul le programme retenu est copié dans le CSV lu par PULSAR.
            // Mode « présentations » : les images sont rapportées dès l'appel à Present, sans attendre leur affichage à l'écran ni
            // le suivi GPU/entrées. Vérifié en CI : en mode complet, PresentMon retient les images tant qu'aucun écran ne les affiche ;
            // dans ce mode elles arrivent à la cadence réelle (colonne MsBetweenPresents).
            foreach (var a in new[] { "--output_stdout", "--no_track_display", "--no_track_gpu", "--no_track_input", "--stop_existing_session",
                                      "--session_name", EtwSessions.SessionName, "--no_console_stats" })
                psi.ArgumentList.Add(a);
            var diag = csv + ".log";
            using var log = new StreamWriter(diag, false) { AutoFlush = true };
            log.WriteLine("PresentMon " + string.Join(' ', psi.ArgumentList) + " ; cible " + args[0]);
            using var child = Process.Start(psi);
            if (child is null) { log.WriteLine("Lancement impossible."); return 3; }

            var selector = new PresentSourceSelector(args[0]);
            var parser = new PresentMonCsvParser();
            using var output = new StreamWriter(csv, false) { AutoFlush = true };
            string? header = null;
            long lines = 0, copied = 0;
            var started = DateTime.UtcNow;
            var announced = false;
            var gate = new object();
            child.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null) return;
                lock (gate)
                {
                    lines++;
                    if (lines <= 2) lock (log) log.WriteLine("stdout: " + e.Data);
                    if (header is null)
                    {
                        parser.TryParse(e.Data, out double _h, out string? _a);
                        if (parser.HasHeader) { header = e.Data; output.WriteLine(header); }
                        return;
                    }
                    if (!parser.TryParse(e.Data, out double _ft, out string? app)) return;
                    if (selector.Accept(app)) { output.WriteLine(e.Data); copied++; }
                    if (!announced && selector.Chosen is not null)
                    {
                        announced = true;
                        lock (log) log.WriteLine(selector.IsFallback ? "Mesure sur " + selector.Chosen : "Programme demandé détecté : " + selector.Chosen);
                    }
                }
            };
            child.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (log) log.WriteLine("ERR " + e.Data); };
            child.BeginOutputReadLine();
            child.BeginErrorReadLine();
            var seenFile = csv + ".seen";
            var lastSeen = DateTime.MinValue;
            lock (log) log.WriteLine($"PresentMon lancé (pid {child.Id}) à {DateTime.Now:HH:mm:ss.fff}");

            Process? parent = null;
            try { parent = Process.GetProcessById(parentPid); } catch (ArgumentException) { }
            while (!child.HasExited)
            {
                if (stop.WaitOne(500)) break;
                if (parent is null || parent.HasExited) break; // PULSAR fermé : on ne laisse rien tourner
                lock (gate)
                {
                    if (!announced && DateTime.UtcNow - started > TimeSpan.FromSeconds(8) && selector.TryFallback() is { } alt)
                    {
                        announced = true;
                        lock (log) log.WriteLine($"{args[0]} ne présente aucune image : repli sur {alt}");
                    }
                    if (DateTime.UtcNow - lastSeen > TimeSpan.FromSeconds(2))
                    {
                        lastSeen = DateTime.UtcNow;
                        var text = $"lignes={lines} copiées={copied} mesuré={selector.Chosen ?? "-"} repli={selector.IsFallback} pm={(child.HasExited ? "exit:" + child.ExitCode : "alive")}\n" +
                                   string.Join("\n", selector.Top(6).Select(t => $"{t.App}={t.Frames}"));
                        try { File.WriteAllText(seenFile, text); } catch (IOException) { }
                    }
                }
            }
            if (!child.HasExited)
            {
                try { child.Kill(); child.WaitForExit(3000); } catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
            }
            else
            {
                lock (log) log.WriteLine("PresentMon s'est arrêté de lui-même, code " + child.ExitCode);
                try { File.WriteAllText(seenFile, $"lignes={lines} copiées={copied} mesuré={selector.Chosen ?? "-"} repli={selector.IsFallback} pm=exit:{child.ExitCode}\n" +
                                                  string.Join("\n", selector.Top(6).Select(t => $"{t.App}={t.Frames}"))); }
                catch (IOException) { }
            }
            EtwSessions.StopStale(Note);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or WaitHandleCannotBeOpenedException or Win32Exception or InvalidOperationException)
        {
            App.Log("Assistant FPS : " + ex.Message);
            Note("Assistant : " + ex.Message);
            return 3;
        }
    }

    private void Fail(string headline, string reason, string status)
    {
        App.Log($"FPS : ÉCHEC — {headline} {reason}");
        Publish(new FpsDiagnosis(FpsStage.Failed, false, false, false, false, headline, reason, null));
        SetStatus(status);
    }

    /// <summary>Publie un diagnostic ; journalise chaque changement d'étape (jamais en boucle).</summary>
    private void Publish(FpsDiagnosis d)
    {
        var changed = d.Stage != _loggedStage;
        _diagnosis = d;
        if (changed)
        {
            _loggedStage = d.Stage;
            App.Log($"FPS : étape {d.Stage} — {d.Headline}{(d.Reason is null ? "" : " | " + d.Reason)} " +
                    $"[détecté={d.Detected} capture={d.CaptureActive} images={d.FramesReceived} mesuré={d.Measured}]");
            if (d.Stage is FpsStage.Failed or FpsStage.Measured) WriteDiagnosticFile();
        }
        DiagnosisChanged?.Invoke(d);
    }

    private sealed record SeenInfo(long Lines, long Copied, string? Measured, string? PresentMon, IReadOnlyList<(string App, int Frames)> Top);

    private SeenInfo? ReadSeen()
    {
        try
        {
            if (_csv is null || !File.Exists(_csv + ".seen")) return null;
            using var fs = new FileStream(_csv + ".seen", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            var lines = sr.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (lines.Length == 0) return null;
            string Field(string key)
            {
                var i = lines[0].IndexOf(key + "=", StringComparison.Ordinal);
                return i < 0 ? "" : lines[0][(i + key.Length + 1)..].Split(' ')[0];
            }
            _ = long.TryParse(Field("lignes"), out var n);
            _ = long.TryParse(Field("copiées"), out var c);
            var measured = Field("mesuré");
            var top = new List<(string, int)>();
            foreach (var l in lines.Skip(1))
            {
                var eq = l.LastIndexOf('=');
                if (eq > 0 && int.TryParse(l[(eq + 1)..], out var f)) top.Add((l[..eq], f));
            }
            return new SeenInfo(n, c, measured is "" or "-" ? null : measured, Field("pm"), top);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private string? HelperError()
    {
        try
        {
            if (_csv is null || !File.Exists(_csv + ".log")) return null;
            using var fs = new FileStream(_csv + ".log", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            var lines = sr.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            // L'erreur réelle de PresentMon (« ERR … ») prime sur la ligne générique « s'est arrêté ».
            var err = lines.LastOrDefault(l => l.StartsWith("ERR ", StringComparison.Ordinal))
                      ?? lines.LastOrDefault(l => l.Contains("Lancement impossible") || l.Contains("s'est arrêté") || l.StartsWith("Assistant", StringComparison.Ordinal));
            if (err is not null && err.Contains("error code 1450"))
                return "Windows a refusé de démarrer la session de suivi des images (erreur 1450 : trop de sessions de suivi ouvertes). PULSAR a nettoyé les siennes : relancez la mesure. Si l'erreur revient, redémarrez Windows.";
            if (err is not null && err.Contains("access denied", StringComparison.OrdinalIgnoreCase))
                return "Accès refusé au suivi des images : acceptez la demande d'autorisation Windows, ou ajoutez votre compte au groupe « Performance Log Users ».";
            return err;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private FpsDiagnosisInput MakeInput(bool captureRequested)
    {
        var seen = ReadSeen();
        if (seen is not null) _seen = seen.Top;
        var target = TargetProcess ?? "";
        if (DateTime.UtcNow - _lastProcessCheck > TimeSpan.FromSeconds(2) && target.Length > 4)
        {
            _lastProcessCheck = DateTime.UtcNow;
            try
            {
                var procs = Process.GetProcessesByName(target[..^4]);
                _targetRunning = procs.Length > 0;
                foreach (var p in procs) p.Dispose();
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        }
        var helperLog = _csv is not null && File.Exists(_csv + ".log");
        var exited = false; int? code = null;
        try { if (_helper is { HasExited: true }) { exited = true; code = _helper.ExitCode; } }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        var pmState = seen?.PresentMon ?? "";
        var pmAlive = !pmState.StartsWith("exit", StringComparison.Ordinal);
        return new FpsDiagnosisInput(target, captureRequested, _declined, helperLog, exited, code, pmAlive,
            pmAlive ? null : (HelperError() ?? "PresentMon : " + pmState),
            _targetRunning, seen?.Lines ?? 0, seen?.Copied ?? 0, _session.Count,
            (DateTime.UtcNow - _startedUtc).TotalSeconds, _seen, seen?.Measured);
    }

    /// <summary>Écrit le diagnostic complet (étapes, causes, programmes vus, journal de l'assistant) : à joindre à un rapport de problème.</summary>
    public void WriteDiagnosticFile()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DiagnosticFile)!);
            var sb = new System.Text.StringBuilder();
            var d = _diagnosis;
            sb.AppendLine($"PULSAR — diagnostic FPS ({DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz})");
            sb.AppendLine($"Programme visé : {TargetProcess ?? "-"}");
            sb.AppendLine($"Étape : {d.Stage}");
            sb.AppendLine($"  1. Jeu détecté        : {(d.Detected ? "oui" : "non")}");
            sb.AppendLine($"  2. Capture active     : {(d.CaptureActive ? "oui" : "non")}");
            sb.AppendLine($"  3. Images reçues      : {(d.FramesReceived ? "oui" : "non")}");
            sb.AppendLine($"  4. FPS mesurés        : {(d.Measured ? "oui" : "non")}");
            sb.AppendLine($"Résumé : {d.Headline}");
            if (d.Reason is not null) sb.AppendLine($"Cause : {d.Reason}");
            if (d.Advice is not null) sb.AppendLine($"Conseil : {d.Advice}");
            sb.AppendLine($"Images valides en session : {_session.Count}");
            sb.AppendLine("Programmes qui affichent des images (images vues) : " +
                          (_seen.Count == 0 ? "aucun" : string.Join(", ", _seen.Select(s => $"{s.App}={s.Frames}"))));
            if (_csv is not null && File.Exists(_csv + ".log"))
            {
                sb.AppendLine("--- journal de l'assistant ---");
                using var fs = new FileStream(_csv + ".log", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs);
                sb.AppendLine(sr.ReadToEnd().TrimEnd());
            }
            File.WriteAllText(DiagnosticFile, sb.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Écriture du diagnostic FPS : " + ex.Message); }
    }

    /// <summary>Programme réellement mesuré, d'après le fichier de suivi de l'assistant (null si inconnu).</summary>
    private string? ActualProgram()
    {
        try
        {
            if (_csv is null || !File.Exists(_csv + ".seen")) return null;
            using var fs = new FileStream(_csv + ".seen", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            var first = sr.ReadLine() ?? "";
            var i = first.IndexOf("mesuré=", StringComparison.Ordinal);
            if (i < 0) return null;
            var v = first[(i + 7)..].Split(' ')[0];
            return v == "-" ? null : v;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Dernières lignes du journal de l'assistant (arguments, messages de PresentMon), pour expliquer un échec.</summary>
    private string DiagnosticTail()
    {
        try
        {
            if (_csv is null || !File.Exists(_csv + ".log")) return "aucun journal de l'assistant (il ne s'est probablement pas lancé).";
            using var fs = new FileStream(_csv + ".log", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            var lines = sr.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var tail = string.Join(" | ", lines.TakeLast(4));
            if (File.Exists(_csv + ".seen"))
            {
                using var f2 = new FileStream(_csv + ".seen", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r2 = new StreamReader(f2);
                tail += " || Programmes qui présentent des images : " + string.Join(", ", r2.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            return tail;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "journal illisible."; }
    }
}
