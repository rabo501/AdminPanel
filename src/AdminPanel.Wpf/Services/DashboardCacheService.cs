using System.Text.Json;
using AdminPanel.Models;
using Microsoft.Data.Sqlite;

namespace AdminPanel.Services;

/// <summary>
/// Trwały lokalny snapshot pulpitu. Odczyt nie wykonuje żadnych operacji sieciowych.
/// </summary>
public sealed class DashboardCacheService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly DatabaseInitializer _database;

    public DashboardCacheService(DatabaseInitializer database)
    {
        _database = database;
    }

    private SqliteConnection CreateConnection()
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _database.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        };
        return new SqliteConnection(builder.ToString());
    }

    public async Task SaveAsync(DashboardSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var payload = JsonSerializer.Serialize(snapshot, JsonOptions);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO DashboardSnapshotCache (Id, Payload, RefreshedAtUtc)
            VALUES (1, $payload, $refreshed)
            ON CONFLICT(Id) DO UPDATE SET
                Payload = excluded.Payload,
                RefreshedAtUtc = excluded.RefreshedAtUtc;
            """;
        command.Parameters.AddWithValue("$payload", payload);
        command.Parameters.AddWithValue("$refreshed", snapshot.RefreshedAt.ToUniversalTime().ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<DashboardSnapshot?> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Payload FROM DashboardSnapshotCache WHERE Id = 1;";
        var payload = await command.ExecuteScalarAsync(cancellationToken);
        if (payload is not string json || string.IsNullOrWhiteSpace(json))
            return null;

        return JsonSerializer.Deserialize<DashboardSnapshot>(json, JsonOptions);
    }
}
