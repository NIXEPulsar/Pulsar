namespace Pulsar.Core.Optimization;

public static class GamingOptimizations
{
    public const string GpuPreferenceKey = @"Software\Microsoft\DirectX\UserGpuPreferences";

    /// <summary>
    /// Préférence « Hautes performances » de Windows pour un exécutable précis (Paramètres → Affichage → Graphiques).
    /// Réglage utilisateur du registre (HKCU), sans toucher aux fichiers du jeu, sauvegardé et réversible.
    /// </summary>
    public static RegistryOptimization GpuPreference(string gameId, string gameName, string exePath,
        IRegistryStore store, Func<int> gpuCount, Action<string, string>? exportReg = null)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(exePath, @"^([A-Za-z]:[\\/]|\\\\)") || !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Un chemin complet vers un fichier .exe est requis.", nameof(exePath));

        return new RegistryOptimization(
            $"gpu.preference.{gameId}",
            $"Carte graphique hautes performances pour {gameName}",
            $"Demande à Windows d'utiliser la carte graphique la plus puissante pour {exePath[(exePath.LastIndexOfAny(new[] { '\\', '/' }) + 1)..]}.",
            "Sur un PC avec deux cartes graphiques (ex. portable avec GPU intégré + dédié), le jeu utilisera la carte dédiée : plus de performances, plus de chaleur et de consommation. Sans effet s'il n'y a qu'une carte.",
            $"Valeur « {exePath} » dans HKCU\\{GpuPreferenceKey} : mécanisme officiel de Windows pour choisir le GPU par application. Aucun fichier du jeu n'est modifié.",
            new[] { new RegTweak(GpuPreferenceKey, exePath, RegValue.Str("GpuPreference=2;")) },
            store,
            r =>
            {
                if (r.Read(GpuPreferenceKey, exePath) is { Kind: RegKind.String, Data: string s } && s.Contains("GpuPreference=2"))
                    return InspectionResult.Applied("Préférence hautes performances déjà définie pour ce jeu.");
                return gpuCount() < 2
                    ? InspectionResult.NotNeeded("Une seule carte graphique détectée : ce réglage n'aurait aucun effet.")
                    : InspectionResult.Recommended("Plusieurs cartes graphiques détectées : Windows peut choisir la moins puissante pour ce jeu.");
            }, exportReg);
    }
}
