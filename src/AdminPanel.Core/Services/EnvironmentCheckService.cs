using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

public sealed record EnvironmentCheckItem(string Component, string Status, string Details, bool Required);

/// <summary>
/// Sprawdza lokalne wymagania uruchomieniowe (Windows PowerShell 5.1, RSAT ActiveDirectory,
/// GroupPolicy, LAPS, WinRM, dostęp do kontrolera domeny oraz znaczniki MOTW).
/// </summary>
public sealed class EnvironmentCheckService
{
    private readonly IConfiguration _configuration;
    private readonly PowerShellRunner _powerShell;

    public EnvironmentCheckService(IConfiguration configuration, PowerShellRunner powerShell)
    {
        _configuration = configuration;
        _powerShell = powerShell;
    }

    public async Task<IReadOnlyList<EnvironmentCheckItem>> CheckAsync(CancellationToken cancellationToken = default)
    {
        var items = new List<EnvironmentCheckItem>();

        if (!OperatingSystem.IsWindows())
        {
            items.Add(new("System operacyjny", "Błąd", "AdminPanel wymaga systemu Windows z obsługą RSAT i WinRM.", true));
            return items;
        }

        items.Add(new("System operacyjny", "OK", Environment.OSVersion.VersionString, true));

        var windowsPowerShell = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"WindowsPowerShell\v1.0\powershell.exe");

        if (!File.Exists(windowsPowerShell))
        {
            items.Add(new("Windows PowerShell 5.1", "Brak", $"Nie znaleziono pliku: {windowsPowerShell}", true));
            return items;
        }

        var scriptDirectory = Path.Combine(AppContext.BaseDirectory, "Scripts");
        var diagScriptPath = Path.Combine(scriptDirectory, "Get-EnvironmentDiagnostics.ps1");
        if (!File.Exists(diagScriptPath))
        {
            items.Add(new("Skrypt diagnostyki środowiska", "Brak", $"Nie znaleziono pliku: {diagScriptPath}", true));
            return items;
        }

        try
        {
            var configuredDc = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
            var args = new List<string> { "-ScriptDirectory", scriptDirectory };
            if (!string.IsNullOrWhiteSpace(configuredDc))
            {
                args.Add("-DomainController");
                args.Add(configuredDc);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));

            var result = await _powerShell.RunScriptFileAsync(diagScriptPath, args, timeout.Token);
            if (!result.Success || string.IsNullOrWhiteSpace(result.StandardOutput))
            {
                var detail = string.IsNullOrWhiteSpace(result.StandardError)
                    ? $"Kod PowerShell: {result.ExitCode}"
                    : result.StandardError.Trim();
                throw new InvalidOperationException(detail);
            }

            using var document = JsonDocument.Parse(result.StandardOutput);
            var root = document.RootElement;
            string Read(string name) => root.TryGetProperty(name, out var value) ? value.GetString() ?? string.Empty : string.Empty;

            var version = Read("PowerShellVersion");
            var ad = Read("ADModule");
            var lapsModule = Read("LapsModule");
            var gpModule = Read("GroupPolicyModule");
            var winrm = Read("WinRM");
            var domain = Read("Domain");
            var cim = Read("Cim");
            var remoteWinrm = Read("RemoteWinRM");
            var executionPolicy = Read("ExecutionPolicy");
            var markOfTheWeb = Read("MarkOfTheWeb");

            items.Add(new("Wersja PowerShell", version.StartsWith("5.1", StringComparison.Ordinal) ? "OK" : "Niezgodna",
                $"Wykryto Windows PowerShell {version}. Moduły administracyjne AdminPanel wymagają wersji 5.1.", true));
            items.Add(new("RSAT – moduł ActiveDirectory", ad.StartsWith("OK", StringComparison.Ordinal) ? "OK" : "Brak",
                ad.StartsWith("OK", StringComparison.Ordinal)
                    ? "Moduł ActiveDirectory został zaimportowany."
                    : ad + " Instalacja RSAT: Add-WindowsCapability -Online -Name Rsat.ActiveDirectory.DS-LDS.Tools~~~~0.0.1.0 (PowerShell uruchomiony jako administrator).", true));
            items.Add(new("Windows LAPS PowerShell", lapsModule.StartsWith("OK", StringComparison.Ordinal) ? "OK" : "Opcjonalny",
                lapsModule.StartsWith("OK", StringComparison.Ordinal)
                    ? "Moduł LAPS i cmdlet Get-LapsADPassword są dostępne."
                    : lapsModule + " Wymagany do odczytu haseł Windows LAPS; starszy LAPS może korzystać z atrybutu AD.", false));
            items.Add(new("RSAT – moduł GroupPolicy", gpModule.StartsWith("OK", StringComparison.Ordinal) ? "OK" : "Brak",
                gpModule.StartsWith("OK", StringComparison.Ordinal)
                    ? "Moduł GroupPolicy jest dostępny; można odczytywać zasady i ich powiązania."
                    : gpModule + " Moduł jest wymagany do inwentaryzacji GPO. Zainstaluj składnik RSAT Group Policy Management Tools zgodnie z polityką organizacji.", true));
            items.Add(new("CIM / Get-CimInstance", cim == "OK" ? "OK" : "Błąd",
                cim == "OK" ? "Zapytanie CIM do lokalnego systemu zakończyło się poprawnie." : cim, true));
            items.Add(new("WinRM do kontrolera domeny", remoteWinrm.StartsWith("OK", StringComparison.Ordinal) ? "OK" : "Ostrzeżenie",
                remoteWinrm.StartsWith("OK", StringComparison.Ordinal)
                    ? remoteWinrm + " Test wykonano do kontrolera domeny; stacje docelowe również muszą mieć skonfigurowany WinRM."
                    : remoteWinrm + " Sprawdź usługę WinRM, zaporę i zasady remoting na kontrolerze oraz stacjach docelowych.", true));
            var policyAllowed = executionPolicy is "RemoteSigned" or "Unrestricted" or "Bypass";
            items.Add(new("ExecutionPolicy", policyAllowed ? "OK" : "Ostrzeżenie",
                $"Efektywna polityka: {executionPolicy}. AdminPanel nie wymusza obejścia polityki; przy AllSigned wymagane jest podpisanie skryptów zaufanym certyfikatem.", true));
            items.Add(new("Znacznik pobrania skryptów (MOTW)", markOfTheWeb == "BRAK" ? "OK" : "Ostrzeżenie",
                markOfTheWeb == "BRAK" ? "Nie wykryto znaczników Zone.Identifier w skryptach aplikacji." :
                $"Wykryto znaczniki Zone.Identifier: {markOfTheWeb}. Przy RemoteSigned mogą blokować uruchomienie skryptów; należy usunąć znacznik wyłącznie po zweryfikowaniu pochodzenia plików i zgodnie z polityką organizacji.", true));
            items.Add(new("WinRM", winrm.StartsWith("OK", StringComparison.Ordinal) ? "OK" : "Ostrzeżenie",
                winrm.StartsWith("OK: ", StringComparison.Ordinal) && winrm.Length > 4
                    ? $"Usługa WinRM jest zainstalowana (stan: {winrm[4..]}). Do zdalnych operacji wymagany jest również poprawnie skonfigurowany WinRM na stacjach docelowych."
                    : winrm, true));
            items.Add(new("Członkostwo w domenie", domain.StartsWith("TAK", StringComparison.Ordinal) ? "OK" : "Ostrzeżenie",
                domain, false));
        }
        catch (Exception ex)
        {
            items.Add(new("Diagnostyka PowerShell / RSAT / WinRM", "Błąd", ex.Message, true));
        }

        var pwsh = FindOnPath("pwsh.exe");
        items.Add(new("PowerShell 7", pwsh is null ? "Opcjonalny" : "Zainstalowany",
            pwsh ?? "PowerShell 7 nie jest wymagany. AdminPanel używa Windows PowerShell 5.1 do modułu ActiveDirectory.", false));

        return items;
    }

    private static string? FindOnPath(string executable)
    {
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator);
        return paths.Select(path => Path.Combine(path.Trim(), executable))
            .FirstOrDefault(File.Exists);
    }
}
