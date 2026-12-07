namespace Pulsar.Core.Analysis;

public sealed record ScoreDeduction(string Title, int Points);

/// <summary>Note indicative sur 100, avec le détail de chaque retrait : rien n'est caché ni arbitraire.</summary>
public sealed record HealthScoreResult(int Score, IReadOnlyList<ScoreDeduction> Deductions, int ChecksPerformed, int NotEvaluated)
{
    public string Label => Score switch
    {
        >= 90 => "Excellent",
        >= 75 => "Bon",
        >= 55 => "À surveiller",
        _ => "À corriger",
    };
}

/// <summary>
/// Score de santé = 100 moins des retraits connus et affichés : critique −25, avertissement −10, information −2.
/// Une vérification impossible (donnée « non disponible ») ne retire rien : elle est comptée à part, jamais supposée mauvaise.
/// </summary>
public static class HealthScore
{
    public const int CriticalPenalty = 25, WarningPenalty = 10, InfoPenalty = 2;

    public static HealthScoreResult Compute(AnalysisReport report)
    {
        var deductions = new List<ScoreDeduction>();
        var notEvaluated = 0;
        foreach (var f in report.Findings)
        {
            if (f.Title.Contains("non disponible", StringComparison.OrdinalIgnoreCase)) { notEvaluated++; continue; }
            var points = f.Severity switch
            {
                FindingSeverity.Critical => CriticalPenalty,
                FindingSeverity.Warning => WarningPenalty,
                _ => InfoPenalty,
            };
            deductions.Add(new ScoreDeduction(f.Title, points));
        }
        var score = Math.Clamp(100 - deductions.Sum(d => d.Points), 0, 100);
        return new HealthScoreResult(score, deductions, report.ChecksPerformed.Count, notEvaluated);
    }
}
