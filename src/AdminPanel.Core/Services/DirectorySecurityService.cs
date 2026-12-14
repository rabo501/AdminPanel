using System.IO;
using System.Text.Json;
using AdminPanel.Models;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

public sealed class DirectorySecurityService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly IConfiguration _configuration;
    private readonly ApplicationSettingsService _settings;

    public DirectorySecurityService(PowerShellRunner powerShell, AuditLogService audit,
        IConfiguration configuration, ApplicationSettingsService settings)
    {
        _powerShell = powerShell;
        _audit = audit;
        _configuration = configuration;
        _settings = settings;
    }

    public async Task<SecurityAuditSnapshot> RunAuditAsync(CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ADSecurityAudit.ps1");
        var args = new List<string> { "-InactiveDays", _settings.InactiveAccountDays.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        AddDirectoryArgs(args);
        var result = await _powerShell.RunScriptFileAsync(path, args, cancellationToken);
        if (!result.Success)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StandardError)
                ? $"Audyt AD zakończył się kodem {result.ExitCode}." : result.StandardError.Trim());

        var snapshot = JsonSerializer.Deserialize<SecurityAuditSnapshot>(result.StandardOutput, AdminPanelJson.Options)
            ?? throw new InvalidDataException("Audyt AD zwrócił pusty wynik.");
        await _audit.WriteAsync("Audyt bezpieczeństwa Active Directory", snapshot.Domain, "Sukces",
            $"Ustalenia: {snapshot.Findings.Count}; krytyczne: {snapshot.CriticalCount}; wysokie: {snapshot.HighCount}; średnie: {snapshot.MediumCount}.",
            CancellationToken.None);
        return snapshot;
    }

    public async Task<IReadOnlyList<LapsComputerStatus>> GetLapsStatusesAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Natywny odczyt LAPS przez LDAP wymaga Windows.");

        var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        var searchBase = InputValidation.ValidateOptionalDistinguishedName(_configuration["ActiveDirectory:SearchBase"], "SearchBase");
        var computers = await LdapDirectoryReader.GetLapsStatusesAsync(domainController, searchBase, cancellationToken);
        await _audit.WriteAsync("Kontrola stanu Windows LAPS", "Domena", "Sukces",
            $"Sprawdzono {computers.Count} aktywnych kont komputerów. Bez danych LAPS: {computers.Count(x => x.Status == "Brak danych")}.");
        return computers;
    }

    public async Task<LapsPasswordResult> RevealLapsPasswordAsync(string computerName, CancellationToken cancellationToken = default)
    {
        var host = InputValidation.ValidateComputerName(computerName, nameof(computerName));
        // Rejestrujemy próbę przed odczytem sekretu. W audycie nie zapisujemy hasła.
        await _audit.WriteAsync("Odczyt hasła LAPS – próba", host, "Ostrzeżenie",
            "Administrator zażądał jawnego odczytu hasła. Sekret nie jest zapisywany w audycie.");
        try
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("Natywny odczyt LAPS przez LDAP wymaga Windows.");

            var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
            var searchBase = InputValidation.ValidateOptionalDistinguishedName(_configuration["ActiveDirectory:SearchBase"], "SearchBase");
            LapsPasswordResult password;
            try
            {
                password = await LdapDirectoryReader.RevealLapsPasswordAsync(host, domainController, searchBase, cancellationToken);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("wyłącznie w postaci zaszyfrowanej", StringComparison.OrdinalIgnoreCase))
            {
                // Zaszyfrowane Windows LAPS wymaga kontrolowanego odszyfrowania przez moduł LAPS.
                var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ADLapsPassword.ps1");
                var args = new List<string> { "-Identity", host };
                AddDomainController(args);
                var result = await _powerShell.RunScriptFileAsync(path, args, cancellationToken);
                if (!result.Success)
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StandardError)
                        ? $"Odczyt hasła LAPS zakończył się kodem {result.ExitCode}." : result.StandardError.Trim());
                password = JsonSerializer.Deserialize<LapsPasswordResult>(result.StandardOutput, AdminPanelJson.Options)
                    ?? throw new InvalidDataException("Nie udało się odczytać odpowiedzi LAPS.");
            }
            if (string.IsNullOrWhiteSpace(password.Password))
                throw new InvalidDataException("LAPS nie zwrócił hasła.");
            await _audit.WriteAsync("Odczyt hasła LAPS", computerName, "Sukces",
                $"Odczytano hasło dla konta {password.Account}; termin rotacji: {password.ExpirationDate}. Sekret pominięto.");
            return password;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.WriteAsync("Odczyt hasła LAPS", computerName, "Błąd",
                $"{ex.GetType().Name}: {ex.Message}");
            throw;
        }
    }

    private void AddDirectoryArgs(List<string> args)
    {
        AddDomainController(args);
        var searchBase = InputValidation.ValidateOptionalDistinguishedName(_configuration["ActiveDirectory:SearchBase"], "SearchBase");
        if (!string.IsNullOrWhiteSpace(searchBase)) { args.Add("-SearchBase"); args.Add(searchBase); }
    }

    private void AddDomainController(List<string> args)
    {
        var dc = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        if (!string.IsNullOrWhiteSpace(dc)) { args.Add("-DomainController"); args.Add(dc); }
    }

}
