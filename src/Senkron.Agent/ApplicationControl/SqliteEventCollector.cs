using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;
using System.Text.Json;

namespace Senkron.Agent.ApplicationControl;

// Durable at-least-once queue. A read does not remove any record.
public sealed class SqliteEventCollector : IEventCollector
{
    private const int Limit = 10000;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SqliteEventCollector(IOptions<AgentOptions> options)
    {
        var directory = options.Value.ResolveDataDirectory();
        Directory.CreateDirectory(directory);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "activity.db"),
            DefaultTimeout = 10
        }.ToString();
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var db = new SqliteConnection(_connectionString);
        try
        {
            await db.OpenAsync(ct);
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS activity_queue(
                    sequence INTEGER PRIMARY KEY AUTOINCREMENT,
                    id TEXT NOT NULL UNIQUE,
                    payload TEXT NOT NULL);
                """;
            await cmd.ExecuteNonQueryAsync(ct);
            return db;
        }
        catch { await db.DisposeAsync(); throw; }
    }

    private static async Task InsertAsync(SqliteConnection db, SqliteTransaction tx, ActivityEvent item, CancellationToken ct)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO activity_queue(id,payload) VALUES($id,$payload)";
        cmd.Parameters.AddWithValue("$id", item.EventId.ToString("D"));
        cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(item));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RecordAsync(ActivityEvent item, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await using var db = await OpenAsync(ct);
            using var tx = db.BeginTransaction();
            using var check = db.CreateCommand();
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM activity_queue WHERE id=$id";
            check.Parameters.AddWithValue("$id", item.EventId.ToString("D"));
            if (Convert.ToInt64(await check.ExecuteScalarAsync(ct)) != 0) return;
            check.CommandText = "SELECT COUNT(*) FROM activity_queue";
            var count = Convert.ToInt64(await check.ExecuteScalarAsync(ct));
            if (count >= Limit)
            {
                using var trim = db.CreateCommand();
                trim.Transaction = tx;
                trim.CommandText = "DELETE FROM activity_queue WHERE sequence IN (SELECT sequence FROM activity_queue ORDER BY sequence LIMIT 2)";
                var lost = await trim.ExecuteNonQueryAsync(ct);
                await InsertAsync(db, tx, new ActivityEvent
                {
                    DeviceId = item.DeviceId, SessionId = item.SessionId,
                    EventType = ActivityEventType.BufferOverflow,
                    Summary = $"{lost} oldest pending events discarded (buffer limit)."
                }, ct);
            }
            await InsertAsync(db, tx, item, ct);
            await tx.CommitAsync(ct);
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<ActivityEvent>> DequeueBatchAsync(int maxCount, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await using var db = await OpenAsync(ct);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT sequence,payload FROM activity_queue ORDER BY sequence LIMIT $n";
            cmd.Parameters.AddWithValue("$n", Math.Clamp(maxCount, 1, 500));
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            var items = new List<ActivityEvent>();
            while (await reader.ReadAsync(ct))
                items.Add(JsonSerializer.Deserialize<ActivityEvent>(reader.GetString(1))! with { SequenceNumber = reader.GetInt64(0) });
            return items;
        }
        finally { _gate.Release(); }
    }

    public async Task AcknowledgeAsync(IReadOnlyList<Guid> eventIds, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await using var db = await OpenAsync(ct);
            using var tx = db.BeginTransaction();
            foreach (var id in eventIds.Distinct())
            {
                using var cmd = db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM activity_queue WHERE id=$id";
                cmd.Parameters.AddWithValue("$id", id.ToString("D"));
                await cmd.ExecuteNonQueryAsync(ct);
            }
            await tx.CommitAsync(ct);
        }
        finally { _gate.Release(); }
    }

    public async Task<int> GetPendingCountAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await using var db = await OpenAsync(ct);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM activity_queue";
            return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
        }
        finally { _gate.Release(); }
    }
}
