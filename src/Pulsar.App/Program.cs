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
            // Modes sans interface (assistants élevés et auto-test) : traités avant de créer l'application WPF,
            // le code de sortie est alors exactement celui de l'action.
            if (args.Length == 1 && args[0] == Services.RestorePointService.HelperArgument)
                return Services.RestorePointService.CreateInProcess();
            if (args.Length == 5 && args[0] == Services.FpsCaptureService.HelperArgument)
                return Services.FpsCaptureService.RunHelper(args.Skip(1).ToArray());
            if (args.Length == 3 && args[0] == Services.PresentTestWindow.Argument
                && double.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var presentFps)
                && double.TryParse(args[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var presentSeconds))
                return Services.PresentTestWindow.Run(presentFps, presentSeconds);
            if (args.Length == 3 && args[0] == Services.DnsConfig.HelperArgument)
                return Services.DnsConfig.RunHelper(args);
            if (args.Length is 3 or 4 && args[0] == Services.NetAdminConfig.HelperArgument)
                return Services.NetAdminConfig.RunHelper(args);
            if (args.Length == 2 && args[0] == "--selftest")
                return Services.SelfTest.Run(args[1]);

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
