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

    public async Task<GpoInventorySnapshot> GetInventoryAsync(CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ADGpoInventory.ps1");
        if (!File.Exists(path)) throw new FileNotFoundException("Nie znaleziono skryptu inwentaryzacji GPO.", path);
        var args = string.IsNullOrWhiteSpace(_settings.DomainController)
            ? Array.Empty<string>()
            : new[] { "-DomainController", _settings.DomainController };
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
