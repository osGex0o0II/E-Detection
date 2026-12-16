using System.Text.Json;
using EDetection.Domain;
using Microsoft.Data.Sqlite;

namespace EDetection.Desktop.Services;

public sealed class SqliteDeviceHistory(string path) : IDeviceHistory
{
    public static SqliteDeviceHistory ForInput(string input) =>
        new(Path.Combine(Path.GetDirectoryName(DeviceProfileStore.PathFor(input))!, "history.db"));

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
            DefaultTimeout = 3,
        }.ToString());
        try
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS device_days_v1(
                    policy TEXT NOT NULL, device TEXT NOT NULL, day INTEGER NOT NULL,
                    payload TEXT NOT NULL, PRIMARY KEY(policy,device,day));
                CREATE TABLE IF NOT EXISTS last_run(id INTEGER PRIMARY KEY, policy TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS history_dates ON device_days_v1(policy,day);
                """;
            cmd.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    public IReadOnlyList<DeviceDay> Read(string policy, DateOnly from, DateOnly through, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(path)) return [];
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT payload FROM device_days_v1 WHERE policy=$p AND day BETWEEN $a AND $b ORDER BY day";
        cmd.Parameters.AddWithValue("$p", policy);
        cmd.Parameters.AddWithValue("$a", from.DayNumber);
        cmd.Parameters.AddWithValue("$b", through.DayNumber);
        var days = new List<DeviceDay>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            var day = JsonSerializer.Deserialize<DeviceDay>(reader.GetString(0));
            if (day is not { Device.Length: > 0, Issues: not null, Columns: not null })
                throw new InvalidDataException("设备历史格式无效。");
            days.Add(day);
        }
        return days;
    }

    public IReadOnlyList<DeviceReview> Recent()
    {
        if (!File.Exists(path)) return [];
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT policy FROM last_run WHERE id=1";
        if (cmd.ExecuteScalar() is not string policy) return [];
        return DeviceTimeline.Review(Read(policy, DateOnly.MinValue, DateOnly.MaxValue, CancellationToken.None))
            .OrderByDescending(r => r.Day.Date).ThenByDescending(r => r.Changes.Length)
            .ThenBy(r => r.Day.Device).ToList();
    }

    public void Save(string policy, IReadOnlyList<DeviceDay> days, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (days.Count == 0) return;
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO device_days_v1(policy,device,day,payload) VALUES($p,$d,$t,$v)
            ON CONFLICT(policy,device,day) DO UPDATE SET payload=excluded.payload
            """;
        cmd.Parameters.AddWithValue("$p", policy);
        var device = cmd.Parameters.Add("$d", SqliteType.Text);
        var date = cmd.Parameters.Add("$t", SqliteType.Integer);
        var payload = cmd.Parameters.Add("$v", SqliteType.Text);
        foreach (var day in days)
        {
            token.ThrowIfCancellationRequested();
            device.Value = day.Device.ToUpperInvariant();
            date.Value = day.Date.DayNumber;
            payload.Value = JsonSerializer.Serialize(day);
            cmd.ExecuteNonQuery();
        }
        token.ThrowIfCancellationRequested();
        cmd.Parameters.Clear();
        cmd.CommandText = "INSERT OR REPLACE INTO last_run(id,policy) VALUES(1,$p)";
        cmd.Parameters.AddWithValue("$p", policy);
        cmd.ExecuteNonQuery();
        transaction.Commit();
    }
}
