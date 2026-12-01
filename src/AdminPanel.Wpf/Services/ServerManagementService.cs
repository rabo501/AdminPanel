using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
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
    private static readonly Regex SafeComputerName = new(
        @"^[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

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

        var invalid = names.FirstOrDefault(n => !SafeComputerName.IsMatch(n));
        if (invalid is not null)
            throw new ArgumentException($"Nieprawidłowa nazwa serwera: {invalid}");

        var maxConcurrency = _settings.MaxConcurrentTasks;
        var diskWarn = _settings.DiskWarningThresholdPercent;
        var certDays = _settings.CertificateExpiryDays;
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ServerHealth.ps1");

        using var semaphore = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        var active = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var completed = 0;

        var tasks = names.Select(async name =>
        {
            await semaphore.WaitAsync(cancellationToken);
            active.TryAdd(name, 0);
            progress?.Report(new ServerScanProgress(Volatile.Read(ref completed), names.Length, name, "Skanowanie", active.Count, maxConcurrency));
            try
            {
                var result = await _powerShell.RunScriptFileAsync(
                    scriptPath,
                    [
                        "-ComputerName", name,
                        "-DiskWarningPercent", diskWarn.ToString(CultureInfo.InvariantCulture),
                        "-CertExpiryDays", certDays.ToString(CultureInfo.InvariantCulture)
                    ],
                    cancellationToken);

                ServerHealthSnapshot item;
                if (!result.Success || string.IsNullOrWhiteSpace(result.StandardOutput))
                {
                    item = new ServerHealthSnapshot
                    {
                        ComputerName = name,
                        Status = "Błąd",
                        ErrorMessage = string.IsNullOrWhiteSpace(result.StandardError)
                            ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                            : result.StandardError.Trim(),
                        ScannedAtLocal = DateTime.Now
                    };
                }
                else
                {
                    item = JsonSerializer.Deserialize<ServerHealthSnapshot>(result.StandardOutput, JsonOptions)
                        ?? new ServerHealthSnapshot { ComputerName = name, Status = "Błąd", ErrorMessage = "Nieprawidłowy JSON odpowiedzi." };
                    item.ScannedAtLocal = DateTime.Now;
                    foreach (var d in item.Disks)
                        d.IsLow = d.FreePercent < diskWarn;
                }

                try { await _cache.SaveServerAsync(item, CancellationToken.None); } catch { }
                return item;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new ServerHealthSnapshot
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
                var done = Interlocked.Increment(ref completed);
                progress?.Report(new ServerScanProgress(done, names.Length, name, "Zakończono", active.Count, maxConcurrency));
                semaphore.Release();
            }
        }).ToArray();

        var results = await Task.WhenAll(tasks);
        var online = results.Count(x => x.Status == "Online");
        var stoppedSvc = results.Sum(x => x.StoppedAutoServices.Count);

        await _audit.WriteAsync(
            "Kontrola stanu serwerów",
            string.Join(", ", names),
            "Zakończono",
            $"Serwery: {results.Length}; online: {online}; zatrzymane usługi Auto: {stoppedSvc}.",
            CancellationToken.None);

        return results;
    }

    public async Task<string> CapturePreCheckAsync(string serverName, CancellationToken cancellationToken = default)
    {
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Invoke-ServerMaintenancePrePost.ps1");
        var result = await _powerShell.RunScriptFileAsync(
            scriptPath,
            ["-ComputerName", serverName, "-Mode", "PreCheck"],
            cancellationToken);
        if (!result.Success)
            throw new InvalidOperationException(result.StandardError.Trim());

        var parsed = JsonSerializer.Deserialize<PrePostResponse>(result.StandardOutput, JsonOptions)
            ?? throw new InvalidOperationException("Nie udało się zapisać stanu bazowego usług.");
        await _audit.WriteAsync("Pre-Check serwera", serverName, "Sukces", parsed.Message, CancellationToken.None);
        return parsed.RunningAutoServicesCsv;
    }

    public async Task<(bool Success, string Message)> VerifyPostCheckAsync(
        string serverName,
        string baselineServicesCsv,
        CancellationToken cancellationToken = default)
    {
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Invoke-ServerMaintenancePrePost.ps1");
        var result = await _powerShell.RunScriptFileAsync(
            scriptPath,
            ["-ComputerName", serverName, "-Mode", "PostCheck", "-BaselineServicesCsv", baselineServicesCsv],
            cancellationToken);
        if (!result.Success)
            throw new InvalidOperationException(result.StandardError.Trim());

        var parsed = JsonSerializer.Deserialize<PrePostResponse>(result.StandardOutput, JsonOptions)
            ?? throw new InvalidOperationException("Nie udało się wykonać Post-Check usług.");
        await _audit.WriteAsync("Post-Check serwera", serverName, parsed.Success ? "Sukces" : "Ostrzeżenie", parsed.Message, CancellationToken.None);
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

        var parsed = JsonSerializer.Deserialize<DomainControllersHealthResponse>(result.StandardOutput, JsonOptions);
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
