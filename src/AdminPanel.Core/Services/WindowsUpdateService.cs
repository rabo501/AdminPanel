using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using AdminPanel.Models;

namespace AdminPanel.Services;

public sealed record WindowsUpdateScanProgress(
    int Completed,
    int Total,
    string ComputerName,
    string Phase,
    int ActiveCount,
    int MaxConcurrency,
    WindowsUpdateScanResult? Result = null);

public sealed record WindowsUpdateInstallProgress(
    string ComputerName,
    string Phase,
    string Message,
    int Completed = 0,
    int Total = 1,
    int ActiveCount = 0,
    int MaxConcurrency = 1);

public sealed record WindowsUpdateInstallRequest(
    string ComputerName,
    IReadOnlyCollection<WindowsUpdateSelection> Updates);

/// <summary>
/// Skanowanie oraz kontrolowana instalacja aktualizacji przez Windows Update Agent
/// uruchamiany lokalnie na komputerze docelowym przez jednorazowe zadanie Harmonogramu zadań (SYSTEM).
/// Instalacja nie uruchamia automatycznie ponownie komputera.
/// </summary>
public sealed class WindowsUpdateService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly ApplicationSettingsService _settings;

    public WindowsUpdateService(
        PowerShellRunner powerShell,
        AuditLogService audit,
        ApplicationSettingsService settings)
    {
        _powerShell = powerShell;
        _audit = audit;
        _settings = settings;
    }

    public async Task<IReadOnlyList<WindowsUpdateScanResult>> ScanAsync(
        IEnumerable<string> computerNames,
        IProgress<WindowsUpdateScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var names = computerNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (names.Length == 0)
            return [];

        foreach (var name in names)
            InputValidation.ValidateComputerName(name, nameof(computerNames));

        var maxConcurrency = _settings.MaxConcurrentTasks;
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-WindowsUpdates.ps1");
        if (!File.Exists(scriptPath))
            throw new FileNotFoundException("Nie znaleziono skryptu skanowania Windows Update.", scriptPath);

        using var semaphore = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        var active = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var completed = 0;

        var tasks = names.Select(async name =>
        {
            await semaphore.WaitAsync(cancellationToken);
            active.TryAdd(name, 0);
            progress?.Report(new WindowsUpdateScanProgress(
                Volatile.Read(ref completed), names.Length, name, "Skanowanie",
                active.Count, maxConcurrency));

            WindowsUpdateScanResult? scanResult = null;
            try
            {
                var processResult = await _powerShell.RunScriptFileAsync(
                    scriptPath,
                    ["-ComputerName", name],
                    cancellationToken);

                if (!processResult.Success)
                {
                    var detail = string.IsNullOrWhiteSpace(processResult.StandardError)
                        ? $"PowerShell zakończył działanie kodem {processResult.ExitCode}."
                        : processResult.StandardError.Trim();

                    scanResult = new WindowsUpdateScanResult
                    {
                        ComputerName = name,
                        Status = "Błąd",
                        ErrorMessage = detail
                    };
                }
                else
                {
                    scanResult = JsonSerializer.Deserialize<WindowsUpdateScanResult>(
                        processResult.StandardOutput,
                        AdminPanelJson.Options);

                    if (scanResult is null)
                    {
                        scanResult = new WindowsUpdateScanResult
                        {
                            ComputerName = name,
                            Status = "Błąd",
                            ErrorMessage = "Nie udało się odczytać odpowiedzi Windows Update Agent."
                        };
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                scanResult = new WindowsUpdateScanResult
                {
                    ComputerName = name,
                    Status = "Niedostępny",
                    ErrorMessage = ex.Message
                };
            }
            finally
            {
                active.TryRemove(name, out _);
                if (scanResult is not null)
                {
                    var finished = Interlocked.Increment(ref completed);
                    progress?.Report(new WindowsUpdateScanProgress(
                        finished, names.Length, name, "Zakończono",
                        active.Count, maxConcurrency, scanResult));
                }
                semaphore.Release();
            }

            return scanResult!;
        }).ToArray();

        var results = await Task.WhenAll(tasks);
        var online = results.Count(x => x.Status == "Online");
        var failed = results.Length - online;
        var updates = results.Sum(x => x.UpdateCount);

        await _audit.WriteAsync(
            "Skanowanie Windows Update",
            string.Join(", ", names),
            "Zakończono",
            $"Stacje: {results.Length}; poprawne skanowania: {online}; błędy/niedostępne: {failed}; dostępne aktualizacje: {updates}; limit równoległości: {maxConcurrency}.",
            CancellationToken.None);

        return results;
    }
    /// <summary>
    /// Pobiera i instaluje wskazane aktualizacje na jednej stacji.
    /// Restart nie jest wykonywany przez tę metodę.
    /// </summary>
    public async Task<WindowsUpdateInstallResult> InstallSelectedAsync(
        string computerName,
        IReadOnlyCollection<WindowsUpdateSelection> selectedUpdates,
        IProgress<WindowsUpdateInstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (_settings.ReadOnlyMode)
            throw new InvalidOperationException("Tryb „Tylko do odczytu” blokuje instalowanie aktualizacji Windows.");
        ArgumentException.ThrowIfNullOrWhiteSpace(computerName);
        ArgumentNullException.ThrowIfNull(selectedUpdates);

        computerName = InputValidation.ValidateComputerName(computerName);

        if (selectedUpdates.Count == 0)
            throw new ArgumentException("Nie wybrano aktualizacji do instalacji.");

        if (selectedUpdates.Any(x => !Guid.TryParse(x.UpdateId, out _) || x.RevisionNumber < 0))
            throw new ArgumentException("Lista zawiera nieprawidłowy identyfikator aktualizacji.");

        if (selectedUpdates.Select(x => x.UpdateId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != selectedUpdates.Count)
            throw new ArgumentException("Lista zawiera powtórzone aktualizacje.");

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Install-WindowsUpdates.ps1");
        if (!File.Exists(scriptPath))
            throw new FileNotFoundException("Nie znaleziono skryptu instalacji Windows Update.", scriptPath);

        var updateIdsCsv = string.Join(",", selectedUpdates.Select(x => $"{x.UpdateId}|{x.RevisionNumber}"));
        var arguments = new List<string> { "-ComputerName", computerName, "-UpdateIdsCsv", updateIdsCsv };

        var updateSummary = string.Join("; ", selectedUpdates.Select(x =>
            string.IsNullOrWhiteSpace(x.KbArticles) ? x.Title : $"{x.Title} ({x.KbArticles})"));

        await _audit.WriteAsync(
            "Rozpoczęcie instalacji Windows Update",
            computerName,
            "Oczekuje",
            $"Wybrane aktualizacje: {updateSummary}",
            cancellationToken);

        progress?.Report(new WindowsUpdateInstallProgress(
            computerName, "Pobieranie i instalacja", "Uruchamianie Windows Update Agent na komputerze docelowym."));

        WindowsUpdateInstallResult result;
        try
        {
            var processResult = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken);

            if (!processResult.Success)
            {
                var detail = string.IsNullOrWhiteSpace(processResult.StandardError)
                    ? $"PowerShell zakończył działanie kodem {processResult.ExitCode}."
                    : processResult.StandardError.Trim();

                result = new WindowsUpdateInstallResult
                {
                    ComputerName = computerName,
                    Status = "Błąd",
                    Message = detail
                };
            }
            else
            {
                result = JsonSerializer.Deserialize<WindowsUpdateInstallResult>(
                    processResult.StandardOutput,
                    AdminPanelJson.Options)
                    ?? new WindowsUpdateInstallResult
                    {
                        ComputerName = computerName,
                        Status = "Błąd",
                        Message = "Nie udało się odczytać odpowiedzi instalatora Windows Update."
                    };
            }
        }
        catch (OperationCanceledException)
        {
            await _audit.WriteAsync(
                "Przerwanie instalacji Windows Update",
                computerName,
                "Anulowano",
                $"Operacja została anulowana. Wybrane aktualizacje: {updateSummary}",
                CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            result = new WindowsUpdateInstallResult
            {
                ComputerName = computerName,
                Status = "Błąd",
                Message = ex.Message
            };
        }

        var installed = result.Items.Count(x => x.ResultCode is 2 or 3);
        var failed = result.Items.Count(x => x.ResultCode >= 4);
        var details = $"Status: {result.Status}; pobieranie: {result.DownloadStatus}; instalacja: {result.InstallStatus}; zainstalowane: {installed}; błędy: {failed}; wymagany restart: {(result.RebootRequired ? "tak" : "nie")}; {result.Message}";

        await _audit.WriteAsync(
            "Zakończenie instalacji Windows Update",
            computerName,
            result.Status,
            details,
            CancellationToken.None);

        progress?.Report(new WindowsUpdateInstallProgress(
            computerName,
            "Zakończono",
            result.RebootRequired
                ? $"Pobieranie: {result.DownloadStatus}; instalacja: {result.InstallStatus}. Wymagany restart komputera; restart nie został wykonany."
                : $"Pobieranie: {result.DownloadStatus}; instalacja: {result.InstallStatus}. Status: {result.Status}."));

        return result;
    }

    /// <summary>
    /// Instaluje aktualizacje na wielu stacjach z ograniczeniem równoległości.
    /// Anulowanie zatrzymuje zadania oczekujące w kolejce; już rozpoczęte instalacje
    /// są doprowadzane do końca. Restart nie jest wykonywany automatycznie.
    /// </summary>
    public async Task<IReadOnlyList<WindowsUpdateInstallResult>> InstallSelectedBatchAsync(
        IEnumerable<WindowsUpdateInstallRequest> requests,
        IProgress<WindowsUpdateInstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (_settings.ReadOnlyMode)
            throw new InvalidOperationException("Tryb „Tylko do odczytu” blokuje instalowanie aktualizacji Windows.");
        ArgumentNullException.ThrowIfNull(requests);
        var jobs = requests
            .Where(x => x is not null)
            .GroupBy(x => x.ComputerName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last())
            .ToArray();

        if (jobs.Length == 0)
            throw new ArgumentException("Nie przygotowano żadnych zadań instalacji.");

        foreach (var job in jobs)
        {
            InputValidation.ValidateComputerName(job.ComputerName, nameof(requests));
            if (job.Updates is null || job.Updates.Count == 0)
                throw new ArgumentException($"Nie wybrano aktualizacji dla komputera {job.ComputerName}.");
        }

        var maxConcurrency = _settings.MaxConcurrentTasks;
        using var semaphore = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        using var batchCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var active = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var completed = 0;

        var tasks = jobs.Select(async job =>
        {
            var entered = false;
            WindowsUpdateInstallResult result;
            try
            {
                await semaphore.WaitAsync(batchCancellation.Token);
                entered = true;
                active.TryAdd(job.ComputerName, 0);
                progress?.Report(new WindowsUpdateInstallProgress(
                    job.ComputerName, "Uruchomiono",
                    "Rozpoczęto instalację na stacji.", Volatile.Read(ref completed),
                    jobs.Length, active.Count, maxConcurrency));

                var nestedProgress = new Progress<WindowsUpdateInstallProgress>(item =>
                    progress?.Report(item with
                    {
                        Completed = Volatile.Read(ref completed),
                        Total = jobs.Length,
                        ActiveCount = active.Count,
                        MaxConcurrency = maxConcurrency
                    }));

                // Nie przekazujemy tokenu do aktywnej instalacji: anulowanie kolejki
                // nie może przerwać procesu WUA w połowie instalowania aktualizacji.
                result = await InstallSelectedAsync(
                    job.ComputerName, job.Updates, nestedProgress, CancellationToken.None);

                // Po poważnym błędzie zatrzymujemy kolejne, jeszcze nierozpoczęte
                // stacje. Instalacje już aktywne kończą się bez przerywania WUA.
                if (result.Status.Contains("Błąd", StringComparison.OrdinalIgnoreCase) ||
                    result.Status.Contains("Blad", StringComparison.OrdinalIgnoreCase) ||
                    result.Items.Any(item => item.ResultCode >= 4))
                    batchCancellation.Cancel();
            }
            catch (OperationCanceledException) when (!entered)
            {
                result = new WindowsUpdateInstallResult
                {
                    ComputerName = job.ComputerName,
                    Status = "Anulowano",
                    Message = cancellationToken.IsCancellationRequested
                        ? "Zadanie oczekujące anulowano na żądanie administratora; instalacja nie została rozpoczęta."
                        : "Zadanie pominięto, ponieważ wcześniejsza stacja zgłosiła błąd; instalacja nie została rozpoczęta."
                };
                await _audit.WriteAsync(
                    "Pominięcie instalacji Windows Update",
                    job.ComputerName,
                    "Anulowano",
                    result.Message,
                    CancellationToken.None);
            }
            finally
            {
                if (entered)
                {
                    active.TryRemove(job.ComputerName, out _);
                    semaphore.Release();
                }
            }

            var finished = Interlocked.Increment(ref completed);
            progress?.Report(new WindowsUpdateInstallProgress(
                job.ComputerName, result.Status == "Anulowano" ? "Anulowano" : "Zakończono",
                result.Message, finished, jobs.Length, active.Count, maxConcurrency));
            return result;
        }).ToArray();

        return await Task.WhenAll(tasks);
    }

}
