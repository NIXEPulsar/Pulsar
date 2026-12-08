using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Pulsar.App.Services;

/// <summary>
/// PresentMon écoute Windows par une session de suivi ETW. Si PresentMon est arrêté de force, la session reste ouverte ; Windows n'en
/// autorise qu'un nombre limité, et au-delà PresentMon échoue avec l'erreur 1450 (« ressources système insuffisantes »).
/// PULSAR n'arrête ici QUE ses propres sessions (nom commençant par « PulsarFps ») : jamais celles d'un autre programme.
/// </summary>
public static class EtwSessions
{
    public const string SessionName = "PulsarFps";
    private static readonly Regex Own = new(@"^(PulsarFps\S*)\s", RegexOptions.Compiled | RegexOptions.Multiline);

    public static IReadOnlyList<string> StopStale(Action<string>? log = null)
    {
        var stopped = new List<string>();
        try
        {
            var logman = Path.Combine(Environment.SystemDirectory, "logman.exe");
            var list = Run(logman, "query -ets");
            if (list is null) return stopped;
            foreach (Match m in Own.Matches(list))
            {
                var name = m.Groups[1].Value;
                Run(logman, $"stop \"{name}\" -ets");
                stopped.Add(name);
            }
            if (stopped.Count > 0) log?.Invoke("Sessions de suivi PULSAR restantes arrêtées : " + string.Join(", ", stopped));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            log?.Invoke("Nettoyage des sessions de suivi impossible : " + ex.Message);
        }
        return stopped;
    }

    private static string? Run(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi);
        if (p is null) return null;
        var text = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(6000)) { try { p.Kill(); } catch (InvalidOperationException) { } return null; }
        return text;
    }
}
