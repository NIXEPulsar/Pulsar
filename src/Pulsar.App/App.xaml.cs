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

        // Mode « assistant » élevé : exécute uniquement la création d'un point de restauration, sans interface.
        if (e.Args.Length == 1 && e.Args[0] == RestorePointService.HelperArgument)
        {
            var code = RestorePointService.CreateInProcess();
            Environment.ExitCode = code;
            Shutdown(code);
            return;
        }
        // Mode « assistant » élevé de la mesure FPS : lance uniquement PresentMon (vérifié) puis se ferme.
        if (e.Args.Length == 5 && e.Args[0] == FpsCaptureService.HelperArgument)
        {
            var code = FpsCaptureService.RunHelper(e.Args.Skip(1).ToArray());
            Environment.ExitCode = code;
            Shutdown(code);
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--selftest")
        {
            var code = SelfTest.Run(e.Args[1]);
            Environment.ExitCode = code;
            Shutdown(code);
            return;
        }
        Settings.Load();
        Context = new PulsarContext(Settings, Dispatcher);
        Context.Monitoring.Start();

        // Aucune exception ne doit fermer l'application sans trace.
        DispatcherUnhandledException += (_, args) =>
        {
            Log("Exception non gérée (UI) : " + args.Exception);
            MessageBox.Show("Une erreur inattendue est survenue. Détails dans :\n" + LogPath,
                "PULSAR", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log("Exception fatale : " + args.ExceptionObject);

        base.OnStartup(e); // crée MainWindow (StartupUri) : le contexte existe déjà
    }

    protected override void OnExit(ExitEventArgs e)
    {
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
