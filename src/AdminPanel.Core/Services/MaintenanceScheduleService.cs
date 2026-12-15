using AdminPanel.Models;
using Microsoft.Data.Sqlite;

namespace AdminPanel.Services;

/// <summary>
/// Harmonogram działający podczas uruchomienia AdminPanel. W oknach z włączoną
/// opcją wykonuje automatyczne skanowanie aktualizacji; nigdy nie instaluje ich
/// i nie uruchamia restartów.
/// </summary>
public sealed class MaintenanceScheduleService
{
    private readonly MaintenanceWindowService _windows;
    private readonly ActiveDirectoryService _activeDirectory;
    private readonly WindowsUpdateService _updates;
    private readonly TaskQueueService _queue;
    private readonly DatabaseInitializer _database;
    private readonly AuditLogService _audit;
    private CancellationTokenSource? _stop;
    private Task? _loop;

    public MaintenanceScheduleService(
        MaintenanceWindowService windows,
        ActiveDirectoryService activeDirectory,
        WindowsUpdateService updates,
        TaskQueueService queue,
        DatabaseInitializer database,
        AuditLogService audit)
    {
        _windows = windows;
        _activeDirectory = activeDirectory;
        _updates = updates;
        _queue = queue;
        _database = database;
        _audit = audit;
    }

    public void Start()
    {
        if (_loop is not null) return;
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _loop = Task.Run(() => RunAsync(token));
    }

    public async Task StopAsync()
    {
        if (_stop is null) return;
        _stop.Cancel();
        if (_loop is not null)
        {
            try { await _loop; }
            catch (OperationCanceledException) { }
        }
        _stop.Dispose();
        _stop = null;
        _loop = null;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            try { await CheckWindowsAsync(cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                await _audit.WriteAsync("Błąd harmonogramu okien serwisowych", Environment.MachineName,
                    "Błąd", ex.Message, CancellationToken.None);
            }
        }
    }

    private async Task CheckWindowsAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var windows = await _windows.GetAllAsync(cancellationToken);
        foreach (var window in windows.Where(x => x.IsEnabled && x.EnableScheduledUpdateScan))
        {
            if (!TryGetActiveOccurrence(window, now, out var occurrenceStart)) continue;
            if (!await TryRegisterOccurrenceAsync(window.Id, occurrenceStart, cancellationToken)) continue;

            var target = string.IsNullOrWhiteSpace(window.Scope) ? "Wszystkie aktywne stacje" : window.Scope;
            var id = await _queue.EnqueueAsync(
                "Harmonogram",
                $"Skanowanie aktualizacji – {window.Name}",
                target,
                async (taskId, taskToken) =>
                {
                    if (DateTime.Now >= occurrenceStart.AddMinutes(window.DurationMinutes))
                        throw new InvalidOperationException("Okno serwisowe zakończyło się przed rozpoczęciem zadania. Skanowanie pominięto.");

                    await _queue.UpdateProgressAsync(taskId, 5, "Pobieranie listy komputerów z Active Directory.");
                    var directory = await _activeDirectory.GetComputersAsync(taskToken);
                    var candidates = directory.Computers.Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.DnsHostName)).ToArray();
                    var hosts = ResolveScope(window.Scope, candidates);
                    if (hosts.Length == 0)
                        throw new InvalidOperationException($"Zakres okna „{window.Scope}” nie wskazuje żadnej aktywnej stacji.");

                    await _queue.UpdateProgressAsync(taskId, 10, $"Skanowanie {hosts.Length} stacji; limit równoległości jest konfigurowany w ustawieniach aplikacji.");
                    var progress = new Progress<WindowsUpdateScanProgress>(p =>
                    {
                        var percent = p.Total == 0 ? 10 : 10 + (int)Math.Round(p.Completed * 85.0 / p.Total);
                        _queue.ReportProgress(taskId, percent,
                            $"{p.ComputerName}: {p.Phase}; wykonano {p.Completed}/{p.Total}; aktywne {p.ActiveCount}/{p.MaxConcurrency}.");
                    });
                    var results = await _updates.ScanAsync(hosts, progress, taskToken);
                    var good = results.Count(x => x.Status == "Online");
                    var found = results.Sum(x => x.UpdateCount);
                    await _queue.UpdateProgressAsync(taskId, 100,
                        $"Zakończono: {good}/{results.Count} poprawnych skanowań; znaleziono {found} aktualizacji.");
                    await _audit.WriteAsync("Skanowanie z harmonogramu", window.Name, "Zakończono",
                        $"Okno: {occurrenceStart:yyyy-MM-dd HH:mm}; stacje: {results.Count}; poprawne: {good}; aktualizacje: {found}.",
                        CancellationToken.None);
                },
                cancellationToken);

            await SetScheduledTaskIdAsync(window.Id, occurrenceStart, id, cancellationToken);
            await _audit.WriteAsync("Uruchomienie harmonogramu", window.Name, "Dodano do kolejki",
                $"Wystąpienie: {occurrenceStart:O}; zadanie kolejki: {id}; zakres: {target}.", CancellationToken.None);
        }
    }

    private static string[] ResolveScope(string scope, IReadOnlyList<AdComputer> computers)
    {
        if (string.IsNullOrWhiteSpace(scope) ||
            scope.Contains("wszystkie aktywne stacje", StringComparison.OrdinalIgnoreCase) ||
            scope.Contains("wszystkie komputery", StringComparison.OrdinalIgnoreCase))
            return computers.Select(x => x.DnsHostName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        var requested = scope.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return computers
            .Where(x => requested.Any(name =>
                string.Equals(name, x.Name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, x.DnsHostName, StringComparison.OrdinalIgnoreCase)))
            .Select(x => x.DnsHostName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool TryGetActiveOccurrence(MaintenanceWindow window, DateTime now, out DateTime occurrence)
    {
        occurrence = window.StartLocal;
        var anchor = window.StartLocal;
        if (window.Recurrence == "Jednorazowo")
        {
            occurrence = anchor;
        }
        else if (window.Recurrence == "Codziennie")
        {
            if (now < anchor) return false;
            var days = (int)Math.Floor((now - anchor).TotalDays);
            occurrence = anchor.AddDays(days);
        }
        else if (window.Recurrence == "Co tydzień")
        {
            if (now < anchor) return false;
            var weeks = (int)Math.Floor((now - anchor).TotalDays / 7.0);
            occurrence = anchor.AddDays(weeks * 7);
        }
        else return false;

        return now >= occurrence && now < occurrence.AddMinutes(window.DurationMinutes);
    }

    private async Task<bool> TryRegisterOccurrenceAsync(long windowId, DateTime occurrence, CancellationToken cancellationToken)
    {
        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(_database.DatabasePath, cancellationToken: cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT OR IGNORE INTO ScheduledWindowRuns (WindowId, OccurrenceStart, CreatedUtc)
                VALUES ($window,$occurrence,$created);
                """;
            command.Parameters.AddWithValue("$window", windowId);
            command.Parameters.AddWithValue("$occurrence", occurrence.ToString("O"));
            command.Parameters.AddWithValue("$created", DateTime.UtcNow.ToString("O"));
            return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
        }
        finally
        {
            _database.WriteLock.Release();
        }
    }

    private async Task SetScheduledTaskIdAsync(long windowId, DateTime occurrence, long taskId, CancellationToken cancellationToken)
    {
        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(_database.DatabasePath, cancellationToken: cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE ScheduledWindowRuns SET TaskId=$task WHERE WindowId=$window AND OccurrenceStart=$occurrence;";
            command.Parameters.AddWithValue("$task", taskId);
            command.Parameters.AddWithValue("$window", windowId);
            command.Parameters.AddWithValue("$occurrence", occurrence.ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _database.WriteLock.Release();
        }
    }
}
