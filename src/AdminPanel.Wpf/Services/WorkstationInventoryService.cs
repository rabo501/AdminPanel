using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using AdminPanel.Models;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

/// <summary>
/// Odczytowa inwentaryzacja stacji przez CIM/WinRM w bieżącym kontekście Windows.
/// </summary>
public sealed class WorkstationInventoryService
{
    private static readonly Regex SafeComputerName = new(
        @"^[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly int _maxConcurrency;

    public WorkstationInventoryService(
        PowerShellRunner powerShell,
        AuditLogService audit,
        IConfiguration configuration)
    {
        _powerShell = powerShell;
        _audit = audit;
        _maxConcurrency = int.TryParse(configuration["Application:DefaultMaxConcurrentRemoteTasks"], out var limit)
            ? Math.Clamp(limit, 1, 20)
            : 5;
    }

    public async Task<IReadOnlyList<WorkstationInventory>> ScanAsync(
        IEnumerable<string> computerNames,
        IProgress<string>? progress = null,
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
        var tasks = names.Select(async name =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                progress?.Report($"Skanowanie: {name}");
                var result = await _powerShell.RunScriptFileAsync(
                    scriptPath,
                    ["-ComputerName", name],
                    cancellationToken);

                if (!result.Success)
                {
                    var detail = string.IsNullOrWhiteSpace(result.StandardError)
                        ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                        : result.StandardError.Trim();
                    return new WorkstationInventory
                    {
                        ComputerName = name,
                        Status = "Błąd",
                        ErrorMessage = detail
                    };
                }

                var inventory = JsonSerializer.Deserialize<WorkstationInventory>(
                    result.StandardOutput,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                return inventory ?? new WorkstationInventory
                {
                    ComputerName = name,
                    Status = "Błąd",
                    ErrorMessage = "Nie udało się odczytać odpowiedzi CIM."
                };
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
                    ErrorMessage = ex.Message
                };
            }
            finally
            {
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
