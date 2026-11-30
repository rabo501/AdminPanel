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

            CREATE TABLE IF NOT EXISTS DashboardSnapshotCache (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                Payload TEXT NOT NULL,
                RefreshedAtUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS ApplicationSettings (
                SettingKey TEXT PRIMARY KEY,
                SettingValue TEXT NOT NULL,
                UpdatedUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS TaskQueueItems (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                TaskType TEXT NOT NULL,
                Title TEXT NOT NULL,
                Target TEXT NOT NULL DEFAULT '',
                Status TEXT NOT NULL,
                Progress INTEGER NOT NULL DEFAULT 0,
                Message TEXT NOT NULL DEFAULT '',
                CreatedUtc TEXT NOT NULL,
                StartedUtc TEXT NULL,
                CompletedUtc TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_TaskQueueItems_CreatedUtc
                ON TaskQueueItems(CreatedUtc DESC);

            CREATE TABLE IF NOT EXISTS ScheduledWindowRuns (
                WindowId INTEGER NOT NULL,
                OccurrenceStart TEXT NOT NULL,
                TaskId INTEGER NULL,
                CreatedUtc TEXT NOT NULL,
                PRIMARY KEY (WindowId, OccurrenceStart)
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);

        // Migracja istniejącej bazy: automatyczne skanowanie jest domyślnie wyłączone
        // dla wszystkich wcześniej zdefiniowanych okien serwisowych.
        var hasScheduleScanColumn = false;
        await using (var columnsCommand = connection.CreateCommand())
        {
            columnsCommand.CommandText = "PRAGMA table_info(MaintenanceWindows);";
            await using var reader = await columnsCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                if (string.Equals(reader.GetString(1), "EnableScheduledUpdateScan", StringComparison.OrdinalIgnoreCase))
                    hasScheduleScanColumn = true;
        }

        if (!hasScheduleScanColumn)
        {
            await using var migration = connection.CreateCommand();
            migration.CommandText = "ALTER TABLE MaintenanceWindows ADD COLUMN EnableScheduledUpdateScan INTEGER NOT NULL DEFAULT 0;";
            await migration.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}