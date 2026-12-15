using System.Globalization;
using System.IO;
using System.Text.Json;
using AdminPanel.Models;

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
/// Wyniki są buforowane lokalnie w SQLite w jednej transakcji wsadowej.
/// </summary>
public sealed class WorkstationInventoryService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly HostInventoryCacheService _cache;
    private readonly ApplicationSettingsService _settings;

    public WorkstationInventoryService(
        PowerShellRunner powerShell,
        AuditLogService audit,
        HostInventoryCacheService cache,
        ApplicationSettingsService settings)
    {
        _powerShell = powerShell;
        _audit = audit;
        _cache = cache;
        _settings = settings;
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

        foreach (var name in names)
            InputValidation.ValidateComputerName(name, nameof(computerNames));

        var maxConcurrency = Math.Clamp(_settings.MaxConcurrentTasks, 1, 32);
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-WorkstationInventoryBatch.ps1");
        if (!File.Exists(scriptPath))
            throw new FileNotFoundException("Nie znaleziono skryptu grupowej inwentaryzacji.", scriptPath);

        progress?.Report(new WorkstationScanProgress(0, names.Length, string.Join(", ", names),
            "Uruchamianie grupowego skanowania", 0, maxConcurrency));

        var arguments = new[]
        {
            "-ComputerNamesCsv", string.Join(",", names),
            "-ThrottleLimit", maxConcurrency.ToString(CultureInfo.InvariantCulture)
        };

        IReadOnlyList<WorkstationInventory> results;
        var processResult = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken);
        if (!processResult.Success)
        {
            var detail = string.IsNullOrWhiteSpace(processResult.StandardError)
                ? $"PowerShell zakończył działanie kodem {processResult.ExitCode}."
                : processResult.StandardError.Trim();
            results = names.Select(name => new WorkstationInventory
            {
                ComputerName = name,
                Status = "Błąd",
                ErrorMessage = detail,
                ScannedAtLocal = DateTime.Now
            }).ToArray();
        }
        else
        {
            try
            {
                results = JsonSerializer.Deserialize<List<WorkstationInventory>>(
                    processResult.StandardOutput,
                    AdminPanelJson.Options) ?? [];
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException("Nie udało się odczytać odpowiedzi grupowej inwentaryzacji.", ex);
            }
        }

        var byName = results
            .Where(item => !string.IsNullOrWhiteSpace(item.ComputerName))
            .GroupBy(item => item.ComputerName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);

        var nowLocal = DateTime.Now;
        var normalized = new List<WorkstationInventory>(names.Length);
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!byName.TryGetValue(name, out var item))
            {
                item = new WorkstationInventory
                {
                    ComputerName = name,
                    Status = "Błąd",
                    ErrorMessage = "Skrypt grupowy nie zwrócił wyniku dla tego komputera."
                };
            }

            item.ScannedAtLocal = nowLocal;
            normalized.Add(item);
        }

        try
        {
            await _cache.SaveWorkstationsBatchAsync(normalized, CancellationToken.None);
        }
        catch
        {
        }

        progress?.Report(new WorkstationScanProgress(
            normalized.Count, names.Length, names[^1], "Zapis wyników",
            0, maxConcurrency));

        var online = normalized.Count(x => x.Status == "Online");
        var unavailable = normalized.Count - online;

        await _audit.WriteAsync(
            "Zdalna inwentaryzacja stacji roboczych",
            string.Join(", ", names),
            "Zakończono",
            $"Liczba: {normalized.Count}; dostępne: {online}; niedostępne/błędy: {unavailable}; limit równoległości WinRM: {maxConcurrency}; procesy PowerShell: 1.",
            CancellationToken.None);

        return normalized;
    }
}
