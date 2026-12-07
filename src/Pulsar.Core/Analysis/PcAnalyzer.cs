using Pulsar.Core.Models;

namespace Pulsar.Core.Analysis;

public enum FindingSeverity { Info, Warning, Critical }

public sealed record Finding(FindingSeverity Severity, string Title, string Detail, string Recommendation);

/// <summary>
/// Résultat d'une analyse. <see cref="ChecksPerformed"/> liste tout ce qui a été vérifié : l'utilisateur voit
/// la portée réelle de l'analyse. Le score de santé (HealthScore) est calculé à part, avec le détail de chaque retrait.
/// </summary>
public sealed record AnalysisReport(
    DateTimeOffset At, IReadOnlyList<Finding> Findings, IReadOnlyList<string> ChecksPerformed)
{
    public int WarningCount => Findings.Count(f => f.Severity >= FindingSeverity.Warning);
}

public static class PcAnalyzer
{
    public const double LowDiskFreeRatio = 0.10;
    public const double CriticalDiskFreeRatio = 0.05;
    public const double HighRamUsageRatio = 0.90;
    public const double CpuTempWarningC = 90;
    public const double GpuTempWarningC = 85;
    public const double DiskTempWarningC = 70;
    public const int OldDriverMonths = 12;

    private static bool IsMicrosoftAdapter(GpuInfo g) =>
        (g.Manufacturer?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) ?? false) ||
        (g.Model?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) ?? false);

    public static AnalysisReport Analyze(PcProfile profile, SensorSnapshot? snapshot, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.Now;
        var findings = new List<Finding>();
        var checks = new List<string>();

        // --- Disques : espace libre, santé, température ---
        checks.Add("Espace libre des disques");
        checks.Add("État de santé des disques (Windows)");
        foreach (var d in profile.Disks)
        {
            if (d.TotalBytes is > 0 && d.FreeBytes is { } free)
            {
                var ratio = (double)free / d.TotalBytes.Value;
                if (ratio < LowDiskFreeRatio)
                    findings.Add(new Finding(
                        ratio < CriticalDiskFreeRatio ? FindingSeverity.Critical : FindingSeverity.Warning,
                        $"Espace libre faible sur {d.Name}",
                        $"{ByteFormat.Format(free)} libres sur {ByteFormat.Format(d.TotalBytes)} ({ratio:P0}).",
                        "Libérez de l'espace (fichiers temporaires via Pulsar Boost, programmes inutilisés). " +
                        "Un disque presque plein ralentit Windows et les mises à jour."));
            }
            if (d.SmartStatus is { } s && (s.Contains("Avertissement") || s.Contains("Défaillant")))
                findings.Add(new Finding(
                    s.Contains("Défaillant") ? FindingSeverity.Critical : FindingSeverity.Warning,
                    $"Santé du disque {d.Name} : {s}",
                    "Windows signale un problème sur ce disque.",
                    "Sauvegardez vos données importantes dès maintenant et faites vérifier le disque."));
        }
        if (snapshot?.Storage is { } temps)
        {
            checks.Add("Température des disques");
            foreach (var t in temps)
                if (t.Temperature.Value is { } v && v >= DiskTempWarningC)
                    findings.Add(new Finding(FindingSeverity.Warning, $"Disque chaud : {t.Name}",
                        $"{v:0} °C mesurés.", "Vérifiez la ventilation du boîtier."));
        }

        // --- Mémoire ---
        checks.Add("Utilisation de la mémoire");
        if (snapshot is { } sn && sn.RamUsedBytes.Value is { } used && sn.RamAvailableBytes.Value is { } avail && used + avail > 0)
        {
            var ratio = used / (used + avail);
            if (ratio >= HighRamUsageRatio)
                findings.Add(new Finding(FindingSeverity.Warning, "Mémoire presque saturée",
                    $"{ratio:P0} de la RAM est utilisée en ce moment.",
                    "Fermez les programmes inutiles (gestionnaire de processus dans Advanced Tools)."));
        }
        checks.Add("Capacité et configuration de la RAM");
        if (profile.Ram.TotalBytes is { } total && total <= 8L * 1024 * 1024 * 1024)
            findings.Add(new Finding(FindingSeverity.Info, "Capacité de RAM limitée",
                $"{ByteFormat.Format(total)} installés.",
                "Beaucoup de jeux récents sont plus à l'aise avec 16 Go ou plus. Ce n'est pas un défaut en soi."));
        if (profile.Ram.ModuleCount == 1)
            findings.Add(new Finding(FindingSeverity.Info, "Une seule barrette de RAM",
                "Une seule barrette fonctionne en simple canal.",
                "Deux barrettes identiques peuvent offrir plus de bande passante mémoire. Le gain dépend des jeux et n'est pas garanti."));

        // --- Températures ---
        checks.Add("Températures CPU / GPU");
        if (snapshot is not null)
        {
            if (snapshot.CpuTemperature.Value is { } ct && ct >= CpuTempWarningC)
                findings.Add(new Finding(FindingSeverity.Warning, "Processeur très chaud", $"{ct:0} °C mesurés.",
                    "Vérifiez le refroidissement (ventirad/pâte thermique, poussière, flux d'air)."));
            if (snapshot.GpuTemperature.Value is { } gt && gt >= GpuTempWarningC)
                findings.Add(new Finding(FindingSeverity.Warning, "Carte graphique très chaude", $"{gt:0} °C mesurés.",
                    "Vérifiez la ventilation du boîtier et la poussière sur la carte."));
            if (!snapshot.CpuTemperature.IsAvailable)
                findings.Add(new Finding(FindingSeverity.Info, "Température du processeur non disponible",
                    "Le capteur n'a pas répondu.",
                    "Certains PC exigent les droits administrateur pour lire cette température. Rien n'est supposé en l'absence de mesure."));
        }

        // --- Pilote graphique ---
        checks.Add("Ancienneté du pilote graphique");
        var vendorGpus = profile.Gpus.Where(g => !IsMicrosoftAdapter(g)).ToList();
        if (profile.Gpus.Count > 0 && vendorGpus.Count == 0)
            findings.Add(new Finding(FindingSeverity.Info, "Pilote graphique générique Microsoft",
                "Seul un adaptateur graphique Microsoft de base (ou virtuel) est détecté.",
                "Sur un PC physique, installez le pilote officiel du fabricant (NVIDIA, AMD ou Intel) : le pilote générique n'exploite pas la carte pour les jeux. PULSAR n'installe jamais de pilote."));
        foreach (var g in vendorGpus)
            if (g.DriverDate is { } dd && dd < at.DateTime.AddMonths(-OldDriverMonths))
                findings.Add(new Finding(FindingSeverity.Info, $"Pilote graphique ancien : {g.Model}",
                    $"Version {g.DriverVersion ?? "inconnue"} datée du {dd:d}.",
                    "Consultez le site officiel du fabricant (NVIDIA, AMD ou Intel). PULSAR ne télécharge ni n'installe jamais de pilote."));

        return new AnalysisReport(at, findings, checks);
    }
}
