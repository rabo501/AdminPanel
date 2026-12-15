using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

/// <summary>Tworzy lokalną bazę danych i utrzymuje wymagany schemat.</summary>
public sealed class DatabaseInitializer
{
    public string DatabasePath { get; }
    public SemaphoreSlim WriteLock { get; } = new(1, 1);

    internal DatabaseInitializer(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);
        DatabasePath = databasePath;
    }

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
        await using var connection = await InputValidation.OpenSqliteConnectionAsync(DatabasePath, cancellationToken: cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA busy_timeout = 5000;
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
                Id                        INTEGER PRIMARY KEY AUTOINCREMENT,
                Name                      TEXT NOT NULL,
                StartLocal                TEXT NOT NULL,
                DurationMinutes           INTEGER NOT NULL,
                Recurrence                TEXT NOT NULL,
                Scope                     TEXT NOT NULL,
                Notes                     TEXT NOT NULL DEFAULT '',
                IsEnabled                 INTEGER NOT NULL DEFAULT 1,
                EnableScheduledUpdateScan INTEGER NOT NULL DEFAULT 0,
                CreatedUtc                TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS DashboardSnapshotCache (
                Id             INTEGER PRIMARY KEY CHECK (Id = 1),
                Payload        TEXT NOT NULL,
                RefreshedAtUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS ApplicationSettings (
                SettingKey   TEXT PRIMARY KEY,
                SettingValue TEXT NOT NULL,
                UpdatedUtc   TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS TaskQueueItems (
                Id           INTEGER PRIMARY KEY AUTOINCREMENT,
                TaskType     TEXT NOT NULL,
                Title        TEXT NOT NULL,
                Target       TEXT NOT NULL DEFAULT '',
                Status       TEXT NOT NULL,
                Progress     INTEGER NOT NULL DEFAULT 0,
                Message      TEXT NOT NULL DEFAULT '',
                CreatedUtc   TEXT NOT NULL,
                StartedUtc   TEXT NULL,
                CompletedUtc TEXT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_TaskQueueItems_CreatedUtc
                ON TaskQueueItems(CreatedUtc DESC);

            CREATE TABLE IF NOT EXISTS ScheduledWindowRuns (
                WindowId        INTEGER NOT NULL,
                OccurrenceStart TEXT NOT NULL,
                TaskId          INTEGER NULL,
                CreatedUtc      TEXT NOT NULL,
                PRIMARY KEY (WindowId, OccurrenceStart)
            );

            CREATE TABLE IF NOT EXISTS HostInventoryCache (
                ComputerName TEXT PRIMARY KEY,
                IsServer     INTEGER NOT NULL DEFAULT 0,
                MacAddresses TEXT NOT NULL DEFAULT '',
                Payload      TEXT NOT NULL,
                ScannedAtUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS PowerShellSnippets (
                Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                Name        TEXT NOT NULL UNIQUE,
                Category    TEXT NOT NULL DEFAULT 'Ogólne',
                Description TEXT NOT NULL DEFAULT '',
                ScriptBody  TEXT NOT NULL,
                IsBuiltIn   INTEGER NOT NULL DEFAULT 0,
                UpdatedUtc  TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS UserTemplates (
                Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                Name        TEXT NOT NULL UNIQUE,
                Department  TEXT NOT NULL DEFAULT '',
                Title       TEXT NOT NULL DEFAULT '',
                Office      TEXT NOT NULL DEFAULT '',
                Company     TEXT NOT NULL DEFAULT '',
                TargetOu    TEXT NOT NULL DEFAULT '',
                GroupsCsv   TEXT NOT NULL DEFAULT '',
                Description TEXT NOT NULL DEFAULT '',
                CreatedUtc  TEXT NOT NULL
            );
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);

        var hasScheduleScanColumn = false;
        await using (var columnsCommand = connection.CreateCommand())
        {
            columnsCommand.CommandText = "PRAGMA table_info(MaintenanceWindows);";
            await using var reader = await columnsCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (string.Equals(reader.GetString(1), "EnableScheduledUpdateScan", StringComparison.OrdinalIgnoreCase))
                    hasScheduleScanColumn = true;
            }
        }

        if (!hasScheduleScanColumn)
        {
            await using var migration = connection.CreateCommand();
            migration.CommandText = "ALTER TABLE MaintenanceWindows ADD COLUMN EnableScheduledUpdateScan INTEGER NOT NULL DEFAULT 0;";
            await migration.ExecuteNonQueryAsync(cancellationToken);
        }

        await SeedDefaultSnippetsAsync(connection, cancellationToken);
    }

    private static async Task SeedDefaultSnippetsAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var countCmd = connection.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM PowerShellSnippets;";
        var count = Convert.ToInt64(await countCmd.ExecuteScalarAsync(cancellationToken));
        if (count > 0)
            return;

        var builtIn = new (string Name, string Category, string Description, string Body)[]
        {
            (
                "Sprawdź wolne miejsce na dyskach ($Targets)",
                "Stacje i serwery",
                "Odpytuje listę komputerów ze zmiennej $Targets przez CIM o wolne miejsce na dyskach stałych.",
                """
                # Użyj zmiennej $Targets (wstrzykiwanej z widoku lub wpisz własne hosty)
                if (-not $Targets) { $Targets = @($env:COMPUTERNAME) }

                Invoke-Command -ComputerName $Targets -ErrorAction Continue -ScriptBlock {
                    Get-CimInstance Win32_LogicalDisk -Filter "DriveType=3" |
                        Select-Object @{N='Host';E={$env:COMPUTERNAME}}, DeviceID,
                            @{N='SizeGB';E={[math]::Round($_.Size/1GB,1)}},
                            @{N='FreeGB';E={[math]::Round($_.FreeSpace/1GB,1)}},
                            @{N='FreePct';E={[math]::Round(($_.FreeSpace/$_.Size)*100,1)}}
                } | Format-Table -AutoSize
                """
            ),
            (
                "Restart bufora wydruku (Spooler)",
                "Helpdesk",
                "Czyści kolejkę wydruku i restartuje usługę Spooler na zdalnym komputerze.",
                """
                if (-not $Targets) { $Targets = @(Read-Host 'Podaj nazwę komputera') }

                Invoke-Command -ComputerName $Targets -ScriptBlock {
                    Stop-Service -Name Spooler -Force
                    Remove-Item "$env:SystemRoot\System32\spool\PRINTERS\*" -Force -ErrorAction SilentlyContinue
                    Start-Service -Name Spooler
                    Get-Service -Name Spooler | Select-Object @{N='Host';E={$env:COMPUTERNAME}}, Name, Status
                } | Format-Table -AutoSize
                """
            ),
            (
                "Ostatnie 20 błędów dziennika System",
                "Diagnostyka",
                "Pobiera 20 najnowszych błędów i zdarzeń krytycznych z dziennika System.",
                """
                if (-not $Targets) { $Targets = @($env:COMPUTERNAME) }

                Invoke-Command -ComputerName $Targets -ErrorAction Continue -ScriptBlock {
                    Get-WinEvent -FilterHashtable @{ LogName='System'; Level=1,2 } -MaxEvents 20 -ErrorAction SilentlyContinue |
                        Select-Object @{N='Host';E={$env:COMPUTERNAME}}, TimeCreated, Id, ProviderName, Message
                } | Format-Table -Wrap
                """
            ),
            (
                "Nieaktywne konta AD (>90 dni)",
                "Active Directory",
                "Wyszukuje włączone konta użytkowników, które nie logowały się od ponad 90 dni.",
                """
                Import-Module ActiveDirectory
                $limit = (Get-Date).AddDays(-90)
                Get-ADUser -Filter { Enabled -eq $true -and LastLogonDate -lt $limit } -Properties LastLogonDate, Department |
                    Sort-Object LastLogonDate |
                    Select-Object SamAccountName, Name, Department, LastLogonDate |
                    Format-Table -AutoSize
                """
            )
        };

        var now = DateTime.UtcNow.ToString("O");
        foreach (var item in builtIn)
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT OR IGNORE INTO PowerShellSnippets (Name, Category, Description, ScriptBody, IsBuiltIn, UpdatedUtc)
                VALUES ($name, $cat, $desc, $body, 1, $updated);
                """;
            insert.Parameters.AddWithValue("$name", item.Name);
            insert.Parameters.AddWithValue("$cat", item.Category);
            insert.Parameters.AddWithValue("$desc", item.Description);
            insert.Parameters.AddWithValue("$body", item.Body.Trim());
            insert.Parameters.AddWithValue("$updated", now);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}
