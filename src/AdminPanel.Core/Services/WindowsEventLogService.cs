using System.IO;
using System.Text.Json;
using AdminPanel.Models;

namespace AdminPanel.Services;

/// <summary>Odczyt zdalnych dzienników System i Application bez modyfikowania komputerów.</summary>
public sealed class WindowsEventLogService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;

    public WindowsEventLogService(PowerShellRunner powerShell, AuditLogService audit)
    {
        _powerShell = powerShell;
        _audit = audit;
    }

    public async Task<IReadOnlyList<RemoteEventLogResult>> ReadAsync(
        string computerName, string logName = "System", int hours = 24, int maxEvents = 100,
        CancellationToken cancellationToken = default)
    {
        var host = InputValidation.ValidateComputerName(computerName, nameof(computerName));
        if (logName is not ("System" or "Application"))
            throw new ArgumentOutOfRangeException(nameof(logName), "Dozwolone dzienniki: System lub Application.");
        if (hours is < 1 or > 720) throw new ArgumentOutOfRangeException(nameof(hours));
        if (maxEvents is < 10 or > 1000) throw new ArgumentOutOfRangeException(nameof(maxEvents));

        var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-RemoteEventLogs.ps1");
        var result = await _powerShell.RunScriptFileAsync(path,
            ["-ComputerName", host, "-LogName", logName, "-Hours", hours.ToString(), "-MaxEvents", maxEvents.ToString()],
            cancellationToken);
        if (!result.Success || string.IsNullOrWhiteSpace(result.StandardOutput))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StandardError)
                ? $"Odczyt dziennika na {host} nie powiódł się (kod {result.ExitCode})."
                : result.StandardError.Trim());

        var entries = JsonSerializer.Deserialize<List<RemoteEventLogResult>>(result.StandardOutput, AdminPanelJson.Options) ?? [];
        await _audit.WriteAsync("Odczyt dziennika zdarzeń Windows", host, "Sukces",
            $"Dziennik: {logName}; zakres: {hours} h; pobrano: {entries.Count}.", CancellationToken.None);
        return entries;
    }
}
