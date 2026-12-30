using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LifePet.Core;

/// <summary>One recorded history event: real activity, lock, mischief,
/// location change, diary-worthy moment. DetailKey is a localization key
/// (or a stable event tag); ParamsJson carries raw parameters only.</summary>
public sealed record HistoryEvent(
    long Id,
    DateTimeOffset Timestamp,
    string Type,
    string DetailKey,
    string ParamsJson);

/// <summary>
/// SQLite activity/event history (history.db next to state.json).
/// JSON stays for settings, the current snapshot and editable content;
/// structured history belongs in a database.
///
/// Why Microsoft.Data.Sqlite and not EF Core: one append/query/export
/// table needs no ORM, migrations framework or change tracking. Direct
/// SQL keeps the brain small and the file format obvious. Creation is
/// automatic and idempotent (CREATE TABLE IF NOT EXISTS), so existing
/// installs upgrade safely with no migration step.
///
/// Data ownership: ExportJson / ExportMarkdown write the full history to
/// plain files the user owns, any time, offline.
/// </summary>
public sealed class HistoryStore : IDisposable
{
    private readonly SqliteConnection _connection;

    public string DatabasePath { get; }

    public HistoryStore(string databasePath)
    {
        DatabasePath = databasePath;
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
            }.ToString());
        _connection.Open();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            PRAGMA busy_timeout = 5000;
            CREATE TABLE IF NOT EXISTS history (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                ts          TEXT NOT NULL,
                type        TEXT NOT NULL,
                detail_key  TEXT NOT NULL DEFAULT '',
                params_json TEXT NOT NULL DEFAULT '{}',
                dedupe_key  TEXT UNIQUE
            );
            CREATE INDEX IF NOT EXISTS idx_history_ts ON history(ts);
            CREATE INDEX IF NOT EXISTS idx_history_type ON history(type);
            """;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Records one event. With a dedupeKey, recording the same
    /// event twice (e.g. after a restart replay) inserts only once.
    /// Returns true when a row was inserted.</summary>
    public bool Record(
        string type,
        string detailKey,
        IReadOnlyDictionary<string, string>? parameters = null,
        DateTimeOffset? at = null,
        string? dedupeKey = null)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO history (ts, type, detail_key, params_json, dedupe_key)
            VALUES ($ts, $type, $detail, $params, $dedupe);
            """;
        cmd.Parameters.AddWithValue("$ts",
            (at ?? DateTimeOffset.Now).ToString("o"));
        cmd.Parameters.AddWithValue("$type", type);
        cmd.Parameters.AddWithValue("$detail", detailKey);
        cmd.Parameters.AddWithValue("$params",
            parameters is null ? "{}" : JsonSerializer.Serialize(parameters));
        cmd.Parameters.AddWithValue("$dedupe",
            (object?)dedupeKey ?? DBNull.Value);
        return cmd.ExecuteNonQuery() > 0;
    }

    /// <summary>Most recent events first, optionally filtered by type.</summary>
    public IReadOnlyList<HistoryEvent> Query(int limit = 100, string? type = null)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = type is null
            ? "SELECT id, ts, type, detail_key, params_json FROM history ORDER BY id DESC LIMIT $limit;"
            : "SELECT id, ts, type, detail_key, params_json FROM history WHERE type = $type ORDER BY id DESC LIMIT $limit;";
        cmd.Parameters.AddWithValue("$limit", Math.Max(1, limit));
        if (type is not null) cmd.Parameters.AddWithValue("$type", type);

        var events = new List<HistoryEvent>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            events.Add(new HistoryEvent(
                reader.GetInt64(0),
                DateTimeOffset.TryParse(reader.GetString(1), out var ts)
                    ? ts : DateTimeOffset.MinValue,
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4)));
        }
        return events;
    }

    public long Count()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM history;";
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    /// <summary>Full history, oldest first, as a JSON array file.</summary>
    public string ExportJson(string path)
    {
        var all = Query(int.MaxValue).Reverse().Select(e => new
        {
            id = e.Id,
            timestamp = e.Timestamp.ToString("o"),
            type = e.Type,
            detailKey = e.DetailKey,
            parameters = JsonDocument.Parse(e.ParamsJson).RootElement,
        });
        WriteFile(path, JsonSerializer.Serialize(all,
            new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }

    /// <summary>Full history, oldest first, as a readable markdown file.</summary>
    public string ExportMarkdown(string path)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# LifePet history / تاریخچهٔ LifePet");
        sb.AppendLine();
        foreach (var e in Query(int.MaxValue).Reverse())
        {
            sb.Append("- ").Append(e.Timestamp.ToString("yyyy-MM-dd HH:mm"))
              .Append(" · ").Append(e.Type)
              .Append(" · ").Append(e.DetailKey);
            if (e.ParamsJson is not ("{}" or ""))
                sb.Append(" · ").Append(e.ParamsJson);
            sb.AppendLine();
        }
        WriteFile(path, sb.ToString());
        return path;
    }

    private static void WriteFile(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, content);
    }

    public void Dispose() => _connection.Dispose();
}
