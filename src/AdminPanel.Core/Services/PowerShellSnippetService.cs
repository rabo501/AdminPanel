using System.Globalization;
using AdminPanel.Models;
using Microsoft.Data.Sqlite;

namespace AdminPanel.Services;

/// <summary>Zarządza biblioteką wbudowanych i własnych skryptów PowerShell w SQLite.</summary>
public sealed class PowerShellSnippetService
{
    private readonly DatabaseInitializer _database;

    public PowerShellSnippetService(DatabaseInitializer database)
    {
        _database = database;
    }

    public async Task<IReadOnlyList<PowerShellSnippet>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var items = new List<PowerShellSnippet>();
        await using var connection = await InputValidation.OpenSqliteConnectionAsync(
            _database.DatabasePath, SqliteOpenMode.ReadOnly, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, Name, Category, Description, ScriptBody, IsBuiltIn, UpdatedUtc
            FROM PowerShellSnippets
            ORDER BY IsBuiltIn DESC, Category, Name;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(new PowerShellSnippet
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                Category = reader.GetString(2),
                Description = reader.GetString(3),
                ScriptBody = reader.GetString(4),
                IsBuiltIn = reader.GetInt32(5) == 1,
                UpdatedUtc = DateTime.TryParse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
                    ? dt
                    : DateTime.UtcNow
            });
        }
        return items;
    }

    public async Task SaveAsync(PowerShellSnippet snippet, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snippet.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(snippet.ScriptBody);

        var trimmedName = snippet.Name.Trim();
        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(
                _database.DatabasePath, cancellationToken: cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO PowerShellSnippets (Name, Category, Description, ScriptBody, IsBuiltIn, UpdatedUtc)
                VALUES ($name, $cat, $desc, $body, 0, $updated)
                ON CONFLICT(Name) DO UPDATE SET
                    Category = excluded.Category,
                    Description = excluded.Description,
                    ScriptBody = excluded.ScriptBody,
                    UpdatedUtc = excluded.UpdatedUtc
                WHERE PowerShellSnippets.IsBuiltIn = 0;
                """;
            command.Parameters.AddWithValue("$name", trimmedName);
            command.Parameters.AddWithValue("$cat", string.IsNullOrWhiteSpace(snippet.Category) ? "Własne" : snippet.Category.Trim());
            command.Parameters.AddWithValue("$desc", (snippet.Description ?? string.Empty).Trim());
            command.Parameters.AddWithValue("$body", snippet.ScriptBody);
            command.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
            var affected = await command.ExecuteNonQueryAsync(cancellationToken);
            if (affected == 0)
                throw new InvalidOperationException($"Nie można nadpisać wbudowanego skryptu „{trimmedName}”. Użyj innej nazwy.");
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
            command.CommandText = "DELETE FROM PowerShellSnippets WHERE Id = $id AND IsBuiltIn = 0;";
            command.Parameters.AddWithValue("$id", id);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _database.WriteLock.Release();
        }
    }
}
