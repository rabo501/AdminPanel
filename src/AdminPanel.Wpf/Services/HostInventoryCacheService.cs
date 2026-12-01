using System.Globalization;
using System.Text.Json;
using AdminPanel.Models;
using Microsoft.Data.Sqlite;

namespace AdminPanel.Services;

/// <summary>Lokalna pamięć podręczna ostatniej inwentaryzacji stacji roboczych i serwerów.</summary>
public sealed class HostInventoryCacheService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly DatabaseInitializer _database;

    public HostInventoryCacheService(DatabaseInitializer database)
    {
        _database = database;
    }

    private SqliteConnection CreateConnection() => new(
        new SqliteConnectionStringBuilder
        {
            DataSource = _database.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString());

    public async Task SaveWorkstationAsync(WorkstationInventory inventory, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        if (string.IsNullOrWhiteSpace(inventory.ComputerName))
            return;

        inventory.ScannedAtLocal ??= DateTime.Now;
        var payload = JsonSerializer.Serialize(inventory, JsonOptions);
        await UpsertAsync(inventory.ComputerName, false, inventory.MacAddresses, payload, cancellationToken);
    }

    public async Task SaveServerAsync(ServerHealthSnapshot health, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(health);
        if (string.IsNullOrWhiteSpace(health.ComputerName))
            return;

        health.ScannedAtLocal ??= DateTime.Now;
        var payload = JsonSerializer.Serialize(health, JsonOptions);
        await UpsertAsync(health.ComputerName, true, health.MacAddresses, payload, cancellationToken);
    }

    private async Task UpsertAsync(
        string computerName,
        bool isServer,
        string macAddresses,
        string payload,
        CancellationToken cancellationToken)
    {
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO HostInventoryCache (ComputerName, IsServer, MacAddresses, Payload, ScannedAtUtc)
            VALUES ($name, $isServer, $mac, $payload, $scanned)
            ON CONFLICT(ComputerName) DO UPDATE SET
                IsServer = excluded.IsServer,
                MacAddresses = CASE WHEN excluded.MacAddresses <> '' THEN excluded.MacAddresses ELSE HostInventoryCache.MacAddresses END,
                Payload = excluded.Payload,
                ScannedAtUtc = excluded.ScannedAtUtc;
            """;
        command.Parameters.AddWithValue("$name", computerName.Trim());
        command.Parameters.AddWithValue("$isServer", isServer ? 1 : 0);
        command.Parameters.AddWithValue("$mac", macAddresses ?? string.Empty);
        command.Parameters.AddWithValue("$payload", payload);
        command.Parameters.AddWithValue("$scanned", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<Dictionary<string, WorkstationInventory>> LoadWorkstationsAsync(CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, WorkstationInventory>(StringComparer.OrdinalIgnoreCase);
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ComputerName, Payload, ScannedAtUtc FROM HostInventoryCache WHERE IsServer = 0;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var item = JsonSerializer.Deserialize<WorkstationInventory>(reader.GetString(1), JsonOptions);
            if (item is null) continue;
            if (DateTime.TryParse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utc))
                item.ScannedAtLocal ??= utc.ToLocalTime();
            result[reader.GetString(0)] = item;
        }
        return result;
    }

    public async Task<Dictionary<string, ServerHealthSnapshot>> LoadServersAsync(CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, ServerHealthSnapshot>(StringComparer.OrdinalIgnoreCase);
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ComputerName, Payload, ScannedAtUtc FROM HostInventoryCache WHERE IsServer = 1;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var item = JsonSerializer.Deserialize<ServerHealthSnapshot>(reader.GetString(1), JsonOptions);
            if (item is null) continue;
            if (DateTime.TryParse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utc))
                item.ScannedAtLocal ??= utc.ToLocalTime();
            result[reader.GetString(0)] = item;
        }
        return result;
    }

    public async Task<string?> GetMacAddressesAsync(string computerName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(computerName)) return null;
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MacAddresses FROM HostInventoryCache WHERE lower(ComputerName) = lower($name);";
        command.Parameters.AddWithValue("$name", computerName.Trim());
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value as string;
    }

    public async Task<IReadOnlyList<string>> FindHostsByUserAsync(string samAccountName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(samAccountName)) return [];
        var matches = new List<string>();
        var workstations = await LoadWorkstationsAsync(cancellationToken);
        foreach (var kv in workstations)
        {
            if (kv.Value.CurrentUser.Contains(samAccountName, StringComparison.OrdinalIgnoreCase))
                matches.Add($"{kv.Key} (stacja, ostatnie skanowanie: {kv.Value.ScannedAtDisplay})");
        }
        var servers = await LoadServersAsync(cancellationToken);
        foreach (var kv in servers)
        {
            if (kv.Value.ActiveRdpSessions.Any(s => s.UserName.Equals(samAccountName, StringComparison.OrdinalIgnoreCase)))
                matches.Add($"{kv.Key} (serwer RDP, ostatnie skanowanie: {kv.Value.ScannedAtDisplay})");
        }
        return matches;
    }
}
