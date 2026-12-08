using System.IO;
using System.Windows;
using Pulsar.App.Services;
using Pulsar.Core.Settings;

namespace Pulsar.App;

public partial class App : Application
{
    public static SettingsService Settings { get; } = new(SettingsService.DefaultPath());

    public static string[] Args { get; private set; } = Array.Empty<string>();

    public static PulsarContext Context { get; private set; } = null!;

    public static string LogPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulsar", "pulsar.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        Args = e.Args;
        // Processus enfant du benchmark graphique : aucune interface, aucun capteur, aucune instance unique.
        if (Array.Exists(e.Args, a => a == "--gpu-worker"))
        {
            var code = 1;
            try { code = Services.GpuWorker.RunChild(e.Args); } catch (Exception ex) { Log("Test graphique (enfant) : " + ex.Message); }
            Environment.Exit(code);
        }

        // Une seule instance : deux PULSAR en parallèle se disputeraient le raccourci, l'overlay et les capteurs.
        if (!Array.Exists(Args, a => a == "--screenshots" || a == "--fps-selftest" || a == "--gpu-selftest") && !AcquireSingleInstance())
        {
            BringExistingToFront();
            Shutdown();
            return;
        }

        Settings.Load();
        Pulsar.Core.Localization.Loc.SetLanguage(LanguageFromArgs() ?? Settings.Current.Language);
        var culture = Pulsar.Core.Localization.Loc.Culture;
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
        System.Globalization.CultureInfo.CurrentCulture = culture;
        System.Globalization.CultureInfo.CurrentUICulture = culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(culture.IetfLanguageTag)));
        Context = new PulsarContext(Settings, Dispatcher);
        Context.Monitoring.Start();
        // Modes de vérification automatique (captures, auto-tests) : ils quittent seuls ; « --demo » les fait tourner en version Démo.
        var diagnostic = Array.Exists(Args, a => a is "--screenshots" or "--fps-selftest" or "--gpu-selftest");
        if (diagnostic && !Array.Exists(Args, a => a == "--demo")) { Context.License.EnableDiagnosticPremium(); Context.UpdateWatcher(); }
        if (!diagnostic) Context.StartLicenseChecks();

        // Aucune exception ne doit fermer l'application sans trace.
        DispatcherUnhandledException += (_, args) =>
        {
            Log("Exception non gérée (UI) : " + args.Exception);
            MessageBox.Show(Pulsar.Core.Localization.Loc.T("Une erreur inattendue est survenue. Détails dans :\n{0}").Replace("{0}", LogPath),
                "PULSAR", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log("Exception fatale : " + args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) => { Log("Tâche en échec : " + args.Exception); args.SetObserved(); };

        base.OnStartup(e); // crée MainWindow (StartupUri) : le contexte existe déjà

        // Banc d'essai FPS (intégration continue) : « --fps-selftest <fichier> ».
        var st = Array.IndexOf(Args, "--fps-selftest");
        if (st >= 0 && st + 1 < Args.Length)
            _ = Dispatcher.InvokeAsync(() => Services.FpsSelfTest.RunCliAsync(Context, Args[st + 1]));
        var gt = Array.IndexOf(Args, "--gpu-selftest");
        if (gt >= 0 && gt + 1 < Args.Length)
            _ = Dispatcher.InvokeAsync(() => Services.GpuSelfTest.RunCliAsync(Args[gt + 1]));
    }

    private static Mutex? _instance;

    private static bool AcquireSingleInstance()
    {
        // Après « Redémarrer maintenant », l'ancienne instance se ferme : on lui laisse quelques secondes.
        var wait = Array.Exists(Args, a => a == "--restarted") ? 8000 : 0;
        _instance = new Mutex(false, @"Local\Pulsar.SingleInstance");
        try { return _instance.WaitOne(wait); }
        catch (AbandonedMutexException) { return true; }
    }

    private static void BringExistingToFront()
    {
        var other = System.Diagnostics.Process.GetProcessesByName(System.Diagnostics.Process.GetCurrentProcess().ProcessName)
            .FirstOrDefault(p => p.Id != Environment.ProcessId && p.MainWindowHandle != IntPtr.Zero);
        if (other is not null) NativeMethods.ShowAndFocus(other.MainWindowHandle);
    }

    /// <summary>--lang en|fr : force la langue pour une exécution (vérifications automatiques), sans toucher aux réglages.</summary>
    private string? LanguageFromArgs()
    {
        var i = Array.IndexOf(Args, "--lang");
        return i >= 0 && i + 1 < Args.Length ? Args[i + 1] : null;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Filet de sécurité : si quoi que ce soit empêche le processus de se terminer, il est arrêté après 4 s
        // (un thread d'arrière-plan : il ne retarde jamais une fermeture normale).
        var watchdog = new Thread(() => { Thread.Sleep(4000); Environment.Exit(Environment.ExitCode); }) { IsBackground = true };
        watchdog.Start();
        Context?.Dispose(); // arrêt propre de la boucle de mesure et du pilote de capteurs
        base.OnExit(e);
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch (IOException) { /* le journal ne doit jamais faire planter l'app */ }
        catch (UnauthorizedAccessException) { }
    }
}
