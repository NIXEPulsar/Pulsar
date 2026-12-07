using System.IO;

namespace Pulsar.App;

/// <summary>
/// Point d'entrée explicite : toute erreur au chargement (ressources XAML, etc.) est journalisée
/// dans %AppData%\Pulsar\pulsar.log au lieu de fermer l'application sans trace.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => App.Log("Exception fatale : " + e.ExceptionObject);
        try
        {
            var app = new App();
            app.InitializeComponent();
            return app.Run();
        }
        catch (Exception ex)
        {
            App.Log("Échec au démarrage : " + ex);
            return 1;
        }
    }
}
