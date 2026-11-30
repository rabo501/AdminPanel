using System.IO;
using System.Text.Json;
using AdminPanel.Models;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

/// <summary>
/// Odczytowa integracja z Active Directory przez zatwierdzony skrypt Windows PowerShell 5.1.
/// Wszystkie zapytania są wykonywane w bieżącym kontekście Windows.
/// </summary>
public sealed class ActiveDirectoryService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly IConfiguration _configuration;

    public ActiveDirectoryService(
        PowerShellRunner powerShell,
        AuditLogService audit,
        IConfiguration configuration)
    {
        _powerShell = powerShell;
        _audit = audit;
        _configuration = configuration;
    }

    public async Task<AdDirectorySnapshot> GetComputersAsync(CancellationToken cancellationToken = default)
    {
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ADComputers.ps1");
        var domainController = _configuration["ActiveDirectory:DomainController"]?.Trim() ?? string.Empty;
        var searchBase = _configuration["ActiveDirectory:SearchBase"]?.Trim() ?? string.Empty;
        var arguments = new List<string>();

        if (!string.IsNullOrWhiteSpace(domainController))
        {
            arguments.Add("-DomainController");
            arguments.Add(domainController);
        }

        if (!string.IsNullOrWhiteSpace(searchBase))
        {
            arguments.Add("-SearchBase");
            arguments.Add(searchBase);
        }

        try
        {
            var result = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken);
            if (!result.Success)
            {
                var message = string.IsNullOrWhiteSpace(result.StandardError)
                    ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                    : result.StandardError.Trim();

                await _audit.WriteAsync(
                    "Odczyt komputerów Active Directory",
                    domainController,
                    "Błąd",
                    message,
                    CancellationToken.None);

                throw new InvalidOperationException(message);
            }

            var snapshot = JsonSerializer.Deserialize<AdDirectorySnapshot>(
                result.StandardOutput,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (snapshot is null)
                throw new InvalidDataException("Active Directory zwróciło pustą lub nieprawidłową odpowiedź.");

            await _audit.WriteAsync(
                "Odczyt komputerów Active Directory",
                snapshot.Domain,
                "Sukces",
                $"Liczba komputerów: {snapshot.Computers.Count}; kontroler domeny: {snapshot.DomainController}.",
                CancellationToken.None);

            return snapshot;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.WriteAsync(
                "Błąd połączenia z Active Directory",
                domainController,
                "Błąd",
                ex.Message,
                CancellationToken.None);
            throw;
        }
    }
}
