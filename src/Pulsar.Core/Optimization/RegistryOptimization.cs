using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Pulsar.Core.Optimization;

public enum RegKind { DWord, String }

public sealed record RegValue(RegKind Kind, object Data)
{
    public static RegValue DWord(int v) => new(RegKind.DWord, v);
    public static RegValue Str(string v) => new(RegKind.String, v);
}

/// <summary>
/// Accès registre volontairement limité à HKEY_CURRENT_USER : les chemins sont relatifs à cette ruche.
/// Aucune écriture dans HKLM n'est possible par conception (pas de droits administrateur requis).
/// </summary>
public interface IRegistryStore
{
    RegValue? Read(string keyPath, string name);
    void Write(string keyPath, string name, RegValue value);
    void Delete(string keyPath, string name);
}

public sealed record RegTweak(string KeyPath, string Name, RegValue Target);

internal sealed record RegBackupItem(string KeyPath, string Name, bool Existed, RegKind? Kind, string? Data);

/// <summary>
/// Optimisation Windows basée sur des valeurs du registre utilisateur. Garanties :
/// sauvegarde exacte de l'état d'origine (JSON + fichier .reg exploitable), application, relecture de contrôle,
/// restauration fidèle (une valeur absente à l'origine est supprimée à la restauration).
/// </summary>
public sealed class RegistryOptimization : IOptimization
{
    private readonly IRegistryStore _store;
    private readonly IReadOnlyList<RegTweak> _tweaks;
    private readonly Func<IRegistryStore, InspectionResult> _inspect;
    private readonly Action<string, string>? _exportReg;

    public RegistryOptimization(string id, string title, string description, string consequences, string justification,
        IReadOnlyList<RegTweak> tweaks, IRegistryStore store, Func<IRegistryStore, InspectionResult> inspect,
        Action<string, string>? exportRegFile = null)
    {
        if (tweaks.Count == 0) throw new ArgumentException("Au moins une valeur à modifier est requise.", nameof(tweaks));
        if (string.IsNullOrWhiteSpace(justification))
            throw new ArgumentException("Une justification précise est obligatoire pour toute modification du registre.", nameof(justification));
        Id = id; Title = title; Description = description; Consequences = consequences; Justification = justification;
        _tweaks = tweaks; _store = store; _inspect = inspect; _exportReg = exportRegFile;
    }

    public string Id { get; }
    public string Title { get; }
    public string Description { get; }
    public string Consequences { get; }
    public string Justification { get; }
    public bool RequiresAdministrator => false;
    public bool IsReversible => true;

    /// <summary>Valeurs touchées, affichées à l'utilisateur avant validation.</summary>
    public IReadOnlyList<RegTweak> Tweaks => _tweaks;

    public Task<InspectionResult> InspectAsync(CancellationToken ct) => Task.FromResult(_inspect(_store));

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        var items = _tweaks.Select(t =>
        {
            var current = _store.Read(t.KeyPath, t.Name);
            return new RegBackupItem(t.KeyPath, t.Name, current is not null, current?.Kind,
                current is null ? null : Convert.ToString(current.Data, CultureInfo.InvariantCulture));
        }).ToList();

        // Fichier .reg : restauration possible même sans PULSAR (double-clic).
        _exportReg?.Invoke(Id, BuildRegFile(items));
        return Task.FromResult(JsonSerializer.Serialize(items));
    }

    public Task ApplyAsync(CancellationToken ct)
    {
        foreach (var t in _tweaks) _store.Write(t.KeyPath, t.Name, t.Target);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync(CancellationToken ct) =>
        Task.FromResult(_tweaks.All(t =>
        {
            var actual = _store.Read(t.KeyPath, t.Name);
            return actual is not null && actual.Kind == t.Target.Kind &&
                   Convert.ToString(actual.Data, CultureInfo.InvariantCulture) ==
                   Convert.ToString(t.Target.Data, CultureInfo.InvariantCulture);
        }));

    public Task RestoreAsync(string backup, CancellationToken ct)
    {
        var items = JsonSerializer.Deserialize<List<RegBackupItem>>(backup)
                    ?? throw new InvalidOperationException("Sauvegarde illisible.");
        foreach (var i in items)
        {
            // Sécurité : on ne restaure que des valeurs que cette optimisation a le droit de toucher.
            if (!_tweaks.Any(t => t.KeyPath == i.KeyPath && t.Name == i.Name))
                throw new InvalidOperationException("La sauvegarde contient une valeur inattendue : restauration refusée.");

            if (!i.Existed) _store.Delete(i.KeyPath, i.Name);
            else if (i.Kind == RegKind.DWord) _store.Write(i.KeyPath, i.Name, RegValue.DWord(int.Parse(i.Data!, CultureInfo.InvariantCulture)));
            else _store.Write(i.KeyPath, i.Name, RegValue.Str(i.Data ?? ""));
        }
        return Task.CompletedTask;
    }

    internal static string BuildRegFile(IEnumerable<RegBackupItem> items)
    {
        var sb = new StringBuilder("Windows Registry Editor Version 5.00\r\n");
        foreach (var group in items.GroupBy(i => i.KeyPath))
        {
            sb.Append("\r\n[HKEY_CURRENT_USER\\").Append(group.Key).Append("]\r\n");
            foreach (var i in group)
            {
                var name = Escape(i.Name);
                if (!i.Existed) sb.Append('"').Append(name).Append("\"=-\r\n");
                else if (i.Kind == RegKind.DWord)
                    sb.Append('"').Append(name).Append("\"=dword:")
                      .Append(int.Parse(i.Data!, CultureInfo.InvariantCulture).ToString("x8", CultureInfo.InvariantCulture)).Append("\r\n");
                else sb.Append('"').Append(name).Append("\"=\"").Append(Escape(i.Data ?? "")).Append("\"\r\n");
            }
        }
        return sb.ToString();
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
