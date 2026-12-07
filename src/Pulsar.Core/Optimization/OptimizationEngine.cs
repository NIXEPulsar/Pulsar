namespace Pulsar.Core.Optimization;

/// <summary>
/// Preuve que l'utilisateur a validé explicitement une liste précise d'optimisations.
/// Le moteur refuse d'appliquer quoi que ce soit sans ce jeton.
/// </summary>
public sealed class UserConfirmation
{
    public IReadOnlySet<string> ApprovedIds { get; }
    public DateTimeOffset ConfirmedAt { get; }

    private UserConfirmation(IEnumerable<string> ids)
    {
        ApprovedIds = new HashSet<string>(ids, StringComparer.Ordinal);
        ConfirmedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>À appeler uniquement depuis le clic de validation de l'interface.</summary>
    public static UserConfirmation For(IEnumerable<IOptimization> reviewed) =>
        new(reviewed.Select(o => o.Id));
}

public sealed record OptimizationReport(
    Guid SessionId, DateTimeOffset StartedAt, IReadOnlyList<JournalEntry> Entries)
{
    public int AppliedCount => Entries.Count(e => e.Status == OperationStatus.Applied);
    public int ProblemCount => Entries.Count(e => e.Status is not (OperationStatus.Applied or OperationStatus.Restored));
}

/// <summary>Avancement d'une application : étape en cours (1 à Total) et phase (Sauvegarde, Application, Vérification, Terminé).</summary>
public sealed record OptimizationProgress(int Index, int Total, string Title, string Phase);

public sealed class OptimizationEngine
{
    private readonly Dictionary<string, IOptimization> _catalog;
    private readonly object _gate = new();
    private readonly IJournalStore _journal;
    private readonly Action<string>? _log;

    public OptimizationEngine(IEnumerable<IOptimization> catalog, IJournalStore journal, Action<string>? log = null)
    {
        _catalog = catalog.ToDictionary(o => o.Id, StringComparer.Ordinal);
        _journal = journal;
        _log = log;
    }

    public IReadOnlyCollection<IOptimization> Catalog { get { lock (_gate) return _catalog.Values.ToList(); } }

    /// <summary>Ajoute (ou remplace) une optimisation documentée, ex. la préférence GPU d'un jeu dont l'exécutable vient d'être connu.</summary>
    public void Register(IOptimization optimization) { lock (_gate) _catalog[optimization.Id] = optimization; }

    private IOptimization? Find(string id) { lock (_gate) return _catalog.GetValueOrDefault(id); }

    /// <summary>Étapes 1-3 : examine le système, ne modifie rien.</summary>
    public async Task<IReadOnlyList<(IOptimization Optimization, InspectionResult Result)>> AnalyzeAsync(
        CancellationToken ct = default)
    {
        var list = new List<(IOptimization, InspectionResult)>();
        foreach (var o in Catalog)
        {
            ct.ThrowIfCancellationRequested();
            try { list.Add((o, await o.InspectAsync(ct).ConfigureAwait(false))); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log?.Invoke($"Analyse impossible pour {o.Id} : {ex.Message}");
                list.Add((o, InspectionResult.NotNeeded($"Analyse impossible : {ex.Message}")));
            }
        }
        return list;
    }

    /// <summary>
    /// Étapes 8-11 : sauvegarde → application → vérification → rapport.
    /// Une optimisation dont la sauvegarde échoue n'est JAMAIS appliquée.
    /// </summary>
    public async Task<OptimizationReport> ApplyAsync(
        IEnumerable<IOptimization> selected, UserConfirmation confirmation, CancellationToken ct = default,
        IProgress<OptimizationProgress>? progress = null, TimeSpan? minStepTime = null)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        var plan = selected.ToList();
        var step = 0;
        var session = Guid.NewGuid();
        var started = DateTimeOffset.UtcNow;
        var entries = new List<JournalEntry>();

        foreach (var opt in plan)
        {
            ct.ThrowIfCancellationRequested();
            step++;
            var stepStart = DateTime.UtcNow;
            progress?.Report(new OptimizationProgress(step, plan.Count, opt.Title, "Sauvegarde"));

            if (!confirmation.ApprovedIds.Contains(opt.Id))
                throw new InvalidOperationException(
                    $"« {opt.Id} » n'a pas été validée explicitement par l'utilisateur.");
            if (Find(opt.Id) is null)
                throw new InvalidOperationException($"« {opt.Id} » ne fait pas partie du catalogue documenté.");

            string backup;
            try { backup = await opt.CaptureBackupAsync(ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                entries.Add(await RecordAsync(session, opt, OperationStatus.SkippedNoBackup, null, ex.Message, ct));
                continue; // pas de sauvegarde exploitable = pas de modification
            }

            try
            {
                progress?.Report(new OptimizationProgress(step, plan.Count, opt.Title, "Application"));
                await opt.ApplyAsync(ct).ConfigureAwait(false);
                progress?.Report(new OptimizationProgress(step, plan.Count, opt.Title, "Vérification"));
                var ok = await opt.VerifyAsync(ct).ConfigureAwait(false);
                entries.Add(await RecordAsync(session, opt,
                    ok ? OperationStatus.Applied : OperationStatus.VerifyFailed, backup,
                    ok ? null : "L'état réel du système ne correspond pas à la modification attendue.", ct));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log?.Invoke($"Échec de {opt.Id} : {ex}");
                entries.Add(await RecordAsync(session, opt, OperationStatus.Failed, backup, ex.Message, ct));
            }

            // Pause d'affichage : les réglages s'appliquent en quelques millisecondes ; on laisse l'étape visible.
            if (minStepTime is { } min && DateTime.UtcNow - stepStart is var spent && spent < min)
                await Task.Delay(min - spent, ct).ConfigureAwait(false);
        }
        progress?.Report(new OptimizationProgress(plan.Count, plan.Count, "", "Terminé"));

        return new OptimizationReport(session, started, entries);
    }

    public bool IsReversible(string optimizationId) =>
        Find(optimizationId) is { IsReversible: true };

    /// <summary>
    /// Une entrée est restaurable si elle a une sauvegarde, que l'optimisation est réversible
    /// et qu'elle n'a pas déjà été restaurée dans la même session.
    /// </summary>
    public bool IsRestorable(JournalEntry e, IReadOnlyList<JournalEntry> all) =>
        e.Backup is not null
        && e.Status is OperationStatus.Applied or OperationStatus.VerifyFailed
        && IsReversible(e.OptimizationId)
        && !all.Any(x => x.Status == OperationStatus.Restored && x.SessionId == e.SessionId
                         && x.OptimizationId == e.OptimizationId);

    /// <summary>Restaure une entrée du journal à partir de sa sauvegarde.</summary>
    public async Task<JournalEntry> RestoreAsync(JournalEntry entry, CancellationToken ct = default)
    {
        if (entry.Backup is null)
            throw new InvalidOperationException("Cette entrée n'a pas de sauvegarde : restauration impossible.");
        var opt = Find(entry.OptimizationId)
                  ?? throw new InvalidOperationException($"Optimisation inconnue : {entry.OptimizationId}");
        if (!opt.IsReversible)
            throw new InvalidOperationException($"« {opt.Title} » n'est pas réversible automatiquement.");

        await opt.RestoreAsync(entry.Backup, ct).ConfigureAwait(false);
        return await RecordAsync(entry.SessionId, opt, OperationStatus.Restored, entry.Backup, null, ct);
    }

    /// <summary>Restaure tout un ensemble (une session), dans l'ordre inverse de l'application.</summary>
    public async Task<IReadOnlyList<JournalEntry>> RestoreSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        var all = await _journal.ReadAllAsync(ct).ConfigureAwait(false);
        var toRestore = all
            .Where(e => e.SessionId == sessionId && IsRestorable(e, all))
            .Reverse().ToList();

        var restored = new List<JournalEntry>();
        foreach (var e in toRestore) restored.Add(await RestoreAsync(e, ct).ConfigureAwait(false));
        return restored;
    }

    private async Task<JournalEntry> RecordAsync(
        Guid session, IOptimization opt, OperationStatus status, string? backup, string? error, CancellationToken ct)
    {
        var entry = new JournalEntry(Guid.NewGuid(), session, DateTimeOffset.UtcNow,
            opt.Id, opt.Title, status, backup, error);
        await _journal.AppendAsync(entry, ct).ConfigureAwait(false);
        return entry;
    }
}
