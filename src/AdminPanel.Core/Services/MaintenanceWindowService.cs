using System.Globalization;
using AdminPanel.Models;
using Microsoft.Data.Sqlite;

namespace AdminPanel.Services;

/// <summary>Trwały rejestr okien serwisowych w lokalnej bazie AdminPanel.</summary>
public sealed class MaintenanceWindowService
{
    private readonly DatabaseInitializer _database;
    private readonly AuditLogService _audit;

    public MaintenanceWindowService(DatabaseInitializer database, AuditLogService audit)
    {
        _database = database;
        _audit = audit;
    }

    public async Task<IReadOnlyList<MaintenanceWindow>> GetAllAsync(CancellationToken ct = default)
    {
        await using var connection = await InputValidation.OpenSqliteConnectionAsync(
            _database.DatabasePath, SqliteOpenMode.ReadOnly, ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, StartLocal, DurationMinutes, Recurrence, Scope, Notes, IsEnabled, EnableScheduledUpdateScan FROM MaintenanceWindows ORDER BY StartLocal;";
        var items = new List<MaintenanceWindow>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            items.Add(new MaintenanceWindow
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                StartLocal = DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
                DurationMinutes = reader.GetInt32(3),
                Recurrence = reader.GetString(4),
                Scope = reader.GetString(5),
                Notes = reader.GetString(6),
                IsEnabled = reader.GetInt32(7) == 1,
                EnableScheduledUpdateScan = reader.GetInt32(8) == 1
            });
        }
        return items;
    }

    public async Task SaveAsync(MaintenanceWindow item, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(item.Name);
        if (item.DurationMinutes is < 15 or > 1440)
            throw new ArgumentOutOfRangeException(nameof(item.DurationMinutes), "Czas okna musi wynosić od 15 do 1440 minut.");
        if (item.Recurrence is not ("Jednorazowo" or "Codziennie" or "Co tydzień"))
            throw new ArgumentException("Nieprawidłowy typ powtarzania.");

        var isNew = item.Id == 0;
        await _database.WriteLock.WaitAsync(ct);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(
                _database.DatabasePath, cancellationToken: ct);
            await using var command = connection.CreateCommand();
            command.CommandText = isNew
                ? "INSERT INTO MaintenanceWindows (Name, StartLocal, DurationMinutes, Recurrence, Scope, Notes, IsEnabled, EnableScheduledUpdateScan, CreatedUtc) VALUES ($name,$start,$duration,$recurrence,$scope,$notes,$enabled,$scan,$created);"
                : "UPDATE MaintenanceWindows SET Name=$name, StartLocal=$start, DurationMinutes=$duration, Recurrence=$recurrence, Scope=$scope, Notes=$notes, IsEnabled=$enabled, EnableScheduledUpdateScan=$scan WHERE Id=$id;";
            command.Parameters.AddWithValue("$name", item.Name.Trim());
            command.Parameters.AddWithValue("$start", item.StartLocal.ToString("O"));
            command.Parameters.AddWithValue("$duration", item.DurationMinutes);
            command.Parameters.AddWithValue("$recurrence", item.Recurrence);
            command.Parameters.AddWithValue("$scope", item.Scope);
            command.Parameters.AddWithValue("$notes", item.Notes ?? string.Empty);
            command.Parameters.AddWithValue("$enabled", item.IsEnabled ? 1 : 0);
            command.Parameters.AddWithValue("$scan", item.EnableScheduledUpdateScan ? 1 : 0);
            if (isNew) command.Parameters.AddWithValue("$created", DateTime.UtcNow.ToString("O"));
            else command.Parameters.AddWithValue("$id", item.Id);
            await command.ExecuteNonQueryAsync(ct);

            if (isNew)
            {
                await using var idCommand = connection.CreateCommand();
                idCommand.CommandText = "SELECT last_insert_rowid();";
                item.Id = (long)(await idCommand.ExecuteScalarAsync(ct) ?? 0L);
            }
        }
        finally
        {
            _database.WriteLock.Release();
        }

        await _audit.WriteAsync(
            isNew ? "Utworzenie okna serwisowego" : "Zmiana okna serwisowego",
            item.Name,
            "Zapisano",
            $"Początek: {item.StartLocal:O}; czas: {item.DurationMinutes} min; powtarzanie: {item.Recurrence}; zakres: {item.Scope}; aktywne: {item.IsEnabled}; automatyczne skanowanie: {item.EnableScheduledUpdateScan}.",
            CancellationToken.None);
    }

    public async Task DeleteAsync(long id, CancellationToken ct = default)
    {
        await _database.WriteLock.WaitAsync(ct);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(
                _database.DatabasePath, cancellationToken: ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM MaintenanceWindows WHERE Id=$id;";
            command.Parameters.AddWithValue("$id", id);
            await command.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            _database.WriteLock.Release();
        }

        await _audit.WriteAsync("Usunięcie okna serwisowego", id.ToString(CultureInfo.InvariantCulture), "Usunięto", "Usunięto definicję okna serwisowego.", CancellationToken.None);
    }
}
