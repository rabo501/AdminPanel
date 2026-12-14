using System.Globalization;
using System.Text;
using AdminPanel.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

/// <summary>Zapis i odczyt rejestru zdarzeń z bazy SQLite.</summary>
public sealed class AuditLogService
{
    private readonly DatabaseInitializer _database;
    private readonly IConfiguration _configuration;
    private int _writesSinceTrim;

    public AuditLogService(DatabaseInitializer database, IConfiguration configuration)
    {
        _database = database;
        _configuration = configuration;
    }

    public async Task WriteAsync(
        string action,
        string? target = "",
        string status = "Informacja",
        string details = "",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        var limit = int.TryParse(_configuration["Audit:RecentEntriesLimit"], out var configuredLimit)
            ? Math.Clamp(configuredLimit, 50, 10000)
            : 500;

        var shouldTrim = Interlocked.Increment(ref _writesSinceTrim) % 20 == 0;

        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(
                _database.DatabasePath, cancellationToken: cancellationToken);

            await using var command = connection.CreateCommand();
            command.CommandText = shouldTrim
                ? """
                  INSERT INTO AuditEntries (TimestampUtc, UserName, Action, Target, Status, Details)
                  VALUES ($timestamp, $user, $action, $target, $status, $details);

                  DELETE FROM AuditEntries
                  WHERE Id <= COALESCE(
                      (SELECT Id FROM AuditEntries ORDER BY Id DESC LIMIT 1 OFFSET $limit),
                      0);
                  """
                : """
                  INSERT INTO AuditEntries (TimestampUtc, UserName, Action, Target, Status, Details)
                  VALUES ($timestamp, $user, $action, $target, $status, $details);
                  """;
            command.Parameters.AddWithValue("$timestamp", DateTime.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("$user", Environment.UserDomainName + "\\" + Environment.UserName);
            command.Parameters.AddWithValue("$action", action);
            command.Parameters.AddWithValue("$target", target ?? string.Empty);
            command.Parameters.AddWithValue("$status", status);
            command.Parameters.AddWithValue("$details", details ?? string.Empty);
            if (shouldTrim)
                command.Parameters.AddWithValue("$limit", limit);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _database.WriteLock.Release();
        }
    }

    public async Task<IReadOnlyList<AuditEntry>> GetRecentAsync(
        int? requestedLimit = null,
        CancellationToken cancellationToken = default)
    {
        var configuredLimit = int.TryParse(_configuration["Audit:RecentEntriesLimit"], out var value)
            ? value
            : 500;
        var limit = Math.Clamp(requestedLimit ?? configuredLimit, 1, 10000);

        await using var connection = await InputValidation.OpenSqliteConnectionAsync(
            _database.DatabasePath, SqliteOpenMode.ReadOnly, cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, TimestampUtc, UserName, Action, Target, Status, Details
            FROM AuditEntries
            ORDER BY Id DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        var entries = new List<AuditEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var timestamp = DateTime.Parse(
                reader.GetString(1),
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind);

            entries.Add(new AuditEntry(
                reader.GetInt64(0),
                timestamp,
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6)));
        }

        return entries;
    }

    public static string BuildCsv(IEnumerable<AuditEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", new[] { "Id", "Czas UTC", "Użytkownik", "Operacja", "Cel", "Status", "Szczegóły" }.Select(InputValidation.CsvEscape)));
        foreach (var entry in entries)
        {
            sb.AppendLine(string.Join(",", new[]
            {
                entry.Id.ToString(CultureInfo.InvariantCulture),
                entry.TimestampUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                entry.UserName,
                entry.Action,
                entry.Target,
                entry.Status,
                entry.Details
            }.Select(InputValidation.CsvEscape)));
        }
        return sb.ToString();
    }
}
