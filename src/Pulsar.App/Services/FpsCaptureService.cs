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

    public static bool IsAdministrator()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool IsValidProcessName(string name) => SafeProcessName.IsMatch(name);

    public async Task<bool> StartAsync(string processExeName)
    {
        if (IsRunning) Stop();
        if (!IsValidProcessName(processExeName)) { SetStatus("Nom de processus invalide : mesure refusée."); return false; }
        if (!PresentMonTool.TryPrepare(out _, out var err)) { SetStatus(err); return false; }
        var exe = Environment.ProcessPath;
        if (exe is null) { SetStatus("Chemin de l'application introuvable."); return false; }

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
            SetStatus("Élévation refusée : la mesure FPS n'a pas été lancée.");
            return false;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            App.Log("Démarrage assistant FPS : " + ex.Message);
            CleanUp();
            SetStatus("Impossible de lancer la mesure FPS : " + ex.Message);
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
            }
            _ = _dispatcher.BeginInvoke(new Action(() =>
            {
                if (status is not null) SetStatus(status);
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
        if (!keepStatus) SetStatus("Mesure FPS arrêtée.");
    }

    private void CleanUp()
    {
        _timer?.Dispose(); _timer = null;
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
            foreach (var a in new[] { "--output_stdout", "--stop_existing_session",
                                      "--session_name", "PulsarFps" + Environment.ProcessId, "--no_console_stats" })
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
                        var text = $"lignes={lines} copiées={copied} mesuré={selector.Chosen ?? "-"} repli={selector.IsFallback}\n" +
                                   string.Join("\n", selector.Top(6).Select(t => $"{t.App}={t.Frames}"));
                        try { File.WriteAllText(seenFile, text); } catch (IOException) { }
                    }
                }
            }
            if (!child.HasExited)
            {
                try { child.Kill(); child.WaitForExit(3000); } catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
            }
            else lock (log) log.WriteLine("PresentMon s'est arrêté de lui-même, code " + child.ExitCode);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or WaitHandleCannotBeOpenedException or Win32Exception or InvalidOperationException)
        {
            App.Log("Assistant FPS : " + ex.Message);
            Note("Assistant : " + ex.Message);
            return 3;
        }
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
