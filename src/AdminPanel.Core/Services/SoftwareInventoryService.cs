using System.Globalization;
using System.IO;
using System.Text.Json;
using AdminPanel.Models;

namespace AdminPanel.Services;

/// <summary>Odczytowa, wsadowa inwentaryzacja zainstalowanego oprogramowania przez WinRM.</summary>
public sealed class SoftwareInventoryService
{
    private readonly PowerShellRunner _powerShell;
    private readonly ApplicationSettingsService _settings;

    public SoftwareInventoryService(PowerShellRunner powerShell, ApplicationSettingsService settings)
    { _powerShell = powerShell; _settings = settings; }

    public async Task<SoftwareInventoryScanResult> ScanAsync(IEnumerable<string> computerNames, CancellationToken cancellationToken = default)
    {
        var names = computerNames.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0) return new SoftwareInventoryScanResult();

        foreach (var name in names) InputValidation.ValidateComputerName(name, nameof(computerNames));
        var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-SoftwareInventoryBatch.ps1");
        if (!File.Exists(path)) throw new FileNotFoundException("Nie znaleziono skryptu inwentaryzacji oprogramowania.", path);

        var result = await _powerShell.RunScriptFileAsync(path,
            ["-ComputerNamesCsv", string.Join(",", names), "-ThrottleLimit", Math.Clamp(_settings.MaxConcurrentTasks, 1, 32).ToString(CultureInfo.InvariantCulture)],
            cancellationToken);

        if (!result.Success)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StandardError)
                ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                : result.StandardError.Trim());

        try
        {
            return JsonSerializer.Deserialize<SoftwareInventoryScanResult>(result.StandardOutput, AdminPanelJson.Options)
                ?? throw new InvalidDataException("Skrypt inwentaryzacji zwrócił pustą odpowiedź.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Nie można odczytać wyniku skanowania oprogramowania. Sprawdź, czy skrypt zwraca poprawny JSON. " +
                $"Początek odpowiedzi PowerShell: {result.StandardOutput[..Math.Min(result.StandardOutput.Length, 300)]}", ex);
        }
    }
}
