using System.Globalization;
using System.IO;
using System.Text.Json;
using AdminPanel.Models;

namespace AdminPanel.Services;

public sealed record WorkstationMonitoringProgress(int Completed, int Total, string ComputerName, int ActiveCount, int MaxConcurrency);

/// <summary>Odczytowy monitoring zasobów, dysków, wybranych usług i zdarzeń stacji w trybie wsadowym.</summary>
public sealed class WorkstationMonitoringService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly ApplicationSettingsService _settings;

    public WorkstationMonitoringService(PowerShellRunner powerShell, AuditLogService audit, ApplicationSettingsService settings)
    {
        _powerShell = powerShell;
        _audit = audit;
        _settings = settings;
    }

    public async Task<IReadOnlyList<WorkstationMonitoringResult>> ScanAsync(
        IEnumerable<string> computerNames,
        IProgress<WorkstationMonitoringProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var names = computerNames
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (names.Length == 0) return [];

        foreach (var host in names)
            InputValidation.ValidateComputerName(host, nameof(computerNames));

        var maxConcurrency = Math.Clamp(_settings.MaxConcurrentTasks, 1, 32);
        var diskThreshold = _settings.DiskWarningThresholdPercent;
        var batchPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-WorkstationMonitoringBatch.ps1");
        if (!File.Exists(batchPath))
            throw new FileNotFoundException("Nie znaleziono skryptu grupowego monitoringu.", batchPath);

        progress?.Report(new WorkstationMonitoringProgress(0, names.Length, string.Join(", ", names), maxConcurrency, maxConcurrency));

        var result = await _powerShell.RunScriptFileAsync(
            batchPath,
            [
                "-ComputerNamesCsv", string.Join(",", names),
                "-DiskWarningThresholdPercent", diskThreshold.ToString(CultureInfo.InvariantCulture),
                "-ThrottleLimit", maxConcurrency.ToString(CultureInfo.InvariantCulture)
            ],
            cancellationToken);

        List<WorkstationMonitoringResult> parsed;
        if (!result.Success || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            var err = string.IsNullOrWhiteSpace(result.StandardError)
                ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                : result.StandardError.Trim();
            parsed = names.Select(h => new WorkstationMonitoringResult { ComputerName = h, Status = "Błąd", ErrorMessage = err }).ToList();
        }
        else
        {
            parsed = JsonSerializer.Deserialize<List<WorkstationMonitoringResult>>(result.StandardOutput, AdminPanelJson.Options) ?? [];
        }

        var byName = parsed
            .Where(x => !string.IsNullOrWhiteSpace(x.ComputerName))
            .GroupBy(x => x.ComputerName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);

        var normalized = new List<WorkstationMonitoringResult>(names.Length);
        foreach (var host in names)
        {
            if (!byName.TryGetValue(host, out var item))
            {
                item = new WorkstationMonitoringResult
                {
                    ComputerName = host,
                    Status = "Błąd",
                    ErrorMessage = "Skrypt grupowy nie zwrócił wyniku monitoringu dla tego komputera."
                };
            }
            normalized.Add(item);
        }

        progress?.Report(new WorkstationMonitoringProgress(normalized.Count, names.Length, names[^1], 0, maxConcurrency));

        try
        {
            await _audit.WriteAsync(
                "Monitoring stacji roboczych",
                string.Join(", ", names),
                "Zakończono",
                $"Komputery: {normalized.Count}; dostępne: {normalized.Count(x => x.Success)}; problemy: {normalized.Count(x => x.HasWarning)}; procesy PowerShell: 1.",
                CancellationToken.None);
        }
        catch { }

        return normalized;
    }
}
