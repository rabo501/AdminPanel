using System.IO;
using System.Text.Json;
using AdminPanel.Models;

namespace AdminPanel.Services;

public sealed class DiskCleanupService
{
    private readonly PowerShellRunner _powerShell;
    private readonly ApplicationSettingsService _settings;
    private readonly string _scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Invoke-DiskCleanup.ps1");

    public DiskCleanupService(PowerShellRunner powerShell, ApplicationSettingsService settings)
    {
        _powerShell = powerShell;
        _settings = settings;
    }

    public async Task<DiskCleanupScanResult> ScanAsync(string computerName, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(["-Mode", "Scan", "-ComputerName", ValidateComputerName(computerName)], cancellationToken);
        var scan = JsonSerializer.Deserialize<DiskCleanupScanResult>(ExtractJson(result.StandardOutput), AdminPanelJson.Options)
            ?? throw new InvalidOperationException("Nie udało się odczytać wyników skanowania dysku.");
        if (!scan.Success) throw new InvalidOperationException(scan.Message ?? "Skanowanie nie powiodło się.");
        return scan;
    }

    public async Task<DiskCleanupExecutionResult> CleanAsync(string computerName, IEnumerable<string> categories, CancellationToken cancellationToken = default)
    {
        if (_settings.ReadOnlyMode)
            throw new InvalidOperationException("Tryb „Tylko do odczytu” blokuje oczyszczanie dysku.");
        var selected = categories.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (selected.Length == 0) throw new ArgumentException("Wybierz co najmniej jedną kategorię oczyszczania.", nameof(categories));
        var args = new List<string> { "-Mode", "Clean", "-ComputerName", ValidateComputerName(computerName), "-Categories" };
        args.Add(string.Join(",", selected));
        var result = await RunAsync(args, cancellationToken);
        var execution = JsonSerializer.Deserialize<DiskCleanupExecutionResult>(ExtractJson(result.StandardOutput), AdminPanelJson.Options)
            ?? throw new InvalidOperationException("Nie udało się odczytać wyniku oczyszczania.");
        if (!execution.Success) throw new InvalidOperationException(execution.Message ?? "Oczyszczanie nie powiodło się.");
        return execution;
    }

    public async Task<string> RemoveDriverAsync(string computerName, string publishedName, CancellationToken cancellationToken = default)
    {
        if (_settings.ReadOnlyMode)
            throw new InvalidOperationException("Tryb „Tylko do odczytu” blokuje usuwanie pakietów sterowników.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(publishedName, @"^oem[0-9]+\.inf$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new ArgumentException("Nieprawidłowa nazwa pakietu sterownika.", nameof(publishedName));
        var result = await RunAsync(["-Mode", "RemoveDriver", "-ComputerName", ValidateComputerName(computerName), "-PublishedName", publishedName], cancellationToken);
        using var document = JsonDocument.Parse(ExtractJson(result.StandardOutput));
        var root = document.RootElement;
        if (root.TryGetProperty("Success", out var success) && !success.GetBoolean())
            throw new InvalidOperationException(root.TryGetProperty("Message", out var message) ? message.GetString() : "Nie udało się usunąć sterownika.");
        return root.TryGetProperty("Message", out var text) ? text.GetString() ?? "Zakończono." : "Zakończono.";
    }

    private async Task<PowerShellResult> RunAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        if (!File.Exists(_scriptPath)) throw new FileNotFoundException("Nie znaleziono skryptu oczyszczania.", _scriptPath);
        var result = await _powerShell.RunScriptFileAsync(_scriptPath, arguments, cancellationToken);
        if (!result.Success)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError);
        return result;
    }

    private static string ValidateComputerName(string value)
    {
        var name = value.Trim();
        return name is "." or "localhost" ? name : InputValidation.ValidateComputerName(name, nameof(value));
    }

    private static string ExtractJson(string output)
    {
        var text = output.Trim();
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end < start) throw new InvalidOperationException("Skrypt nie zwrócił prawidłowego JSON. " + text);
        return text[start..(end + 1)];
    }
}