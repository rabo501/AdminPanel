using System.Text.Json;
using AdminPanel.Models;
using Microsoft.Data.Sqlite;

namespace AdminPanel.Services;

/// <summary>
/// Trwały lokalny snapshot pulpitu. Odczyt nie wykonuje żadnych operacji sieciowych.
/// </summary>
public sealed class DashboardCacheService
{
    private readonly DatabaseInitializer _database;

    public DashboardCacheService(DatabaseInitializer database)
    {
        _database = database;
    }

    public async Task SaveAsync(DashboardSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var payload = JsonSerializer.Serialize(snapshot, AdminPanelJson.Options);

        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(
                _database.DatabasePath, cancellationToken: cancellationToken);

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
        finally
        {
            _database.WriteLock.Release();
        }
    }

    public async Task<DashboardSnapshot?> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await InputValidation.OpenSqliteConnectionAsync(
            _database.DatabasePath, SqliteOpenMode.ReadOnly, cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Payload FROM DashboardSnapshotCache WHERE Id = 1;";
        var payload = await command.ExecuteScalarAsync(cancellationToken);
        if (payload is not string json || string.IsNullOrWhiteSpace(json))
            return null;

        return JsonSerializer.Deserialize<DashboardSnapshot>(json, AdminPanelJson.Options);
    }
}
