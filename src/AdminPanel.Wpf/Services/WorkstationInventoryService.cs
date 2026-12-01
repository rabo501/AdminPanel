using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using AdminPanel.Models;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

public sealed record WorkstationScanProgress(
    int Completed,
    int Total,
    string ComputerName,
    string Phase,
    int ActiveCount,
    int MaxConcurrency);

/// <summary>
/// Odczytowa inwentaryzacja stacji przez CIM/WinRM w bieżącym kontekście Windows.
/// Wyniki są buforowane lokalnie w SQLite.
/// </summary>
public sealed class WorkstationInventoryService
{
    private static readonly Regex SafeComputerName = new(
        @"^[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly HostInventoryCacheService _cache;
    private readonly int _maxConcurrency;

    public WorkstationInventoryService(
        PowerShellRunner powerShell,
        AuditLogService audit,
        HostInventoryCacheService cache,
        IConfiguration configuration)
    {
        _powerShell = powerShell;
        _audit = audit;
        _cache = cache;
        _maxConcurrency = int.TryParse(configuration["Application:DefaultMaxConcurrentRemoteTasks"], out var limit)
            ? Math.Clamp(limit, 1, 20)
            : 5;
    }

    public async Task<IReadOnlyList<WorkstationInventory>> ScanAsync(
        IEnumerable<string> computerNames,
        IProgress<WorkstationScanProgress>? progress = null,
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

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-WorkstationInventory.ps1");
        using var semaphore = new SemaphoreSlim(_maxConcurrency, _maxConcurrency);
        var active = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var completed = 0;

        var tasks = names.Select(async name =>
        {
            await semaphore.WaitAsync(cancellationToken);
            active.TryAdd(name, 0);
            progress?.Report(new WorkstationScanProgress(
                Volatile.Read(ref completed), names.Length, name, "Skanowanie",
                active.Count, _maxConcurrency));

            try
            {
                var result = await _powerShell.RunScriptFileAsync(
                    scriptPath,
                    ["-ComputerName", name],
                    cancellationToken);

                WorkstationInventory item;
                if (!result.Success)
                {
                    var detail = string.IsNullOrWhiteSpace(result.StandardError)
                        ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                        : result.StandardError.Trim();
                    item = new WorkstationInventory
                    {
                        ComputerName = name,
                        Status = "Błąd",
                        ErrorMessage = detail,
                        ScannedAtLocal = DateTime.Now
                    };
                }
                else
                {
                    item = JsonSerializer.Deserialize<WorkstationInventory>(
                        result.StandardOutput,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                        ?? new WorkstationInventory
                        {
                            ComputerName = name,
                            Status = "Błąd",
                            ErrorMessage = "Nie udało się odczytać odpowiedzi CIM."
                        };
                    item.ScannedAtLocal = DateTime.Now;
                }

                try { await _cache.SaveWorkstationAsync(item, CancellationToken.None); } catch { }
                return item;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new WorkstationInventory
                {
                    ComputerName = name,
                    Status = "Błąd",
                    ErrorMessage = ex.Message,
                    ScannedAtLocal = DateTime.Now
                };
            }
            finally
            {
                active.TryRemove(name, out _);
                var finished = Interlocked.Increment(ref completed);
                progress?.Report(new WorkstationScanProgress(
                    finished, names.Length, name, "Zakończono",
                    active.Count, _maxConcurrency));
                semaphore.Release();
            }
        }).ToArray();

        var results = await Task.WhenAll(tasks);
        var online = results.Count(x => x.Status == "Online");
        var unavailable = results.Length - online;

        await _audit.WriteAsync(
            "Zdalna inwentaryzacja stacji roboczych",
            string.Join(", ", names),
            "Zakończono",
            $"Liczba: {results.Length}; dostępne: {online}; niedostępne/błędy: {unavailable}; limit równoległości: {_maxConcurrency}.",
            CancellationToken.None);

        return results;
    }
}
