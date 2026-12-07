using System.Reflection;
using System.Security.Cryptography;

namespace Pulsar.App.Services;

/// <summary>
/// PresentMon (Intel, licence MIT, https://github.com/GameTechDev/PresentMon) fourni dans l'exécutable à la compilation.
/// Il est extrait dans le dossier de données de PULSAR et son empreinte SHA-256 est vérifiée avant chaque utilisation :
/// un fichier modifié n'est jamais lancé. Aucun téléchargement au moment de l'exécution.
/// </summary>
public static class PresentMonTool
{
    public const string Version = "2.6.1";
    public const string Sha256 = "809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A";
    private const string ResourceName = "Pulsar.PresentMon.exe";

    public static string ToolDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulsar", "tools");

    public static bool IsEmbedded => Assembly.GetExecutingAssembly().GetManifestResourceInfo(ResourceName) is not null;

    public static bool TryPrepare(out string path, out string error)
    {
        path = Path.Combine(ToolDirectory, $"PresentMon-{Version}.exe");
        error = "";
        try
        {
            if (File.Exists(path) && HashOf(path) == Sha256) return true;

            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream is null)
            {
                error = "L'outil de mesure FPS (PresentMon) n'est pas inclus dans cette version de PULSAR.";
                return false;
            }
            Directory.CreateDirectory(ToolDirectory);
            var temp = path + ".tmp";
            using (var fs = File.Create(temp)) stream.CopyTo(fs);
            if (HashOf(temp) != Sha256)
            {
                File.Delete(temp);
                error = "L'empreinte de PresentMon ne correspond pas à la version attendue : outil refusé.";
                return false;
            }
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = "Impossible de préparer PresentMon : " + ex.Message;
            return false;
        }
    }

    private static string HashOf(string file)
    {
        using var fs = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(fs));
    }
}
