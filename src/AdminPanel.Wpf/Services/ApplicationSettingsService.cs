using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

/// <summary>Trwałe ustawienia aplikacji przechowywane lokalnie w SQLite.</summary>
public sealed class ApplicationSettingsService
{
    private readonly DatabaseInitializer _database;
    private readonly IConfiguration _configuration;

    public ApplicationSettingsService(DatabaseInitializer database, IConfiguration configuration)
    {
        _database = database;
        _configuration = configuration;
    }

    public string DomainController => _configuration["ActiveDirectory:DomainController"] ?? string.Empty;
    public string SearchBase => _configuration["ActiveDirectory:SearchBase"] ?? string.Empty;
    public int MaxConcurrentTasks => int.TryParse(_configuration["Application:DefaultMaxConcurrentRemoteTasks"], out var value)
        ? Math.Clamp(value, 1, 20) : 5;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT SettingKey, SettingValue FROM ApplicationSettings;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            _configuration[reader.GetString(0)] = reader.GetString(1);
    }

    public async Task SaveAsync(string domainController, string searchBase, int maxConcurrentTasks,
        CancellationToken cancellationToken = default)
    {
        if (maxConcurrentTasks is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentTasks), "Limit równoległości musi wynosić od 1 do 20.");
        domainController = (domainController ?? string.Empty).Trim();
        searchBase = (searchBase ?? string.Empty).Trim();

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();
        foreach (var pair in new Dictionary<string, string>
        {
            ["ActiveDirectory:DomainController"] = domainController,
            ["ActiveDirectory:SearchBase"] = searchBase,
            ["Application:DefaultMaxConcurrentRemoteTasks"] = maxConcurrentTasks.ToString(
                System.Globalization.CultureInfo.InvariantCulture)
        })
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO ApplicationSettings(SettingKey, SettingValue, UpdatedUtc)
                VALUES($key, $value, $updated)
                ON CONFLICT(SettingKey) DO UPDATE SET
                    SettingValue=excluded.SettingValue, UpdatedUtc=excluded.UpdatedUtc;
                """;
            command.Parameters.AddWithValue("$key", pair.Key);
            command.Parameters.AddWithValue("$value", pair.Value);
            command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        transaction.Commit();
        foreach (var pair in new Dictionary<string, string>
        {
            ["ActiveDirectory:DomainController"] = domainController,
            ["ActiveDirectory:SearchBase"] = searchBase,
            ["Application:DefaultMaxConcurrentRemoteTasks"] = maxConcurrentTasks.ToString(
                System.Globalization.CultureInfo.InvariantCulture)
        })
            _configuration[pair.Key] = pair.Value;
    }

    private SqliteConnection CreateConnection() => new(
        new SqliteConnectionStringBuilder { DataSource = _database.DatabasePath, Cache = SqliteCacheMode.Shared }.ToString());
}
