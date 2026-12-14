using System.Collections.Concurrent;
using System.Globalization;
using AdminPanel.Models;
using Microsoft.Data.Sqlite;

namespace AdminPanel.Services;

public sealed record TaskProgressUpdate(long Id, string Status, int Progress, string Message);

/// <summary>
/// Centralna, trwała kolejka zadań. Uruchamia jedno zadanie nadrzędne naraz;
/// zadania zdalne mogą wewnętrznie korzystać z limitu równoległości (domyślnie 5).
/// </summary>
public sealed class TaskQueueService
{
    private sealed class QueueEntry
    {
        public required long Id { get; init; }
        public required Func<long, CancellationToken, Task> Action { get; init; }
        public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Cancelled { get; set; }
    }

    private readonly DatabaseInitializer _database;
    private readonly AuditLogService _audit;
    private readonly Queue<QueueEntry> _queue = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly object _sync = new();
    private readonly ConcurrentDictionary<long, (DateTime WrittenUtc, int Progress)> _progressThrottle = new();
    private Task? _worker;
    private bool _stopping;
    private CancellationTokenSource? _stopCts;

    public event Action<TaskProgressUpdate>? TaskUpdated;

    public TaskQueueService(DatabaseInitializer database, AuditLogService audit)
    {
        _database = database;
        _audit = audit;
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(
                _database.DatabasePath, cancellationToken: cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE TaskQueueItems
                SET Status='Przerwano', Message='Aplikacja zakończyła działanie przed zakończeniem zadania.',
                    CompletedUtc=$now
                WHERE Status IN ('Oczekuje','W trakcie');
                """;
            command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _database.WriteLock.Release();
        }

        lock (_sync)
        {
            if (_worker is not null) return;
            _stopping = false;
            _stopCts?.Dispose();
            _stopCts = new CancellationTokenSource();
            _worker = Task.Run(() => ProcessLoopAsync(_stopCts.Token));
        }
    }

    public Task<long> EnqueueAsync(
        string taskType, string title, string target,
        Func<long, CancellationToken, Task> action,
        CancellationToken cancellationToken = default)
        => AddAsync(taskType, title, target, action, false, cancellationToken);

    public Task<long> EnqueueAndWaitAsync(
        string taskType, string title, string target,
        Func<long, CancellationToken, Task> action,
        CancellationToken cancellationToken = default)
        => AddAsync(taskType, title, target, action, true, cancellationToken);

    private async Task<long> AddAsync(
        string taskType, string title, string target,
        Func<long, CancellationToken, Task> action, bool wait,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskType);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(action);

        lock (_sync)
        {
            if (_stopping || _worker is null)
                throw new InvalidOperationException("Kolejka zadań nie została uruchomiona.");
        }

        long id;
        await _database.WriteLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(
                _database.DatabasePath, cancellationToken: cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO TaskQueueItems
                    (TaskType, Title, Target, Status, Progress, Message, CreatedUtc)
                VALUES ($type,$title,$target,'Oczekuje',0,'Oczekuje na wykonanie', $created);
                """;
            command.Parameters.AddWithValue("$type", taskType);
            command.Parameters.AddWithValue("$title", title);
            command.Parameters.AddWithValue("$target", target ?? string.Empty);
            command.Parameters.AddWithValue("$created", DateTime.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken);
            await using var idCommand = connection.CreateCommand();
            idCommand.CommandText = "SELECT last_insert_rowid();";
            id = (long)(await idCommand.ExecuteScalarAsync(cancellationToken) ?? 0L);
        }
        finally
        {
            _database.WriteLock.Release();
        }

        var entry = new QueueEntry { Id = id, Action = action };
        lock (_sync)
        {
            if (_stopping || _worker is null)
            {
                entry.Cancelled = true;
            }
            else
            {
                _queue.Enqueue(entry);
            }
        }

        if (entry.Cancelled)
        {
            await SetStatusAsync(id, "Anulowano", "Kolejka została zatrzymana przed uruchomieniem zadania.", 0, false, true);
            throw new InvalidOperationException("Kolejka zadań nie została uruchomiona.");
        }

        _signal.Release();
        TaskUpdated?.Invoke(new TaskProgressUpdate(id, "Oczekuje", 0, "Oczekuje na wykonanie"));
        await _audit.WriteAsync("Dodanie zadania do kolejki", target, "Oczekuje", $"ID {id}; {taskType}; {title}", CancellationToken.None);

        if (wait)
            await entry.Completion.Task;
        return id;
    }

    private async Task ProcessLoopAsync(CancellationToken stopToken)
    {
        while (true)
        {
            try { await _signal.WaitAsync(); }
            catch (ObjectDisposedException) { return; }

            QueueEntry? entry = null;
            lock (_sync)
            {
                if (_queue.Count > 0) entry = _queue.Dequeue();
                else if (_stopping) return;
            }
            if (entry is null) continue;
            if (entry.Cancelled || stopToken.IsCancellationRequested)
            {
                if (!entry.Cancelled)
                {
                    await TrySetStatusAsync(entry.Id, "Anulowano", "Aplikacja została zamknięta przed uruchomieniem zadania.", 0, false, true);
                    entry.Completion.TrySetCanceled();
                }
                continue;
            }

            if (!await TrySetStatusAsync(entry.Id, "W trakcie", "Rozpoczęto wykonywanie zadania.", 1, true, false))
            {
                entry.Completion.TrySetException(new InvalidOperationException("Nie udało się zapisać stanu rozpoczęcia zadania."));
                continue;
            }
            try
            {
                await entry.Action(entry.Id, stopToken);
                await TrySetStatusAsync(entry.Id, "Zakończono", "Zadanie zakończone.", 100, false, true);
                entry.Completion.TrySetResult(true);
            }
            catch (OperationCanceledException)
            {
                await TrySetStatusAsync(entry.Id, "Anulowano", "Zadanie zostało anulowane.", 0, false, true);
                entry.Completion.TrySetCanceled();
            }
            catch (Exception ex)
            {
                await TrySetStatusAsync(entry.Id, "Błąd", ex.Message, 0, false, true);
                entry.Completion.TrySetException(ex);
                try
                {
                    await _audit.WriteAsync("Błąd zadania w kolejce", entry.Id.ToString(CultureInfo.InvariantCulture), "Błąd", ex.ToString(), CancellationToken.None);
                }
                catch { }
            }
            finally
            {
                _progressThrottle.TryRemove(entry.Id, out _);
            }
        }
    }

    private async Task<bool> TrySetStatusAsync(long id, string status, string message, int progress, bool setStarted, bool setCompleted)
    {
        try
        {
            await SetStatusAsync(id, status, message, progress, setStarted, setCompleted);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void ReportProgress(long id, int progress, string message)
    {
        var clamped = Math.Clamp(progress, 0, 100);
        TaskUpdated?.Invoke(new TaskProgressUpdate(id, "W trakcie", clamped, message ?? string.Empty));

        var now = DateTime.UtcNow;
        var shouldWrite = true;
        if (clamped is > 0 and < 100 && _progressThrottle.TryGetValue(id, out var last))
        {
            shouldWrite = (now - last.WrittenUtc).TotalMilliseconds >= 500 || Math.Abs(clamped - last.Progress) >= 5;
        }

        if (!shouldWrite)
            return;

        _progressThrottle[id] = (now, clamped);
        _ = UpdateProgressSafeAsync(id, clamped, message ?? string.Empty);
    }

    private async Task UpdateProgressSafeAsync(long id, int progress, string message)
    {
        try
        {
            await UpdateProgressAsync(id, progress, message);
        }
        catch
        {
        }
    }

    public async Task UpdateProgressAsync(long id, int progress, string message)
    {
        var clamped = Math.Clamp(progress, 0, 100);
        TaskUpdated?.Invoke(new TaskProgressUpdate(id, "W trakcie", clamped, message ?? string.Empty));

        await _database.WriteLock.WaitAsync();
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(_database.DatabasePath);
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE TaskQueueItems SET Progress=$progress, Message=$message WHERE Id=$id AND Status='W trakcie';";
            command.Parameters.AddWithValue("$progress", clamped);
            command.Parameters.AddWithValue("$message", message ?? string.Empty);
            command.Parameters.AddWithValue("$id", id);
            await command.ExecuteNonQueryAsync();
        }
        finally
        {
            _database.WriteLock.Release();
        }
    }

    private async Task SetStatusAsync(long id, string status, string message, int progress, bool setStarted, bool setCompleted)
    {
        TaskUpdated?.Invoke(new TaskProgressUpdate(id, status, Math.Clamp(progress, 0, 100), message ?? string.Empty));

        await _database.WriteLock.WaitAsync();
        try
        {
            await using var connection = await InputValidation.OpenSqliteConnectionAsync(_database.DatabasePath);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE TaskQueueItems SET Status=$status,
                    Message=CASE WHEN $status='Zakończono' AND $message='Zadanie zakończone.' THEN Message ELSE $message END,
                    Progress=$progress,
                    StartedUtc=CASE WHEN $started=1 THEN $now ELSE StartedUtc END,
                    CompletedUtc=CASE WHEN $completed=1 THEN $now ELSE CompletedUtc END
                WHERE Id=$id;
                """;
            command.Parameters.AddWithValue("$status", status);
            command.Parameters.AddWithValue("$message", message ?? string.Empty);
            command.Parameters.AddWithValue("$progress", progress);
            command.Parameters.AddWithValue("$started", setStarted ? 1 : 0);
            command.Parameters.AddWithValue("$completed", setCompleted ? 1 : 0);
            command.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("$id", id);
            await command.ExecuteNonQueryAsync();
        }
        finally
        {
            _database.WriteLock.Release();
        }
    }

    public async Task<IReadOnlyList<TaskQueueItem>> GetRecentAsync(int limit = 200, CancellationToken cancellationToken = default)
    {
        await using var connection = await InputValidation.OpenSqliteConnectionAsync(
            _database.DatabasePath, SqliteOpenMode.ReadOnly, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, TaskType, Title, Target, Status, Progress, Message, CreatedUtc, StartedUtc, CompletedUtc
            FROM TaskQueueItems ORDER BY Id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 1000));
        var items = new List<TaskQueueItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            static DateTime? ParseNullable(string value) => string.IsNullOrWhiteSpace(value)
                ? null : DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            items.Add(new TaskQueueItem(
                reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), reader.GetInt32(5), reader.GetString(6),
                DateTime.Parse(reader.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                ParseNullable(reader.IsDBNull(8) ? string.Empty : reader.GetString(8)),
                ParseNullable(reader.IsDBNull(9) ? string.Empty : reader.GetString(9))));
        }
        return items;
    }

    public async Task<bool> CancelPendingAsync(long id, CancellationToken cancellationToken = default)
    {
        QueueEntry? found = null;
        lock (_sync)
        {
            foreach (var entry in _queue)
                if (entry.Id == id) { entry.Cancelled = true; found = entry; break; }
        }
        if (found is null) return false;
        await SetStatusAsync(id, "Anulowano", "Zadanie anulowano przed rozpoczęciem.", 0, false, true);
        found.Completion.TrySetCanceled();
        await _audit.WriteAsync("Anulowanie zadania w kolejce", id.ToString(CultureInfo.InvariantCulture), "Anulowano", "Zadanie nie zostało uruchomione.", CancellationToken.None);
        return true;
    }

    public async Task StopAsync()
    {
        QueueEntry[] pending;
        Task? worker;
        CancellationTokenSource? stopCts;
        lock (_sync)
        {
            if (_worker is null) return;
            _stopping = true;
            worker = _worker;
            stopCts = _stopCts;
            pending = _queue.ToArray();
            _queue.Clear();
            foreach (var entry in pending) entry.Cancelled = true;
        }
        stopCts?.Cancel();

        if (pending.Length > 0)
        {
            await _database.WriteLock.WaitAsync();
            try
            {
                await using var connection = await InputValidation.OpenSqliteConnectionAsync(_database.DatabasePath);
                await using var transaction = await connection.BeginTransactionAsync();
                await using var command = connection.CreateCommand();
                command.Transaction = (SqliteTransaction)transaction;
                command.CommandText = """
                    UPDATE TaskQueueItems
                    SET Status='Anulowano', Progress=0,
                        Message='Aplikacja została zamknięta; zadanie nie zostało uruchomione.',
                        CompletedUtc=$now
                    WHERE Id=$id;
                    """;
                var pNow = command.Parameters.Add("$now", SqliteType.Text);
                pNow.Value = DateTime.UtcNow.ToString("O");
                var pId = command.Parameters.Add("$id", SqliteType.Integer);
                foreach (var entry in pending)
                {
                    pId.Value = entry.Id;
                    await command.ExecuteNonQueryAsync();
                }
                await transaction.CommitAsync();
            }
            finally
            {
                _database.WriteLock.Release();
            }

            foreach (var entry in pending)
                entry.Completion.TrySetCanceled();
        }

        _signal.Release();
        await worker.WaitAsync(TimeSpan.FromSeconds(5)).ContinueWith(_ => { }, TaskScheduler.Default);
        stopCts?.Dispose();
        lock (_sync)
        {
            _worker = null;
            _stopCts = null;
        }
    }
}
