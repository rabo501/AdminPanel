using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using AdminPanel.Models;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

/// <summary>Odczytowy monitoring zasobów, dysków, wybranych usług i zdarzeń stacji.</summary>
public sealed class WorkstationMonitoringService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly int _maxConcurrency;
    private readonly int _diskThreshold;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public WorkstationMonitoringService(PowerShellRunner powerShell, AuditLogService audit, IConfiguration configuration)
    {
        _powerShell = powerShell;
        _audit = audit;
        _maxConcurrency = int.TryParse(configuration["Application:DefaultMaxConcurrentRemoteTasks"], out var limit) ? Math.Clamp(limit, 1, 20) : 5;
        _diskThreshold = int.TryParse(configuration["Alerts:DiskWarningThresholdPercent"], out var threshold) ? Math.Clamp(threshold, 5, 50) : 15;
    }

    public async Task<IReadOnlyList<WorkstationMonitoringResult>> ScanAsync(IEnumerable<string> computerNames, CancellationToken cancellationToken = default)
    {
        var names = computerNames.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0) return [];
        using var semaphore = new SemaphoreSlim(_maxConcurrency, _maxConcurrency);
        var tasks = names.Select(async host =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-WorkstationMonitoring.ps1");
                var result = await _powerShell.RunScriptFileAsync(path,
                    ["-ComputerName", host, "-DiskWarningThresholdPercent", _diskThreshold.ToString(System.Globalization.CultureInfo.InvariantCulture)],
                    cancellationToken);
                if (string.IsNullOrWhiteSpace(result.StandardOutput))
                    return new WorkstationMonitoringResult { ComputerName = host, Status = "Błąd", ErrorMessage = result.StandardError };
                var parsed = JsonSerializer.Deserialize<WorkstationMonitoringResult>(result.StandardOutput, JsonOptions);
                return parsed ?? new WorkstationMonitoringResult { ComputerName = host, Status = "Błąd", ErrorMessage = "Pusta odpowiedź monitoringu." };
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { return new WorkstationMonitoringResult { ComputerName = host, Status = "Błąd", ErrorMessage = ex.Message }; }
            finally { semaphore.Release(); }
        }).ToArray();

        var results = await Task.WhenAll(tasks);
        await _audit.WriteAsync("Monitoring stacji roboczych", string.Join(", ", names), "Zakończono",
            $"Komputery: {results.Length}; dostępne: {results.Count(x => x.Success)}; problemy: {results.Count(x => !x.Success || x.Disks.Any(d => d.IsWarning) || x.Services.Any(s => s.IsWarning))}.", CancellationToken.None);
        return results;
    }
}
