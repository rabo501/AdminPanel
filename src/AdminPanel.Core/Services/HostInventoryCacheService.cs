using System.Globalization;
using System.Text.Json;
using AdminPanel.Models;
using Microsoft.Data.Sqlite;

namespace AdminPanel.Services;

/// <summary>Lokalna pamięć podręczna ostatniej inwentaryzacji stacji roboczych i serwerów.</summary>
public sealed class HostInventoryCacheService
{
    private readonly DatabaseInitializer _database;

    public HostInventoryCacheService(DatabaseInitializer database)
    {
        _database = database;
    }

    public async Task SaveWorkstationAsync(WorkstationInventory inventory, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        await SaveWorkstationsBatchAsync([inventory], cancellationToken);
    }

    public async Task SaveWorkstationsBatchAsync(
        IEnumerable<WorkstationInventory> inventories,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inventories);
        var entries = inventories
            .Where(x => x is not null && !string.IsNullOrWhiteSpace(x.ComputerName))
            .Select(x =>
            {
                x.ScannedAtLocal ??= DateTime.Now;
                return (
                    Name: x.ComputerName.Trim(),
                    IsServer: false,
                    Mac: x.MacAddresses ?? string.Empty,
                    Payload: JsonSerializer.Serialize(x, AdminPanelJson.Options));
            })
            .ToArray();

        if (entries.Length == 0)
            return;

        await UpsertBatchAsync(entries, cancellationToken);
    }

    public async Task SaveServerAsync(ServerHealthSnapshot health, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(health);
        await SaveServersBatchAsync([health], cancellationToken);
    }

    public async Task SaveServersBatchAsync(
        IEnumerable<ServerHealthSnapshot> servers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(servers);
        var entries = servers
            .Where(x => x is not null && !string.IsNullOrWhiteSpace(x.ComputerName))
            .Select(x =>
            {
                x.ScannedAtLocal ??= DateTime.Now;
                return (
                    Name: x.ComputerName.Trim(),
                    IsServer: true,
                    Mac: x.MacAddresses ?? string.Empty,
                    Payload: JsonSerializer.Serialize(x, AdminPanelJson.Options));
            })
            .ToArray();

        if (entries.Length == 0)
            return;

        await UpsertBatchAsync(entries, cancellationToken);
    }

    private async Task UpsertBatchAsync(
        IReadOnlyList<(string Name, bool IsServer, string Mac, string Payload)> entries,
        CancellationToken cancellationToken)
    {
        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(
                _database.DatabasePath, cancellationToken: cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                INSERT INTO HostInventoryCache (ComputerName, IsServer, MacAddresses, Payload, ScannedAtUtc)
                VALUES ($name, $isServer, $mac, $payload, $scanned)
                ON CONFLICT(ComputerName) DO UPDATE SET
                    IsServer = excluded.IsServer,
                    MacAddresses = CASE WHEN excluded.MacAddresses <> '' THEN excluded.MacAddresses ELSE HostInventoryCache.MacAddresses END,
                    Payload = excluded.Payload,
                    ScannedAtUtc = excluded.ScannedAtUtc;
                """;

            var pName = command.Parameters.Add("$name", SqliteType.Text);
            var pIsServer = command.Parameters.Add("$isServer", SqliteType.Integer);
            var pMac = command.Parameters.Add("$mac", SqliteType.Text);
            var pPayload = command.Parameters.Add("$payload", SqliteType.Text);
            var pScanned = command.Parameters.Add("$scanned", SqliteType.Text);
            var scannedUtc = DateTime.UtcNow.ToString("O");

            foreach (var entry in entries)
            {
                pName.Value = entry.Name;
                pIsServer.Value = entry.IsServer ? 1 : 0;
                pMac.Value = entry.Mac;
                pPayload.Value = entry.Payload;
                pScanned.Value = scannedUtc;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            _database.WriteLock.Release();
        }
    }

    public async Task<Dictionary<string, WorkstationInventory>> LoadWorkstationsAsync(CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, WorkstationInventory>(StringComparer.OrdinalIgnoreCase);
        await using var connection = await InputValidation.OpenSqliteConnectionAsync(
            _database.DatabasePath, SqliteOpenMode.ReadOnly, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ComputerName, Payload, ScannedAtUtc FROM HostInventoryCache WHERE IsServer = 0;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var item = JsonSerializer.Deserialize<WorkstationInventory>(reader.GetString(1), AdminPanelJson.Options);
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
        await using var connection = await InputValidation.OpenSqliteConnectionAsync(
            _database.DatabasePath, SqliteOpenMode.ReadOnly, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ComputerName, Payload, ScannedAtUtc FROM HostInventoryCache WHERE IsServer = 1;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var item = JsonSerializer.Deserialize<ServerHealthSnapshot>(reader.GetString(1), AdminPanelJson.Options);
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
        await using var connection = await InputValidation.OpenSqliteConnectionAsync(
            _database.DatabasePath, SqliteOpenMode.ReadOnly, cancellationToken);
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
