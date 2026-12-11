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

    /// <summary>Compte PULSAR connecté (ou non : la version sans compte reste possible).</summary>
    public static AccountSessionService Account { get; private set; } = null!;

    /// <summary>Icône de la zone de notification (null en mode diagnostic).</summary>
    public static TrayService? Tray { get; private set; }

    /// <summary>Vrai dès que l'arrêt a commencé (« Quitter complètement », fin de session Windows, redémarrage) : la fenêtre ne se range alors plus dans la zone de notification.</summary>
    public static bool IsQuitting { get; private set; }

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
        if (_instance is not null) StartShowSignalListener();
        // Fermeture de session ou arrêt de Windows : rien ne doit retenir la fermeture.
        SessionEnding += (_, _) => IsQuitting = true;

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
        if (!diagnostic) { Context.StartLicenseChecks(); Context.StartUpdateChecks(); Context.StartScheduledCheckups(); }

        // Connexion au lancement (sauf démarrage silencieux avec Windows et modes de diagnostic). Une session déjà ouverte passe sans rien afficher ;
        // sans internet elle reste valable. « Continuer sans compte » garde la version démo utilisable hors ligne.
        Account = new AccountSessionService(Context.License.Config);
        if (!diagnostic && !Array.Exists(Args, a => a == "--background"))
        {
            // Pendant l'écran de connexion, sa fermeture ne doit pas arrêter l'application (la fenêtre principale n'existe pas encore).
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SessionState state;
            try { state = Task.Run(() => Account.RestoreAsync()).GetAwaiter().GetResult(); }
            catch (Exception ex) { Log("Session du compte : " + ex.Message); state = SessionState.NeedLogin; }
            if (state == SessionState.NeedLogin && new Views.LoginWindow(Account, Context.License.Config.SiteUrl).ShowDialog() != true)
            {
                Shutdown();
                return;
            }
        }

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

        base.OnStartup(e);
        // Reprend d'éventuelles applications restées en pause après un arrêt brutal de PULSAR.
        try { Services.BackgroundTransferService.ResumeAll(); } catch (Exception ex) { Log("Reprise des applications : " + ex.Message); }

        // La fenêtre est créée ici (et non par StartupUri) pour pouvoir démarrer sans l'afficher : lancement avec Windows = zone de notification seule.
        if (!diagnostic)
        {
            try { Tray = new TrayService(Context, ShowMainWindow, Quit); }
            catch (Exception ex) { Log("Zone de notification indisponible : " + ex); Tray = null; }
        }
        var window = new MainWindow();
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        if (Tray is not null && Array.Exists(Args, a => a == "--background")) Log("Démarrage en arrière-plan (zone de notification).");
        else window.Show();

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

    private const string ShowSignalName = @"Local\Pulsar.ShowMainWindow";
    private static EventWaitHandle? _showSignal;

    /// <summary>Écoute les demandes « ouvre-toi » d'une seconde instance (la fenêtre rangée dans la zone de notification est invisible : Windows ne permet pas de la retrouver autrement).</summary>
    private void StartShowSignalListener()
    {
        try
        {
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
            _showSignal = signal;
            new Thread(() =>
            {
                try
                {
                    while (!IsQuitting)
                    {
                        signal.WaitOne();
                        if (IsQuitting) return;
                        Dispatcher.BeginInvoke(new Action(ShowMainWindow));
                    }
                }
                catch (ObjectDisposedException) { }
            }) { IsBackground = true, Name = "PulsarShowSignal" }.Start();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        { Log("Signal d'ouverture indisponible : " + ex.Message); }
    }

    /// <summary>Affiche la fenêtre principale au premier plan (depuis la zone de notification, ou à la demande d'une seconde instance).</summary>
    public static void ShowMainWindow()
    {
        if (Current?.MainWindow is not { } w) return;
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        // Windows peut refuser le premier plan à un processus d'arrière-plan : le passage par « toujours au-dessus » le contourne.
        w.Topmost = true;
        w.Topmost = false;
        w.Focus();
    }

    /// <summary>Quitter complètement : retire l'icône, ferme la fenêtre et arrête toutes les mesures et tous les services.</summary>
    public static void Quit()
    {
        PrepareQuit();
        Current?.Shutdown();
    }

    /// <summary>Marque l'arrêt comme commencé et retire l'icône (la fermeture de la fenêtre qui suit n'est alors plus interceptée).</summary>
    public static void PrepareQuit()
    {
        IsQuitting = true;
        try { Tray?.Dispose(); } catch (Exception ex) { Log("Fermeture : " + ex.Message); }
    }

    private static void BringExistingToFront()
    {
        // Lancement automatique avec Windows alors que PULSAR tourne déjà : on ne rouvre pas la fenêtre.
        if (Array.Exists(Args, a => a == "--background")) return;
        try
        {
            using var signal = EventWaitHandle.OpenExisting(ShowSignalName);
            if (signal.Set()) return;
        }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException) { /* ancienne instance : repli ci-dessous */ }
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
        IsQuitting = true;
        // Applications mises en pause par Gaming Network : toujours reprises à la fermeture de PULSAR.
        try { Services.BackgroundTransferService.ResumeAll(); } catch (Exception ex) { Log("Reprise des applications : " + ex.Message); }
        Tray?.Dispose();
        try { _showSignal?.Set(); _showSignal?.Dispose(); } catch (ObjectDisposedException) { }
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
