using System.IO;
using System.Text.Json;
using AdminPanel.Models;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

/// <summary>Odczyt i zarządzanie obiektami komputerów Active Directory.</summary>
public sealed class ActiveDirectoryService
{
    private static readonly HashSet<string> AllowedComputerActions = new(StringComparer.Ordinal)
    {
        "Enable", "Disable", "Move", "Delete"
    };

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
        var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        var searchBase = InputValidation.ValidateOptionalDistinguishedName(_configuration["ActiveDirectory:SearchBase"], "SearchBase");

        try
        {
            AdDirectorySnapshot snapshot;
            if (OperatingSystem.IsWindows())
            {
                snapshot = await LdapDirectoryReader.GetComputersAsync(domainController, searchBase, cancellationToken);
            }
            else
            {
                var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ADComputers.ps1");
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

                var result = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken);
                if (!result.Success)
                {
                    var message = string.IsNullOrWhiteSpace(result.StandardError)
                        ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                        : result.StandardError.Trim();
                    throw new InvalidOperationException(message);
                }

                snapshot = JsonSerializer.Deserialize<AdDirectorySnapshot>(result.StandardOutput, AdminPanelJson.Options)
                    ?? throw new InvalidDataException("Active Directory zwróciło pustą lub nieprawidłową odpowiedź.");
            }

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

    public async Task<string> ExecuteComputerActionAsync(
        string action,
        string computerName,
        string? targetOu = null,
        CancellationToken cancellationToken = default)
    {
        OperationModeGuard.EnsureWriteAllowed(_configuration, $"AD komputer – {action}");
        if (string.IsNullOrWhiteSpace(action) || !AllowedComputerActions.Contains(action))
            throw new ArgumentOutOfRangeException(nameof(action), "Niedozwolona operacja na komputerze AD.");

        var identity = InputValidation.ValidateComputerName(computerName, nameof(computerName));
        var validatedOu = action == "Move"
            ? InputValidation.ValidateDistinguishedName(targetOu, nameof(targetOu), requireOuPrefix: true)
            : InputValidation.ValidateOptionalDistinguishedName(targetOu, nameof(targetOu), requireOuPrefix: true);

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Set-ADComputerManagement.ps1");
        var args = new List<string> { "-Action", action, "-Identity", identity };
        if (!string.IsNullOrWhiteSpace(validatedOu))
        {
            args.Add("-TargetOu");
            args.Add(validatedOu);
        }

        var dc = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        if (!string.IsNullOrWhiteSpace(dc))
        {
            args.Add("-DomainController");
            args.Add(dc);
        }

        try
        {
            var result = await _powerShell.RunScriptFileAsync(scriptPath, args, cancellationToken);
            if (!result.Success)
            {
                var err = string.IsNullOrWhiteSpace(result.StandardError)
                    ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                    : result.StandardError.Trim();
                throw new InvalidOperationException(err);
            }

            var parsed = JsonSerializer.Deserialize<AdComputerActionResponse>(result.StandardOutput, AdminPanelJson.Options)
                ?? throw new InvalidOperationException("Nie udało się potwierdzić operacji AD.");

            await _audit.WriteAsync($"AD Komputer – {action}", identity, "Sukces", parsed.Message, CancellationToken.None);
            return parsed.Message;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.WriteAsync($"AD Komputer – {action}", identity, "Błąd", ex.Message, CancellationToken.None);
            throw;
        }
    }

    public async Task<ComputerRecoveryInfo> GetRecoveryKeysAsync(string computerName, CancellationToken cancellationToken = default)
    {
        var identity = InputValidation.ValidateComputerName(computerName, nameof(computerName));
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Set-ADComputerManagement.ps1");
        var args = new List<string> { "-Action", "GetRecoveryKeys", "-Identity", identity };
        var dc = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        if (!string.IsNullOrWhiteSpace(dc))
        {
            args.Add("-DomainController");
            args.Add(dc);
        }

        var result = await _powerShell.RunScriptFileAsync(scriptPath, args, cancellationToken);
        if (!result.Success)
        {
            var err = string.IsNullOrWhiteSpace(result.StandardError)
                ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                : result.StandardError.Trim();
            await _audit.WriteAsync("Odczyt kluczy odzyskiwania BitLocker", identity, "Błąd", err, CancellationToken.None);
            throw new InvalidOperationException(err);
        }

        var info = JsonSerializer.Deserialize<ComputerRecoveryInfo>(result.StandardOutput, AdminPanelJson.Options)
            ?? throw new InvalidOperationException("Nie udało się odczytać danych odzyskiwania.");

        await _audit.WriteAsync(
            "Odczyt kluczy odzyskiwania BitLocker",
            identity,
            "Sukces",
            info.BitLockerSummary,
            CancellationToken.None);

        return info;
    }

    private sealed class AdComputerActionResponse
    {
        public bool Success { get; init; }
        public string Message { get; init; } = string.Empty;
    }
}
