using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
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
    string Message);

/// <summary>
/// Skanowanie oraz kontrolowana instalacja aktualizacji przez Windows Update Agent
/// uruchamiany lokalnie na komputerze docelowym w sesji PowerShell Remoting.
/// Instalacja nie uruchamia automatycznie ponownie komputera.
/// </summary>
public sealed class WindowsUpdateService
{
    private static readonly Regex SafeComputerName = new(
        @"^[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly int _maxConcurrency;

    public WindowsUpdateService(
        PowerShellRunner powerShell,
        AuditLogService audit,
        Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        _powerShell = powerShell;
        _audit = audit;
        _maxConcurrency = int.TryParse(configuration["Application:DefaultMaxConcurrentRemoteTasks"], out var limit)
            ? Math.Clamp(limit, 1, 20)
            : 5;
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

        var invalidName = names.FirstOrDefault(name => !SafeComputerName.IsMatch(name));
        if (invalidName is not null)
            throw new ArgumentException($"Nieprawidłowa nazwa komputera: {invalidName}");

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-WindowsUpdates.ps1");
        if (!File.Exists(scriptPath))
            throw new FileNotFoundException("Nie znaleziono skryptu skanowania Windows Update.", scriptPath);

        using var semaphore = new SemaphoreSlim(_maxConcurrency, _maxConcurrency);
        var active = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var completed = 0;

        var tasks = names.Select(async name =>
        {
            await semaphore.WaitAsync(cancellationToken);
            active.TryAdd(name, 0);
            progress?.Report(new WindowsUpdateScanProgress(
                Volatile.Read(ref completed), names.Length, name, "Skanowanie",
                active.Count, _maxConcurrency));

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
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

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
                        active.Count, _maxConcurrency, scanResult));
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
            $"Stacje: {results.Length}; poprawne skanowania: {online}; błędy/niedostępne: {failed}; dostępne aktualizacje: {updates}; limit równoległości: {_maxConcurrency}.",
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
        ArgumentException.ThrowIfNullOrWhiteSpace(computerName);
        ArgumentNullException.ThrowIfNull(selectedUpdates);

        computerName = computerName.Trim();
        if (!SafeComputerName.IsMatch(computerName))
            throw new ArgumentException($"Nieprawidłowa nazwa komputera: {computerName}");

        if (selectedUpdates.Count == 0)
            throw new ArgumentException("Nie wybrano aktualizacji do instalacji.");

        if (selectedUpdates.Any(x => !Guid.TryParse(x.UpdateId, out _) || x.RevisionNumber < 0))
            throw new ArgumentException("Lista zawiera nieprawidłowy identyfikator aktualizacji.");

        if (selectedUpdates.Select(x => x.UpdateId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != selectedUpdates.Count)
            throw new ArgumentException("Lista zawiera powtórzone aktualizacje.");

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Install-WindowsUpdates.ps1");
        if (!File.Exists(scriptPath))
            throw new FileNotFoundException("Nie znaleziono skryptu instalacji Windows Update.", scriptPath);

        var arguments = new List<string> { "-ComputerName", computerName, "-UpdateIds" };
        arguments.AddRange(selectedUpdates.Select(x => $"{x.UpdateId}|{x.RevisionNumber}"));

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
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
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

}
