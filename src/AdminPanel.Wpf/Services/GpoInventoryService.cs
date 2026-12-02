using System.IO;
using System.Text.Json;
using AdminPanel.Models;

namespace AdminPanel.Services;

/// <summary>Odczytowa inwentaryzacja GPO i ich powiązań z domeną/OU.</summary>
public sealed class GpoInventoryService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly ApplicationSettingsService _settings;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public GpoInventoryService(PowerShellRunner powerShell, AuditLogService audit, ApplicationSettingsService settings)
    {
        _powerShell = powerShell;
        _audit = audit;
        _settings = settings;
    }

    public async Task<string> GetHtmlReportAsync(string gpoId, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(gpoId, out var parsedGuid))
            throw new ArgumentException("Nieprawidłowy identyfikator GPO.", nameof(gpoId));
        var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ADGpoReport.ps1");
        if (!File.Exists(path)) throw new FileNotFoundException("Nie znaleziono skryptu raportu GPO.", path);
        var result = await _powerShell.RunScriptFileAsync(path, ["-Guid", parsedGuid.ToString("D")], cancellationToken);
        if (!result.Success || string.IsNullOrWhiteSpace(result.StandardOutput))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StandardError)
                ? $"Generowanie raportu GPO zakończyło się kodem {result.ExitCode}."
                : result.StandardError.Trim());
        await _audit.WriteAsync("Eksport raportu ustawień GPO", parsedGuid.ToString("D"), "Sukces",
            "Wygenerowano raport HTML w trybie tylko do odczytu.", CancellationToken.None);
        return result.StandardOutput.Trim();
    }

    public async Task<GpoInventorySnapshot> GetInventoryAsync(CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ADGpoInventory.ps1");
        if (!File.Exists(path)) throw new FileNotFoundException("Nie znaleziono skryptu inwentaryzacji GPO.", path);
        var dc = InputValidation.ValidateOptionalDomainController(_settings.DomainController, nameof(_settings.DomainController));
        var args = string.IsNullOrWhiteSpace(dc)
            ? Array.Empty<string>()
            : new[] { "-DomainController", dc };
        var result = await _powerShell.RunScriptFileAsync(path, args, cancellationToken);
        if (!result.Success)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StandardError)
                ? $"Odczyt GPO zakończył się kodem {result.ExitCode}."
                : result.StandardError.Trim());

        var snapshot = JsonSerializer.Deserialize<GpoInventorySnapshot>(result.StandardOutput, JsonOptions)
            ?? throw new InvalidOperationException("Nie udało się odczytać raportu GPO.");
        await _audit.WriteAsync("Odczyt inwentaryzacji GPO", snapshot.Domain, "Sukces",
            $"GPO: {snapshot.Gpos.Count}; powiązania: {snapshot.Links.Count}; ostrzeżenia: {snapshot.Warnings.Count}.", CancellationToken.None);
        return snapshot;
    }
}
