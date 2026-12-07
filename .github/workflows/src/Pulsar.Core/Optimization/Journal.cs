using System.Text.Json;

namespace Pulsar.Core.Optimization;

public enum OperationStatus
{
    Applied,        // appliquée et vérifiée
    VerifyFailed,   // appliquée mais l'état réel ne correspond pas
    Failed,         // erreur à l'application
    SkippedNoBackup,// sauvegarde impossible : aucune modification faite
    Restored        // restaurée par l'utilisateur
}

public sealed record JournalEntry(
    Guid Id,
    Guid SessionId,
    DateTimeOffset Timestamp,
    string OptimizationId,
    string Title,
    OperationStatus Status,
    string? Backup,
    string? Error);

/// <summary>Journal persistant des opérations : sert à l'historique et à la restauration.</summary>
public interface IJournalStore
{
    Task AppendAsync(JournalEntry entry, CancellationToken ct = default);
    Task<IReadOnlyList<JournalEntry>> ReadAllAsync(CancellationToken ct = default);
}

public sealed class JsonFileJournalStore : IJournalStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };
    private readonly string _path;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public JsonFileJournalStore(string path) => _path = path;

    public async Task AppendAsync(JournalEntry entry, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            // Une entrée JSON par ligne : un fichier tronqué ne perd que sa dernière ligne.
            await File.AppendAllTextAsync(_path, JsonSerializer.Serialize(entry, Options) + Environment.NewLine, ct)
                .ConfigureAwait(false);
        }
        finally { _lock.Release(); }
    }

    public async Task<IReadOnlyList<JournalEntry>> ReadAllAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_path)) return Array.Empty<JournalEntry>();
            var result = new List<JournalEntry>();
            foreach (var line in await File.ReadAllLinesAsync(_path, ct).ConfigureAwait(false))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var e = JsonSerializer.Deserialize<JournalEntry>(line, Options);
                    if (e is not null) result.Add(e);
                }
                catch (JsonException) { /* ligne corrompue ignorée, le reste du journal reste exploitable */ }
            }
            return result;
        }
        finally { _lock.Release(); }
    }
}
