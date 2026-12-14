using AdminPanel.Models;
using Microsoft.Data.Sqlite;

namespace AdminPanel.Services;

/// <summary>Trwała historia migawek monitoringu do analizy zmian kondycji komputerów.</summary>
public sealed class MonitoringHistoryService
{
    private readonly DatabaseInitializer _database;

    public MonitoringHistoryService(DatabaseInitializer database) => _database = database;

    public async Task SaveAsync(IEnumerable<WorkstationMonitoringResult> results, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(results);
        var items = results.Where(x => !string.IsNullOrWhiteSpace(x.ComputerName)).ToArray();
        if (items.Length == 0) return;

        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(_database.DatabasePath, cancellationToken: cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS MonitoringHistory (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CollectedAtUtc TEXT NOT NULL,
                    ComputerName TEXT NOT NULL,
                    Success INTEGER NOT NULL,
                    CpuLoadPercent REAL NOT NULL,
                    MemoryUsedPercent REAL NOT NULL,
                    CriticalEvents24h INTEGER NOT NULL,
                    DiskSummary TEXT NOT NULL,
                    AlertSummary TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_MonitoringHistory_HostDate
                    ON MonitoringHistory(ComputerName, CollectedAtUtc DESC);
                INSERT INTO MonitoringHistory
                    (CollectedAtUtc, ComputerName, Success, CpuLoadPercent, MemoryUsedPercent, CriticalEvents24h, DiskSummary, AlertSummary)
                VALUES ($date, $host, $success, $cpu, $memory, $events, $disks, $alerts);
                """;
            var date = command.Parameters.Add("$date", SqliteType.Text);
            var host = command.Parameters.Add("$host", SqliteType.Text);
            var success = command.Parameters.Add("$success", SqliteType.Integer);
            var cpu = command.Parameters.Add("$cpu", SqliteType.Real);
            var memory = command.Parameters.Add("$memory", SqliteType.Real);
            var events = command.Parameters.Add("$events", SqliteType.Integer);
            var disks = command.Parameters.Add("$disks", SqliteType.Text);
            var alerts = command.Parameters.Add("$alerts", SqliteType.Text);
            var collected = DateTime.UtcNow.ToString("O");
            foreach (var item in items)
            {
                date.Value = collected;
                host.Value = item.ComputerName;
                success.Value = item.Success ? 1 : 0;
                cpu.Value = item.CpuLoadPercent;
                memory.Value = item.MemoryUsedPercent;
                events.Value = item.CriticalEvents24h;
                disks.Value = item.DiskSummary;
                alerts.Value = item.AlertSummary;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
        }
        finally { _database.WriteLock.Release(); }
    }

    public async Task<IReadOnlyList<MonitoringHistoryEntry>> GetRecentAsync(int limit = 500, string? computerName = null, CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 5000);
        await using var connection = await InputValidation.OpenSqliteConnectionAsync(_database.DatabasePath, SqliteOpenMode.ReadOnly, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, CollectedAtUtc, ComputerName, Success, CpuLoadPercent, MemoryUsedPercent,
                   CriticalEvents24h, DiskSummary, AlertSummary
            FROM MonitoringHistory
            WHERE ($host IS NULL OR lower(ComputerName) = lower($host))
            ORDER BY CollectedAtUtc DESC, Id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$host", string.IsNullOrWhiteSpace(computerName) ? DBNull.Value : computerName.Trim());
        command.Parameters.AddWithValue("$limit", limit);
        var items = new List<MonitoringHistoryEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            DateTime.TryParse(reader.GetString(1), out var collected);
            items.Add(new MonitoringHistoryEntry
            {
                Id = reader.GetInt64(0), CollectedAtUtc = DateTime.SpecifyKind(collected, DateTimeKind.Utc),
                ComputerName = reader.GetString(2), Success = reader.GetInt32(3) != 0,
                CpuLoadPercent = reader.GetDouble(4), MemoryUsedPercent = reader.GetDouble(5),
                CriticalEvents24h = reader.GetInt32(6), DiskSummary = reader.GetString(7), AlertSummary = reader.GetString(8)
            });
        }
        return items;
    }
}
