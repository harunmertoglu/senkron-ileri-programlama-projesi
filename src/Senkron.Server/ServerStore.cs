using System.Text.Json;
using Microsoft.Data.Sqlite;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Server;

internal sealed record StoredDevice(string DeviceId, string MachineName, byte[] TokenHash, DateTimeOffset PairedAtUtc);

internal sealed record StoredPassword(byte[] Salt, byte[] Hash, int Iterations);

public sealed class ServerStore
{
    private readonly string _connectionString;

    internal ServerStore(string path)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = 5
        }.ConnectionString;

        using var db = Open();
        using var schema = Command(db, null, """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS devices (
                id TEXT PRIMARY KEY, name TEXT NOT NULL, token_hash BLOB NOT NULL, paired_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS revoked_devices (
                device_id TEXT PRIMARY KEY REFERENCES devices(id)
            );
            CREATE TABLE IF NOT EXISTS panel_password (
                id INTEGER PRIMARY KEY CHECK (id = 1), salt BLOB NOT NULL,
                hash BLOB NOT NULL, iterations INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS target_policies (
                device_id TEXT PRIMARY KEY REFERENCES devices(id), version INTEGER NOT NULL, policy TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS commands (
                id TEXT PRIMARY KEY, device_id TEXT NOT NULL REFERENCES devices(id), command TEXT NOT NULL,
                status INTEGER NOT NULL, result TEXT
            );
            CREATE INDEX IF NOT EXISTS commands_by_device ON commands(device_id);
            CREATE TABLE IF NOT EXISTS activity_events (
                device_id TEXT NOT NULL REFERENCES devices(id), event_id TEXT NOT NULL, event TEXT NOT NULL,
                PRIMARY KEY (device_id, event_id)
            );
            CREATE TABLE IF NOT EXISTS policy_profiles (
                name TEXT PRIMARY KEY COLLATE NOCASE, policy TEXT NOT NULL
            );
            """);
        schema.ExecuteNonQuery();
    }

    internal IReadOnlyList<StoredDevice> ReadDevices()
    {
        using var db = Open();
        using var query = Command(db, null, """
            SELECT id, name, token_hash, paired_at FROM devices
            WHERE id NOT IN (SELECT device_id FROM revoked_devices)
            """);
        using var rows = query.ExecuteReader();
        var devices = new List<StoredDevice>();
        while (rows.Read())
        {
            devices.Add(new StoredDevice(rows.GetString(0), rows.GetString(1), (byte[])rows.GetValue(2),
                rows.GetFieldValue<DateTimeOffset>(3)));
        }

        return devices;
    }

    internal void AddDevice(StoredDevice device)
    {
        using var db = Open();
        using var insert = Command(db, null, "INSERT INTO devices VALUES ($id, $name, $hash, $at)",
            ("$id", device.DeviceId), ("$name", device.MachineName), ("$hash", device.TokenHash), ("$at", device.PairedAtUtc));
        insert.ExecuteNonQuery();
    }

    internal void RevokeDevice(string deviceId)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var revoke = Command(db, transaction,
            "INSERT OR IGNORE INTO revoked_devices (device_id) VALUES ($device)", ("$device", deviceId));
        revoke.ExecuteNonQuery();
        using var clearTarget = Command(db, transaction,
            "DELETE FROM target_policies WHERE device_id = $device", ("$device", deviceId));
        clearTarget.ExecuteNonQuery();
        transaction.Commit();
    }

    internal StoredPassword? ReadPanelPassword()
    {
        using var db = Open();
        using var query = Command(db, null, "SELECT salt, hash, iterations FROM panel_password WHERE id = 1");
        using var row = query.ExecuteReader();
        return row.Read() ? new((byte[])row.GetValue(0), (byte[])row.GetValue(1), row.GetInt32(2)) : null;
    }

    internal bool TrySetPanelPassword(StoredPassword password)
    {
        using var db = Open();
        using var insert = Command(db, null, """
            INSERT INTO panel_password (id, salt, hash, iterations) VALUES (1, $salt, $hash, $iterations)
            ON CONFLICT (id) DO NOTHING
            """, ("$salt", password.Salt), ("$hash", password.Hash), ("$iterations", password.Iterations));
        return insert.ExecuteNonQuery() == 1;
    }

    internal void SaveTargets(IReadOnlyList<string> devices, PolicyState policy)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var payload = JsonSerializer.Serialize(policy);
        foreach (var id in devices)
        {
            using var upsert = Command(db, transaction, """
                INSERT INTO target_policies
                SELECT $id, $version, $policy WHERE NOT EXISTS (SELECT 1 FROM revoked_devices WHERE device_id = $id)
                ON CONFLICT(device_id) DO UPDATE SET version = excluded.version, policy = excluded.policy
                WHERE excluded.version > target_policies.version OR excluded.policy = target_policies.policy
                """, ("$id", id), ("$version", policy.PolicyVersion), ("$policy", payload));
            if (upsert.ExecuteNonQuery() == 0)
                throw new InvalidOperationException($"{id} için politika sürümü mevcut hedeften daha büyük olmalı.");
        }

        transaction.Commit();
    }

    internal PolicyState? ReadTarget(string deviceId)
    {
        using var db = Open();
        using var query = Command(db, null, "SELECT policy FROM target_policies WHERE device_id = $id", ("$id", deviceId));
        return query.ExecuteScalar() is string json ? Deserialize<PolicyState>(json) : null;
    }

    internal void AddCommand(PolicyCommand policy)
    {
        using var db = Open();
        using var insert = Command(db, null, "INSERT INTO commands (id, device_id, command, status) VALUES ($id, $device, $command, $status)",
            ("$id", policy.CommandId), ("$device", policy.TargetDeviceId), ("$command", JsonSerializer.Serialize(policy)),
            ("$status", (int)CommandStatus.Sent));
        insert.ExecuteNonQuery();
    }

    internal TrackedCommand? ReadCommand(Guid id)
    {
        using var db = Open();
        using var query = Command(db, null, "SELECT command, status, result FROM commands WHERE id = $id", ("$id", id));
        using var rows = query.ExecuteReader();
        return rows.Read() ? ReadTrackedCommand(rows) : null;
    }

    internal IReadOnlyList<TrackedCommand> ReadRecentCommands(string deviceId, int limit)
    {
        using var db = Open();
        using var query = Command(db, null, """
            SELECT command, status, result FROM commands WHERE device_id = $device ORDER BY rowid DESC LIMIT $limit
            """, ("$device", deviceId), ("$limit", Math.Clamp(limit, 1, 500)));
        using var rows = query.ExecuteReader();
        var commands = new List<TrackedCommand>();
        while (rows.Read())
            commands.Add(ReadTrackedCommand(rows));

        return commands;
    }

    internal void SetCommandStatus(Guid id, CommandStatus status, CommandResult? result = null)
    {
        using var db = Open();
        using var update = Command(db, null, "UPDATE commands SET status = $status, result = $result WHERE id = $id AND result IS NULL",
            ("$id", id), ("$status", (int)status), ("$result", result is null ? DBNull.Value : JsonSerializer.Serialize(result)));
        update.ExecuteNonQuery();
    }

    internal void SaveEvents(string deviceId, IReadOnlyList<ActivityEvent> events, DateTimeOffset receivedAtUtc)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        foreach (var evt in events)
        {
            using var insert = Command(db, transaction, """
                INSERT INTO activity_events VALUES ($device, $id, $event)
                ON CONFLICT (device_id, event_id) DO NOTHING
                """, ("$device", deviceId), ("$id", evt.EventId),
                ("$event", JsonSerializer.Serialize(evt with { ReceivedAtUtc = receivedAtUtc })));
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    internal IReadOnlyList<ActivityEvent> ReadEvents(string deviceId, int limit)
    {
        using var db = Open();
        using var query = Command(db, null, """
            SELECT event FROM activity_events WHERE device_id = $device ORDER BY rowid DESC LIMIT $limit
            """, ("$device", deviceId), ("$limit", Math.Clamp(limit, 1, 500)));
        return ReadPayloads<ActivityEvent>(query);
    }

    internal IReadOnlyList<(string MachineName, ActivityEvent Event)> ReadRecentActivity(int limit)
    {
        using var db = Open();
        using var query = Command(db, null, """
            SELECT devices.name, activity_events.event
            FROM activity_events JOIN devices ON devices.id = activity_events.device_id
            ORDER BY activity_events.rowid DESC LIMIT $limit
            """, ("$limit", Math.Clamp(limit, 1, 5000)));
        using var rows = query.ExecuteReader();
        var events = new List<(string, ActivityEvent)>();
        while (rows.Read())
            events.Add((rows.GetString(0), Deserialize<ActivityEvent>(rows.GetString(1))));
        return events;
    }

    internal IReadOnlyList<(string MachineName, TrackedCommand Command)> ReadRecentCommandActivity(int limit)
    {
        using var db = Open();
        using var query = Command(db, null, """
            SELECT commands.command, commands.status, commands.result, devices.name
            FROM commands JOIN devices ON devices.id = commands.device_id
            ORDER BY commands.rowid DESC LIMIT $limit
            """, ("$limit", Math.Clamp(limit, 1, 5000)));
        using var rows = query.ExecuteReader();
        var commands = new List<(string, TrackedCommand)>();
        while (rows.Read())
            commands.Add((rows.GetString(3), ReadTrackedCommand(rows)));
        return commands;
    }

    internal IReadOnlyDictionary<string, (PolicyState? Target, TrackedCommand? LatestCommand)> ReadDevicePolicies()
    {
        using var db = Open();
        using var query = Command(db, null, """
            SELECT latest.command, latest.status, latest.result, devices.id, target.policy
            FROM devices
            LEFT JOIN target_policies AS target ON target.device_id = devices.id
            LEFT JOIN commands AS latest ON latest.rowid = (
                SELECT rowid FROM commands WHERE device_id = devices.id ORDER BY rowid DESC LIMIT 1
            )
            WHERE devices.id NOT IN (SELECT device_id FROM revoked_devices)
            """);
        using var rows = query.ExecuteReader();
        var policies = new Dictionary<string, (PolicyState?, TrackedCommand?)>(StringComparer.Ordinal);
        while (rows.Read())
            policies.Add(rows.GetString(3), (
                rows.IsDBNull(4) ? null : Deserialize<PolicyState>(rows.GetString(4)),
                rows.IsDBNull(0) ? null : ReadTrackedCommand(rows)));
        return policies;
    }

    internal void SaveProfile(PolicyState policy)
    {
        using var db = Open();
        using var query = Command(db, null, """
            INSERT INTO policy_profiles VALUES ($name, $policy)
            ON CONFLICT (name) DO UPDATE SET policy = excluded.policy
            """, ("$name", policy.ModeName), ("$policy", JsonSerializer.Serialize(policy)));
        query.ExecuteNonQuery();
    }

    internal IReadOnlyList<PolicyState> ReadProfiles()
    {
        using var db = Open();
        using var query = Command(db, null, "SELECT policy FROM policy_profiles ORDER BY name");
        return ReadPayloads<PolicyState>(query);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? transaction, string sql,
        params (string Name, object Value)[] args)
    {
        var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in args)
            command.Parameters.AddWithValue(name, value);

        return command;
    }

    private static IReadOnlyList<T> ReadPayloads<T>(SqliteCommand query)
    {
        using var rows = query.ExecuteReader();
        var values = new List<T>();
        while (rows.Read())
            values.Add(Deserialize<T>(rows.GetString(0)));

        return values;
    }

    private static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json)!;

    private static TrackedCommand ReadTrackedCommand(SqliteDataReader row) => new(
        Deserialize<PolicyCommand>(row.GetString(0)), (CommandStatus)row.GetInt32(1),
        row.IsDBNull(2) ? null : Deserialize<CommandResult>(row.GetString(2)));
}
