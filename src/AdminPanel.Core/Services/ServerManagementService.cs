using System.Globalization;
using System.IO;
using System.Text.Json;
using AdminPanel.Models;

namespace AdminPanel.Services;

public sealed record ServerScanProgress(
    int Completed,
    int Total,
    string ComputerName,
    string Phase,
    int ActiveCount,
    int MaxConcurrency);

/// <summary>Monitorowanie zdrowia serwerów oraz bezpieczne operacje serwisowe (Pre/Post Check).</summary>
public sealed class ServerManagementService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly HostInventoryCacheService _cache;
    private readonly ApplicationSettingsService _settings;

    public ServerManagementService(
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

    public async Task<IReadOnlyList<ServerHealthSnapshot>> ScanServersAsync(
        IEnumerable<string> serverNames,
        IProgress<ServerScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var names = serverNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (names.Length == 0)
            return [];

        foreach (var name in names)
            InputValidation.ValidateComputerName(name, nameof(serverNames));

        cancellationToken.ThrowIfCancellationRequested();

        var maxConcurrency = Math.Clamp(_settings.MaxConcurrentTasks, 1, 32);
        var diskWarn = _settings.DiskWarningThresholdPercent;
        var certDays = _settings.CertificateExpiryDays;
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ServerHealth.ps1");
        if (!File.Exists(scriptPath))
            throw new FileNotFoundException("Nie znaleziono skryptu diagnostyki serwerów.", scriptPath);

        progress?.Report(new ServerScanProgress(
            0, names.Length, string.Join(", ", names), "Uruchamianie diagnostyki wsadowej",
            Math.Min(names.Length, maxConcurrency), maxConcurrency));

        // Lista komputerów jest jednym argumentem; kolejne wartości nie mogą
        // zostać potraktowane przez PowerShell 5.1 jako nieprzypisane pozycje.
        var arguments = new List<string>
        {
            "-ComputerNames", string.Join(",", names),
            "-DiskWarningPercent", diskWarn.ToString(CultureInfo.InvariantCulture),
            "-CertExpiryDays", certDays.ToString(CultureInfo.InvariantCulture),
            "-ThrottleLimit", maxConcurrency.ToString(CultureInfo.InvariantCulture)
        ]);

        var processResult = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (!processResult.Success)
        {
            var detail = string.IsNullOrWhiteSpace(processResult.StandardError)
                ? $"PowerShell zakończył działanie kodem {processResult.ExitCode}."
                : processResult.StandardError.Trim();
            throw new InvalidOperationException($"Wsadowa diagnostyka serwerów nie powiodła się: {detail}");
        }

        var parsed = JsonSerializer.Deserialize<List<ServerHealthSnapshot>>(
            processResult.StandardOutput, AdminPanelJson.Options) ?? [];
        var byName = parsed
            .Where(x => !string.IsNullOrWhiteSpace(x.ComputerName))
            .GroupBy(x => x.ComputerName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var results = new List<ServerHealthSnapshot>(names.Length);
        for (var index = 0; index < names.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = names[index];
            if (!byName.TryGetValue(name, out var item))
            {
                item = new ServerHealthSnapshot
                {
                    ComputerName = name,
                    Status = "Niedostępny",
                    ErrorMessage = "Serwer nie zwrócił wyniku diagnostyki."
                };
            }

            item.ScannedAtLocal = DateTime.Now;
            foreach (var disk in item.Disks)
                disk.IsLow = disk.FreePercent < diskWarn;

            results.Add(item);
            progress?.Report(new ServerScanProgress(
                index + 1, names.Length, name, "Zakończono", 0, maxConcurrency));
        }

        try { await _cache.SaveServersBatchAsync(results, CancellationToken.None); } catch { }
        var online = results.Count(x => x.Status == "Online");
        var stoppedSvc = results.Sum(x => x.StoppedAutoServices.Count);

        await _audit.WriteAsync(
            "Kontrola stanu serwerów",
            string.Join(", ", names),
            "Zakończono",
            $"Serwery: {results.Count}; online: {online}; zatrzymane usługi Auto: {stoppedSvc}; jeden proces PowerShell; limit WinRM: {maxConcurrency}.",
            CancellationToken.None);

        return results;
    }

    public async Task<string> CapturePreCheckAsync(string serverName, CancellationToken cancellationToken = default)
    {
        var host = InputValidation.ValidateComputerName(serverName, nameof(serverName));
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Invoke-ServerMaintenancePrePost.ps1");
        var result = await _powerShell.RunScriptFileAsync(
            scriptPath,
            ["-ComputerName", host, "-Mode", "PreCheck"],
            cancellationToken);
        if (!result.Success)
            throw new InvalidOperationException(result.StandardError.Trim());

        var parsed = JsonSerializer.Deserialize<PrePostResponse>(result.StandardOutput, AdminPanelJson.Options)
            ?? throw new InvalidOperationException("Nie udało się zapisać stanu bazowego usług.");
        await _audit.WriteAsync("Pre-Check serwera", host, "Sukces", parsed.Message, CancellationToken.None);
        return parsed.RunningAutoServicesCsv;
    }

    public async Task<(bool Success, string Message)> VerifyPostCheckAsync(
        string serverName,
        string baselineServicesCsv,
        CancellationToken cancellationToken = default)
    {
        var host = InputValidation.ValidateComputerName(serverName, nameof(serverName));
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Invoke-ServerMaintenancePrePost.ps1");
        var result = await _powerShell.RunScriptFileAsync(
            scriptPath,
            ["-ComputerName", host, "-Mode", "PostCheck", "-BaselineServicesCsv", baselineServicesCsv],
            cancellationToken);
        if (!result.Success)
            throw new InvalidOperationException(result.StandardError.Trim());

        var parsed = JsonSerializer.Deserialize<PrePostResponse>(result.StandardOutput, AdminPanelJson.Options)
            ?? throw new InvalidOperationException("Nie udało się wykonać Post-Check usług.");
        await _audit.WriteAsync("Post-Check serwera", host, parsed.Success ? "Sukces" : "Ostrzeżenie", parsed.Message, CancellationToken.None);
        return (parsed.Success, parsed.Message);
    }

    private sealed class PrePostResponse
    {
        public bool Success { get; init; }
        public string RunningAutoServicesCsv { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
    }

    public async Task<IReadOnlyList<DomainControllerHealthInfo>> GetDomainControllersHealthAsync(CancellationToken cancellationToken = default)
    {
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-DomainControllersHealth.ps1");
        var result = await _powerShell.RunScriptFileAsync(scriptPath, [], cancellationToken);
        if (!result.Success || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            var err = string.IsNullOrWhiteSpace(result.StandardError)
                ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                : result.StandardError.Trim();
            await _audit.WriteAsync("Kontrola kontrolerów domeny", "AD / DC", "Błąd", err, CancellationToken.None);
            throw new InvalidOperationException(err);
        }

        var parsed = JsonSerializer.Deserialize<DomainControllersHealthResponse>(result.StandardOutput, AdminPanelJson.Options);
        var list = parsed?.DomainControllers ?? [];
        var issues = list.Count(x => !string.Equals(x.ReplicationStatus, "OK", StringComparison.OrdinalIgnoreCase));
        await _audit.WriteAsync(
            "Kontrola kontrolerów domeny",
            "AD / DC",
            issues == 0 ? "Sukces" : "Ostrzeżenie",
            $"Sprawdzono {list.Count} kontrolerów domeny; z problemami replikacji: {issues}.",
            CancellationToken.None);
        return list;
    }

    private sealed class DomainControllersHealthResponse
    {
        public List<DomainControllerHealthInfo> DomainControllers { get; init; } = [];
    }

}
