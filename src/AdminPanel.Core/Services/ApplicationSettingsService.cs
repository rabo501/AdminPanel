using System.Globalization;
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
    public string ServerOuFilter => _configuration["ActiveDirectory:ServerOuFilter"] ?? string.Empty;
    public string DisabledUsersOu => _configuration["ActiveDirectory:DisabledUsersOu"] ?? string.Empty;
    public int MaxConcurrentTasks => int.TryParse(_configuration["Application:DefaultMaxConcurrentRemoteTasks"], out var value)
        ? Math.Clamp(value, 1, 20)
        : 5;
    public int DiskWarningThresholdPercent => int.TryParse(_configuration["Alerts:DiskWarningThresholdPercent"], out var value)
        ? Math.Clamp(value, 5, 50)
        : 15;
    public int CertificateExpiryDays => int.TryParse(_configuration["Alerts:CertificateExpiryDays"], out var value)
        ? Math.Clamp(value, 7, 180)
        : 30;
    public int InactiveAccountDays => int.TryParse(_configuration["Alerts:InactiveAccountDays"], out var value)
        ? Math.Clamp(value, 14, 365)
        : 90;
    public bool ReadOnlyMode => OperationModeGuard.IsReadOnly(_configuration);
    public string RemoteDesktopClientPath => string.IsNullOrWhiteSpace(_configuration["Tools:RemoteDesktopClientPath"])
        ? "mstsc.exe"
        : _configuration["Tools:RemoteDesktopClientPath"]!;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await InputValidation.OpenSqliteConnectionAsync(
            _database.DatabasePath, SqliteOpenMode.ReadOnly, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT SettingKey, SettingValue FROM ApplicationSettings;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            _configuration[reader.GetString(0)] = reader.GetString(1);
    }

    public Task SaveAsync(
        string domainController,
        string searchBase,
        int maxConcurrentTasks,
        CancellationToken cancellationToken = default)
        => SaveAsync(
            domainController,
            searchBase,
            maxConcurrentTasks,
            ServerOuFilter,
            DisabledUsersOu,
            DiskWarningThresholdPercent,
            CertificateExpiryDays,
            InactiveAccountDays,
            RemoteDesktopClientPath,
            ReadOnlyMode,
            cancellationToken);

    public async Task SaveAsync(
        string domainController,
        string searchBase,
        int maxConcurrentTasks,
        string serverOuFilter,
        string disabledUsersOu,
        int diskWarningThresholdPercent,
        int certificateExpiryDays,
        int inactiveAccountDays,
        string remoteDesktopClientPath,
        bool readOnlyMode = false,
        CancellationToken cancellationToken = default)
    {
        if (maxConcurrentTasks is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentTasks), "Limit równoległości musi wynosić od 1 do 20.");
        if (diskWarningThresholdPercent is < 5 or > 50)
            throw new ArgumentOutOfRangeException(nameof(diskWarningThresholdPercent), "Próg ostrzegawczy dysku musi wynosić od 5% do 50%.");
        if (certificateExpiryDays is < 7 or > 180)
            throw new ArgumentOutOfRangeException(nameof(certificateExpiryDays), "Okres ostrzegania o certyfikatach musi wynosić 7–180 dni.");
        if (inactiveAccountDays is < 14 or > 365)
            throw new ArgumentOutOfRangeException(nameof(inactiveAccountDays), "Próg nieaktywności kont musi wynosić 14–365 dni.");

        var validatedDc = InputValidation.ValidateOptionalDomainController(domainController, nameof(domainController));
        var validatedSearchBase = InputValidation.ValidateOptionalDistinguishedName(searchBase, nameof(searchBase));
        var validatedServerOuFilter = InputValidation.ValidateSingleLineText(serverOuFilter, 512, nameof(serverOuFilter));
        var validatedDisabledUsersOu = InputValidation.ValidateOptionalDistinguishedName(disabledUsersOu, nameof(disabledUsersOu), requireOuPrefix: true);
        var validatedRdpPath = InputValidation.ValidateRemoteDesktopClientPath(remoteDesktopClientPath);

        var values = new Dictionary<string, string>
        {
            ["ActiveDirectory:DomainController"] = validatedDc,
            ["ActiveDirectory:SearchBase"] = validatedSearchBase,
            ["ActiveDirectory:ServerOuFilter"] = validatedServerOuFilter,
            ["ActiveDirectory:DisabledUsersOu"] = validatedDisabledUsersOu,
            ["Application:DefaultMaxConcurrentRemoteTasks"] = maxConcurrentTasks.ToString(CultureInfo.InvariantCulture),
            ["Alerts:DiskWarningThresholdPercent"] = diskWarningThresholdPercent.ToString(CultureInfo.InvariantCulture),
            ["Alerts:CertificateExpiryDays"] = certificateExpiryDays.ToString(CultureInfo.InvariantCulture),
            ["Alerts:InactiveAccountDays"] = inactiveAccountDays.ToString(CultureInfo.InvariantCulture),
            ["Tools:RemoteDesktopClientPath"] = validatedRdpPath,
            ["Application:ReadOnlyMode"] = readOnlyMode.ToString(CultureInfo.InvariantCulture)
        };

        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(
                _database.DatabasePath, cancellationToken: cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                INSERT INTO ApplicationSettings(SettingKey, SettingValue, UpdatedUtc)
                VALUES($key, $value, $updated)
                ON CONFLICT(SettingKey) DO UPDATE SET
                    SettingValue=excluded.SettingValue, UpdatedUtc=excluded.UpdatedUtc;
                """;
            var pKey = command.Parameters.Add("$key", SqliteType.Text);
            var pValue = command.Parameters.Add("$value", SqliteType.Text);
            var pUpdated = command.Parameters.Add("$updated", SqliteType.Text);
            pUpdated.Value = DateTime.UtcNow.ToString("O");

            foreach (var pair in values)
            {
                pKey.Value = pair.Key;
                pValue.Value = pair.Value;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            _database.WriteLock.Release();
        }

        foreach (var pair in values)
            _configuration[pair.Key] = pair.Value;
    }
}
