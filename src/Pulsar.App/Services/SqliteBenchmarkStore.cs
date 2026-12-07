using System.Globalization;
using Microsoft.Data.Sqlite;
using Pulsar.Core.Benchmarks;

namespace Pulsar.App.Services;

/// <summary>Historique des benchmarks dans une base SQLite locale (aucune donnée n'est envoyée ailleurs).</summary>
public sealed class SqliteBenchmarkStore : IBenchmarkStore
{
    private readonly string _connectionString;

    public SqliteBenchmarkStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        using var c = Open();
        Exec(c, @"CREATE TABLE IF NOT EXISTS results (
                    id TEXT PRIMARY KEY, ts TEXT NOT NULL, kind INTEGER NOT NULL, name TEXT NOT NULL,
                    score REAL NOT NULL, unit TEXT NOT NULL, conditions TEXT NOT NULL, label TEXT)");
    }

    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pulsar", "history.db");

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }

    private static void Exec(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void Add(BenchmarkResult r)
    {
        using var c = Open();
        Exec(c, "INSERT INTO results (id, ts, kind, name, score, unit, conditions, label) VALUES ($id,$ts,$kind,$name,$score,$unit,$cond,$label)",
            ("$id", r.Id.ToString()), ("$ts", r.Timestamp.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)),
            ("$kind", (int)r.Kind), ("$name", r.Name), ("$score", r.Score), ("$unit", r.Unit),
            ("$cond", r.Conditions), ("$label", r.Label));
    }

    public IReadOnlyList<BenchmarkResult> List()
    {
        var list = new List<BenchmarkResult>();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, ts, kind, name, score, unit, conditions, label FROM results ORDER BY ts DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new BenchmarkResult(Guid.Parse(r.GetString(0)),
                DateTimeOffset.Parse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                (BenchmarkKind)r.GetInt32(2), r.GetString(3), r.GetDouble(4), r.GetString(5), r.GetString(6),
                r.IsDBNull(7) ? null : r.GetString(7)));
        }
        return list;
    }

    public void Delete(Guid id)
    {
        using var c = Open();
        Exec(c, "DELETE FROM results WHERE id = $id", ("$id", id.ToString()));
    }

    public int Purge(TimeSpan retention, DateTimeOffset now)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM results WHERE ts < $limit";
        cmd.Parameters.AddWithValue("$limit", (now - retention).UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        return cmd.ExecuteNonQuery();
    }

    public void Clear()
    {
        using var c = Open();
        Exec(c, "DELETE FROM results");
    }
}
