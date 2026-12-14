using System.IO;
using System.Text.Json;
using AdminPanel.Models;

namespace AdminPanel.Services;

/// <summary>Odczytowa diagnostyka DNS, ICMP, WinRM i wybranych portów TCP z komputera administratora.</summary>
public sealed class NetworkDiagnosticsService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;

    public NetworkDiagnosticsService(PowerShellRunner powerShell, AuditLogService audit)
    {
        _powerShell = powerShell;
        _audit = audit;
    }

    public async Task<NetworkDiagnosticResult> TestAsync(
        string computerName, IEnumerable<int>? ports = null, CancellationToken cancellationToken = default)
    {
        var host = InputValidation.ValidateComputerName(computerName, nameof(computerName));
        var selectedPorts = (ports ?? new[] { 5985, 5986, 445, 3389 })
            .Distinct().ToArray();
        if (selectedPorts.Length is < 1 or > 20 || selectedPorts.Any(p => p is < 1 or > 65535))
            throw new ArgumentOutOfRangeException(nameof(ports), "Porty muszą mieścić się w zakresie 1–65535 (maksymalnie 20).");

        var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Test-NetworkTarget.ps1");
        var result = await _powerShell.RunScriptFileAsync(path,
            ["-ComputerName", host, "-PortsCsv", string.Join(",", selectedPorts)],
            cancellationToken);
        if (!result.Success || string.IsNullOrWhiteSpace(result.StandardOutput))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StandardError)
                ? $"Diagnostyka {host} nie powiodła się (kod {result.ExitCode})."
                : result.StandardError.Trim());

        var diagnostic = JsonSerializer.Deserialize<NetworkDiagnosticResult>(result.StandardOutput, AdminPanelJson.Options)
            ?? throw new InvalidDataException("Skrypt diagnostyczny zwrócił nieprawidłowe dane.");
        await _audit.WriteAsync("Diagnostyka sieci", host, "Zakończono",
            $"DNS: {diagnostic.DnsSucceeded}; ping: {diagnostic.PingSucceeded}; WinRM HTTP: {diagnostic.WinRmHttp}; HTTPS: {diagnostic.WinRmHttps}.",
            CancellationToken.None);
        return diagnostic;
    }
}
