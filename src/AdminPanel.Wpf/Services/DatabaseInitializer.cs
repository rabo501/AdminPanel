using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

/// <summary>Tworzy lokalną bazę danych i utrzymuje wymagany schemat.</summary>
public sealed class DatabaseInitializer
{
    public string DatabasePath { get; }

    public DatabaseInitializer(IConfiguration configuration)
    {
        var fileName = configuration["Storage:DatabaseFileName"];
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = "AdminPanel.db";

        if (Path.GetFileName(fileName) != fileName)
            throw new InvalidOperationException("Nazwa pliku bazy danych nie może zawierać ścieżki.");

        var dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AdminPanel");

        Directory.CreateDirectory(dataDirectory);
        DatabasePath = Path.Combine(dataDirectory, fileName);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        };

        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS AuditEntries (
                Id           INTEGER PRIMARY KEY AUTOINCREMENT,
                TimestampUtc TEXT NOT NULL,
                UserName     TEXT NOT NULL,
                Action       TEXT NOT NULL,
                Target       TEXT NOT NULL DEFAULT '',
                Status       TEXT NOT NULL,
                Details      TEXT NOT NULL DEFAULT ''
            );

            CREATE INDEX IF NOT EXISTS IX_AuditEntries_TimestampUtc
                ON AuditEntries(TimestampUtc DESC);

            CREATE INDEX IF NOT EXISTS IX_AuditEntries_UserName
                ON AuditEntries(UserName);

            CREATE TABLE IF NOT EXISTS MaintenanceWindows (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                StartLocal TEXT NOT NULL,
                DurationMinutes INTEGER NOT NULL,
                Recurrence TEXT NOT NULL,
                Scope TEXT NOT NULL DEFAULT '',
                Notes TEXT NOT NULL DEFAULT '',
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                CreatedUtc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_MaintenanceWindows_StartLocal
                ON MaintenanceWindows(StartLocal);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}