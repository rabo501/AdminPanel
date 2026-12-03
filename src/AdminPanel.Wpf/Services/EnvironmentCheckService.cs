using System.IO;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

public sealed record EnvironmentCheckItem(string Component, string Status, string Details, bool Required);

/// <summary>Sprawdza lokalne składniki wymagane do pracy AdminPanel.</summary>
public sealed class EnvironmentCheckService
{
    private readonly IConfiguration _configuration;

    public EnvironmentCheckService(IConfiguration configuration) => _configuration = configuration;

    public async Task<IReadOnlyList<EnvironmentCheckItem>> CheckAsync(CancellationToken cancellationToken = default)
    {
        var items = new List<EnvironmentCheckItem>();
        var windowsPowerShell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"WindowsPowerShell\v1.0\powershell.exe");

        items.Add(new("System operacyjny", OperatingSystem.IsWindows() ? "OK" : "Brak",
            OperatingSystem.IsWindows() ? Environment.OSVersion.VersionString : "AdminPanel wymaga systemu Windows.", true));
        items.Add(new(".NET Desktop Runtime", Environment.Version.Major >= 10 ? "OK" : "Niezgodny",
            $".NET {Environment.Version}; aplikacja wymaga środowiska .NET 10 dla WPF.", true));
        items.Add(new("Architektura", Environment.Is64BitOperatingSystem && Environment.Is64BitProcess ? "OK" : "Niezgodna",
            $"System {(Environment.Is64BitOperatingSystem ? "x64" : "x86")}, proces {(Environment.Is64BitProcess ? "x64" : "x86")}. Zalecana wersja x64.", true));
        items.Add(new("Windows PowerShell 5.1", File.Exists(windowsPowerShell) ? "OK" : "Brak",
            File.Exists(windowsPowerShell) ? windowsPowerShell : "Nie znaleziono Windows PowerShell 5.1.", true));

        var scriptsDirectory = Path.Combine(AppContext.BaseDirectory, "Scripts");
        var requiredScripts = new[]
        {
            "Get-ADComputers.ps1", "Set-ADComputerManagement.ps1",
            "Get-ADUsers.ps1", "Get-ADGroups.ps1", "Get-ADGroupMembers.ps1",
            "Set-ADUserManagement.ps1", "Set-ADUserProperties.ps1", "New-ADUser.ps1",
            "Invoke-ADUserOffboarding.ps1",
            "Get-WorkstationInventory.ps1", "Get-WorkstationInventoryBatch.ps1", "Get-WorkstationDiagnostics.ps1", "Invoke-WorkstationAction.ps1",
            "Get-WindowsUpdates.ps1", "Install-WindowsUpdates.ps1", "Invoke-WindowsUpdateLocalTask.ps1",
            "Get-WorkstationMonitoring.ps1",
            "Get-ServerHealth.ps1", "Get-DomainControllersHealth.ps1", "Invoke-ServerMaintenancePrePost.ps1",
            "Get-ADGpoInventory.ps1", "Get-ADGpoReport.ps1",
            "Get-ADSecurityAudit.ps1", "Get-ADLapsStatus.ps1", "Get-ADLapsPassword.ps1"
        };
        var missingScripts = requiredScripts.Where(name => !File.Exists(Path.Combine(scriptsDirectory, name))).ToArray();
        items.Add(new("Skrypty administracyjne", missingScripts.Length == 0 ? "OK" : "Brak",
            missingScripts.Length == 0 ? $"Znaleziono wszystkie {requiredScripts.Length} wymaganych skryptów." :
                "Brak plików: " + string.Join(", ", missingScripts), true));

        if (!File.Exists(windowsPowerShell))
        {
            items.Add(new("RSAT – moduł ActiveDirectory", "Nie można sprawdzić",
                "Brak Windows PowerShell 5.1 uniemożliwia sprawdzenie modułu RSAT.", true));
            items.Add(new("WinRM", "Nie można sprawdzić",
                "Brak Windows PowerShell 5.1 uniemożliwia sprawdzenie lokalnej konfiguracji WinRM.", true));
            items.Add(new("WinRM do kontrolera domeny", "Nie można sprawdzić",
                "Brak Windows PowerShell 5.1 uniemożliwia test połączenia zdalnego.", true));
            items.Add(new("ExecutionPolicy", "Nie można sprawdzić",
                "Brak Windows PowerShell 5.1 uniemożliwia odczyt polityki wykonywania skryptów.", true));
            items.Add(new("Członkostwo w domenie", "Nie można sprawdzić",
                "Brak Windows PowerShell 5.1 uniemożliwia odczyt informacji o domenie.", false));
            return items;
        }

        try
        {
            var script = """
                [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
                $ErrorActionPreference = 'Stop'
                $ad = 'BRAK'
                try { Import-Module ActiveDirectory -ErrorAction Stop; $ad = 'OK' } catch { $ad = 'BRAK: ' + $_.Exception.Message }
                $lapsModule = 'BRAK'
                try { Import-Module LAPS -ErrorAction Stop; if (Get-Command Get-LapsADPassword -ErrorAction SilentlyContinue) { $lapsModule = 'OK' } else { $lapsModule = 'BRAK: brak cmdletu Get-LapsADPassword' } } catch { $lapsModule = 'BRAK: ' + $_.Exception.Message }
                $gpModule = 'BRAK'
                try { Import-Module GroupPolicy -ErrorAction Stop; $gpModule = 'OK' } catch { $gpModule = 'BRAK: ' + $_.Exception.Message }
                $winrm = 'BRAK'
                try { $svc = Get-Service -Name WinRM -ErrorAction Stop; $winrm = 'OK: ' + $svc.Status } catch { $winrm = 'BRAK: ' + $_.Exception.Message }
                $domain = 'NIE'
                $cim = 'BRAK'
                try {
                    $cs = Get-CimInstance Win32_ComputerSystem -ErrorAction Stop
                    $cim = 'OK'
                    if ($cs.PartOfDomain) { $domain = 'TAK: ' + $cs.Domain }
                } catch {
                    $domain = 'BŁĄD: ' + $_.Exception.Message
                    $cim = 'BŁĄD: ' + $_.Exception.Message
                }
                $remoteWinrm = 'NIE SPRAWDZONO'
                try {
                    $dcName = $env:ADMINPANEL_DC
                    if ([string]::IsNullOrWhiteSpace($dcName)) {
                        $dc = Get-ADDomainController -Discover -Service PrimaryDC -ErrorAction Stop
                        # HostName może być zwrócone jako ADPropertyValueCollection.
                        # Pobieramy pierwszy element i jawnie zamieniamy go na tekst.
                        $hostValue = $dc.HostName
                        if ($hostValue -is [System.Collections.IEnumerable] -and
                            $hostValue -isnot [string]) {
                            $hostValue = @($hostValue)[0]
                        }
                        $dcName = [string]$hostValue
                    }
                    $dcName = [string]$dcName
                    if ([string]::IsNullOrWhiteSpace($dcName)) {
                        throw 'Nie udało się ustalić nazwy kontrolera domeny.'
                    }
                    Test-WSMan -ComputerName $dcName -ErrorAction Stop | Out-Null
                    $remoteWinrm = 'OK: ' + $dcName
                } catch { $remoteWinrm = 'BRAK: ' + $_.Exception.Message }
                $executionPolicy = (Get-ExecutionPolicy).ToString()
                $scriptDir = $env:ADMINPANEL_SCRIPT_DIR
                $motwFiles = @()
                try {
                    $motwFiles = @(Get-ChildItem -LiteralPath $scriptDir -Filter '*.ps1' -File -ErrorAction Stop |
                        Where-Object { Get-Item -LiteralPath $_.FullName -Stream Zone.Identifier -ErrorAction SilentlyContinue } |
                        Select-Object -ExpandProperty Name)
                } catch { }
                $motwText = if ($motwFiles.Count -gt 0) { $motwFiles -join '; ' } else { 'BRAK' }
                [pscustomobject]@{ PowerShellVersion=$PSVersionTable.PSVersion.ToString(); ADModule=$ad; LapsModule=$lapsModule; WinRM=$winrm; Domain=$domain; Cim=$cim; RemoteWinRM=$remoteWinrm; ExecutionPolicy=$executionPolicy; MarkOfTheWeb=$motwText; GroupPolicyModule=$gpModule } | ConvertTo-Json -Compress
                """;
            var configuredDc = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
            var scriptDirectory = Path.Combine(AppContext.BaseDirectory, "Scripts");
            var start = new ProcessStartInfo
            {
                FileName = windowsPowerShell,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            start.EnvironmentVariables["ADMINPANEL_DC"] = configuredDc;
            start.EnvironmentVariables["ADMINPANEL_SCRIPT_DIR"] = scriptDirectory;
            start.ArgumentList.Add("-NoLogo");
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-Command");
            start.ArgumentList.Add(script);

            using var process = new Process { StartInfo = start };
            process.Start();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                throw;
            }
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            if (process.ExitCode != 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? $"Kod PowerShell: {process.ExitCode}" : stderr.Trim());

            using var document = System.Text.Json.JsonDocument.Parse(stdout);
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
                lapsModule.StartsWith("OK", StringComparison.Ordinal) ? "Moduł LAPS i cmdlet Get-LapsADPassword są dostępne." : lapsModule + " Wymagany do odczytu haseł Windows LAPS; starszy LAPS może korzystać z atrybutu AD.", false));
            items.Add(new("RSAT – moduł GroupPolicy", gpModule.StartsWith("OK", StringComparison.Ordinal) ? "OK" : "Brak",
                gpModule.StartsWith("OK", StringComparison.Ordinal) ? "Moduł GroupPolicy jest dostępny; można odczytywać zasady i ich powiązania." : gpModule + " Moduł jest wymagany do inwentaryzacji GPO. Zainstaluj składnik RSAT Group Policy Management Tools zgodnie z polityką organizacji.", true));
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
