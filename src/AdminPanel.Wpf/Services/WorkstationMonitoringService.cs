using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.Json;
using AdminPanel.Models;

namespace AdminPanel.Services;

public sealed record WorkstationMonitoringProgress(int Completed, int Total, string ComputerName, int ActiveCount, int MaxConcurrency);

/// <summary>Odczytowy monitoring zasobów, dysków, wybranych usług i zdarzeń stacji.</summary>
public sealed class WorkstationMonitoringService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly ApplicationSettingsService _settings;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public WorkstationMonitoringService(PowerShellRunner powerShell, AuditLogService audit, ApplicationSettingsService settings)
    {
        _powerShell = powerShell;
        _audit = audit;
        _settings = settings;
    }

    public async Task<IReadOnlyList<WorkstationMonitoringResult>> ScanAsync(IEnumerable<string> computerNames, IProgress<WorkstationMonitoringProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var names = computerNames.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0) return [];

        var maxConcurrency = _settings.MaxConcurrentTasks;
        var diskThreshold = _settings.DiskWarningThresholdPercent;

        using var semaphore = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        var active = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var completed = 0;
        var tasks = names.Select(async host =>
        {
            await semaphore.WaitAsync(cancellationToken);
            active.TryAdd(host, 0);
            progress?.Report(new WorkstationMonitoringProgress(Volatile.Read(ref completed), names.Length, host, active.Count, maxConcurrency));
            try
            {
                var safeHost = InputValidation.ValidateComputerName(host, nameof(computerNames));
                var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-WorkstationMonitoring.ps1");
                var result = await _powerShell.RunScriptFileAsync(path,
                    ["-ComputerName", safeHost, "-DiskWarningThresholdPercent", diskThreshold.ToString(CultureInfo.InvariantCulture)],
                    cancellationToken);
                if (string.IsNullOrWhiteSpace(result.StandardOutput))
                    return new WorkstationMonitoringResult { ComputerName = safeHost, Status = "Błąd", ErrorMessage = result.StandardError };

                var parsed = JsonSerializer.Deserialize<WorkstationMonitoringResult>(result.StandardOutput, JsonOptions);
                if (parsed is null)
                    return new WorkstationMonitoringResult { ComputerName = safeHost, Status = "Błąd", ErrorMessage = "Pusta odpowiedź monitoringu." };

                if (string.IsNullOrWhiteSpace(parsed.ComputerName))
                {
                    return new WorkstationMonitoringResult
                    {
                        ComputerName = safeHost,
                        Success = parsed.Success,
                        Status = parsed.Status,
                        CollectedAt = parsed.CollectedAt,
                        CpuLoadPercent = parsed.CpuLoadPercent,
                        MemoryTotalGb = parsed.MemoryTotalGb,
                        MemoryFreeGb = parsed.MemoryFreeGb,
                        Disks = parsed.Disks,
                        Services = parsed.Services,
                        CriticalEvents24h = parsed.CriticalEvents24h,
                        ErrorMessage = parsed.ErrorMessage
                    };
                }

                return parsed;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { return new WorkstationMonitoringResult { ComputerName = host, Status = "Błąd", ErrorMessage = ex.Message }; }
            finally
            {
                active.TryRemove(host, out _);
                var finished = Interlocked.Increment(ref completed);
                progress?.Report(new WorkstationMonitoringProgress(finished, names.Length, host, active.Count, maxConcurrency));
                semaphore.Release();
            }
        }).ToArray();

        var results = await Task.WhenAll(tasks);
        try
        {
            await _audit.WriteAsync("Monitoring stacji roboczych", string.Join(", ", names), "Zakończono",
                $"Komputery: {results.Length}; dostępne: {results.Count(x => x.Success)}; problemy: {results.Count(x => x.HasWarning)}.", CancellationToken.None);
        }
        catch { }
        return results;
    }
}
