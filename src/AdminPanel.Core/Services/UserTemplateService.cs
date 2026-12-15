using System.Globalization;
using AdminPanel.Models;
using Microsoft.Data.Sqlite;

namespace AdminPanel.Services;

/// <summary>Przechowuje szablony onboardingu użytkowników AD w SQLite.</summary>
public sealed class UserTemplateService
{
    private readonly DatabaseInitializer _database;

    public UserTemplateService(DatabaseInitializer database)
    {
        _database = database;
    }

    public async Task<IReadOnlyList<UserTemplate>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var items = new List<UserTemplate>();
        await using var connection = await InputValidation.OpenSqliteConnectionAsync(
            _database.DatabasePath, SqliteOpenMode.ReadOnly, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Name, Department, Title, Office, Company, TargetOu, GroupsCsv, Description, CreatedUtc
            FROM UserTemplates
            ORDER BY Name;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(new UserTemplate
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                Department = reader.GetString(2),
                Title = reader.GetString(3),
                Office = reader.GetString(4),
                Company = reader.GetString(5),
                TargetOu = reader.GetString(6),
                GroupsCsv = reader.GetString(7),
                Description = reader.GetString(8),
                CreatedUtc = DateTime.TryParse(reader.GetString(9), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
                    ? dt
                    : DateTime.UtcNow
            });
        }
        return items;
    }

    public async Task SaveAsync(UserTemplate template, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(template.Name);
        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(
                _database.DatabasePath, cancellationToken: cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO UserTemplates (Name, Department, Title, Office, Company, TargetOu, GroupsCsv, Description, CreatedUtc)
                VALUES ($name, $dept, $title, $office, $company, $ou, $groups, $desc, $created)
                ON CONFLICT(Name) DO UPDATE SET
                    Department = excluded.Department,
                    Title = excluded.Title,
                    Office = excluded.Office,
                    Company = excluded.Company,
                    TargetOu = excluded.TargetOu,
                    GroupsCsv = excluded.GroupsCsv,
                    Description = excluded.Description;
                """;
            command.Parameters.AddWithValue("$name", template.Name.Trim());
            command.Parameters.AddWithValue("$dept", template.Department ?? string.Empty);
            command.Parameters.AddWithValue("$title", template.Title ?? string.Empty);
            command.Parameters.AddWithValue("$office", template.Office ?? string.Empty);
            command.Parameters.AddWithValue("$company", template.Company ?? string.Empty);
            command.Parameters.AddWithValue("$ou", template.TargetOu ?? string.Empty);
            command.Parameters.AddWithValue("$groups", template.GroupsCsv ?? string.Empty);
            command.Parameters.AddWithValue("$desc", template.Description ?? string.Empty);
            command.Parameters.AddWithValue("$created", DateTime.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _database.WriteLock.Release();
        }
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(
                _database.DatabasePath, cancellationToken: cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM UserTemplates WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", id);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _database.WriteLock.Release();
        }
    }
}
