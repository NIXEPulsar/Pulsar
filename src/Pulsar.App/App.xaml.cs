using System.IO;
using System.Windows;
using Pulsar.Core.Settings;

namespace Pulsar.App;

public partial class App : Application
{
    public static SettingsService Settings { get; } = new(SettingsService.DefaultPath());

    public static string LogPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulsar", "pulsar.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Settings.Load();

        // Aucune exception ne doit fermer l'application sans trace.
        DispatcherUnhandledException += (_, args) =>
        {
            Log("Exception non gérée (UI) : " + args.Exception);
            MessageBox.Show("Une erreur inattendue est survenue. Détails dans :\n" + LogPath,
                "PULSAR", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log("Exception fatale : " + args.ExceptionObject);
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
