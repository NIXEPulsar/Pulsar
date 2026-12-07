namespace Pulsar.Core.Benchmarks;

public enum BenchmarkKind { Cpu, Gpu, Ram, Storage }

/// <summary>
/// Résultat d'un test. <see cref="Conditions"/> décrit tout ce qui rend deux mesures comparables
/// (machine, plan d'alimentation, droits, paramètres du test) : deux résultats ne sont comparés sans
/// avertissement que si cette signature est identique.
/// </summary>
public sealed record BenchmarkResult(
    Guid Id, DateTimeOffset Timestamp, BenchmarkKind Kind, string Name,
    double Score, string Unit, string Conditions, string? Label);

public sealed record BenchmarkComparison(double DeltaPercent, bool SameConditions, string? Warning);

public static class BenchmarkComparer
{
    /// <summary>Compare « après » à « avant ». Un score plus haut = mieux pour tous les tests de PULSAR.</summary>
    public static BenchmarkComparison Compare(BenchmarkResult before, BenchmarkResult after)
    {
        if (before.Kind != after.Kind)
            throw new ArgumentException("On ne compare que des tests du même type.");
        if (before.Score <= 0)
            throw new ArgumentException("Le score de référence doit être strictement positif.");

        var same = string.Equals(before.Conditions, after.Conditions, StringComparison.Ordinal);
        var delta = (after.Score - before.Score) / before.Score * 100.0;
        var warning = same
            ? null
            : "Conditions différentes entre les deux mesures (" + before.Conditions + " ≠ " + after.Conditions +
              ") : la comparaison n'est pas fiable.";
        return new BenchmarkComparison(delta, same, warning);
    }
}
