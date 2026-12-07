using Pulsar.Core.Gaming;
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
        Exec(c, "CREATE TABLE IF NOT EXISTS session_timeline (id TEXT PRIMARY KEY, fps TEXT NOT NULL)");
        Exec(c, @"CREATE TABLE IF NOT EXISTS sessions (
                    id TEXT PRIMARY KEY, ts TEXT NOT NULL, game TEXT NOT NULL, process TEXT NOT NULL, duration REAL NOT NULL,
                    avg_fps REAL NOT NULL, low_fps REAL NOT NULL, avg_ft REAL NOT NULL, max_ft REAL NOT NULL, frames INTEGER NOT NULL,
                    cpu_t_avg REAL, cpu_t_max REAL, gpu_t_avg REAL, gpu_t_max REAL, cpu_p_avg REAL, gpu_p_avg REAL)");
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

    // ---- Historique des sessions de jeu (FPS, températures, consommation) ----

    public void AddSession(GameSessionRecord r)
    {
        using var c = Open();
        Exec(c, @"INSERT INTO sessions VALUES ($id,$ts,$game,$proc,$dur,$fps,$low,$aft,$mft,$n,$cta,$ctm,$gta,$gtm,$cpa,$gpa)",
            ("$id", r.Id.ToString()), ("$ts", r.StartedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)),
            ("$game", r.Game), ("$proc", r.Process), ("$dur", r.DurationSeconds), ("$fps", r.AverageFps), ("$low", r.OnePercentLowFps),
            ("$aft", r.AverageFrametimeMs), ("$mft", r.MaxFrametimeMs), ("$n", r.Frames),
            ("$cta", r.AvgCpuTemp), ("$ctm", r.MaxCpuTemp), ("$gta", r.AvgGpuTemp), ("$gtm", r.MaxGpuTemp),
            ("$cpa", r.AvgCpuPower), ("$gpa", r.AvgGpuPower));
    }

    public IReadOnlyList<GameSessionRecord> ListSessions(int limit = 30)
    {
        var list = new List<GameSessionRecord>();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id,ts,game,process,duration,avg_fps,low_fps,avg_ft,max_ft,frames,cpu_t_avg,cpu_t_max,gpu_t_avg,gpu_t_max,cpu_p_avg,gpu_p_avg FROM sessions ORDER BY ts DESC LIMIT $n";
        cmd.Parameters.AddWithValue("$n", limit);
        using var r = cmd.ExecuteReader();
        double? D(int i) => r.IsDBNull(i) ? null : r.GetDouble(i);
        while (r.Read())
            list.Add(new GameSessionRecord(Guid.Parse(r.GetString(0)),
                DateTimeOffset.Parse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                r.GetString(2), r.GetString(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6), r.GetDouble(7), r.GetDouble(8),
                r.GetInt32(9), D(10), D(11), D(12), D(13), D(14), D(15)));
        return list;
    }

    public void ClearSessions()
    {
        using var c = Open();
        Exec(c, "DELETE FROM sessions");
        Exec(c, "DELETE FROM session_timeline");
    }

    public void DeleteSession(Guid id)
    {
        using var c = Open();
        Exec(c, "DELETE FROM sessions WHERE id=$id", ("$id", id.ToString()));
        Exec(c, "DELETE FROM session_timeline WHERE id=$id", ("$id", id.ToString()));
    }

    /// <summary>Courbe de FPS d'une session (une valeur par fenêtre de temps), enregistrée à la fin de la partie.</summary>
    public void AddTimeline(Guid id, IReadOnlyList<double> fps)
    {
        if (fps.Count == 0) return;
        using var c = Open();
        Exec(c, "INSERT OR REPLACE INTO session_timeline VALUES ($id,$fps)", ("$id", id.ToString()),
            ("$fps", string.Join(' ', fps.Select(v => v.ToString("0.#", CultureInfo.InvariantCulture)))));
    }

    public double[]? GetTimeline(Guid id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT fps FROM session_timeline WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        var text = cmd.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(text)) return null;
        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN)
            .Where(double.IsFinite).ToArray();
    }
}
