using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using AdminPanel.Models;

namespace AdminPanel.Services;

/// <summary>Szybkie akcje zdalne i głęboka diagnostyka stacji roboczych/serwerów.</summary>
public sealed class WorkstationActionService
{
    private static readonly HashSet<string> AllowedActions = new(StringComparer.Ordinal)
    {
        "Restart", "Shutdown", "GpUpdate", "ClearTempCache", "LogoffSession",
        "KillProcess", "ServiceStart", "ServiceStop", "ServiceRestart", "TestConnectivity",
        "SendMessage", "RestartPrintSpooler", "FlushDns", "GetGpResult",
        "InstallPackage", "CleanOldUserProfiles", "CloseSmbOpenFile"
    };


    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly HostInventoryCacheService _cache;
    private readonly ApplicationSettingsService _settings;

    public WorkstationActionService(
        PowerShellRunner powerShell,
        AuditLogService audit,
        HostInventoryCacheService cache,
        ApplicationSettingsService settings)
    {
        _powerShell = powerShell;
        _audit = audit;
        _cache = cache;
        _settings = settings;
    }

    private static string ValidateHost(string computerName) => InputValidation.ValidateComputerName(computerName);

    private static (string CleanReason, string CleanTargetId) ValidateActionInputs(string action, string reason, string targetId)
    {
        if (string.IsNullOrWhiteSpace(action) || !AllowedActions.Contains(action))
            throw new ArgumentOutOfRangeException(nameof(action), "Niedozwolona akcja zdalna.");

        var cleanReason = InputValidation.ValidateSingleLineText(reason, 500, nameof(reason));
        var cleanTarget = (targetId ?? string.Empty).Trim();
        if (InputValidation.ContainsControlChars(cleanTarget))
            throw new ArgumentException("Parametr docelowy zawiera niedozwolone znaki sterujące.", nameof(targetId));

        switch (action)
        {
            case "KillProcess":
                if (!int.TryParse(cleanTarget, NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
                    throw new ArgumentException("Identyfikator procesu (PID) musi być dodatnią liczbą całkowitą.", nameof(targetId));
                cleanTarget = pid.ToString(CultureInfo.InvariantCulture);
                break;

            case "CloseSmbOpenFile":
                if (!ulong.TryParse(cleanTarget, NumberStyles.None, CultureInfo.InvariantCulture, out var fid))
                    throw new ArgumentException("Identyfikator pliku SMB musi być liczbą całkowitą bez znaku.", nameof(targetId));
                cleanTarget = fid.ToString(CultureInfo.InvariantCulture);
                break;

            case "LogoffSession":
                if (!string.IsNullOrEmpty(cleanTarget))
                {
                    if (!int.TryParse(cleanTarget, NumberStyles.None, CultureInfo.InvariantCulture, out var sid) || sid < 0)
                        throw new ArgumentException("Identyfikator sesji musi być nieujemną liczbą całkowitą.", nameof(targetId));
                    cleanTarget = sid.ToString(CultureInfo.InvariantCulture);
                }
                break;

            case "ServiceStart":
            case "ServiceStop":
            case "ServiceRestart":
                cleanTarget = InputValidation.ValidateServiceName(cleanTarget, nameof(targetId));
                break;

            case "SendMessage":
                if (string.IsNullOrWhiteSpace(cleanReason))
                    throw new ArgumentException("Treść komunikatu nie może być pusta.", nameof(reason));
                break;

            case "InstallPackage":
                if (string.IsNullOrWhiteSpace(cleanTarget))
                    throw new ArgumentException("Podaj ścieżkę instalatora (.msi / .exe) lub identyfikator winget:NazwaPaczki.", nameof(targetId));
                if (cleanTarget.StartsWith("winget:", StringComparison.OrdinalIgnoreCase))
                {
                    var wingetId = cleanTarget[7..].Trim();
                    if (!InputValidation.SafeWingetIdRegex.IsMatch(wingetId))
                        throw new ArgumentException("Identyfikator pakietu winget zawiera niedozwolone znaki.", nameof(targetId));
                    cleanTarget = "winget:" + wingetId;
                }
                else
                {
                    if (!Path.IsPathFullyQualified(cleanTarget) ||
                        (!cleanTarget.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) &&
                         !cleanTarget.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                    {
                        throw new ArgumentException("Instalator musi mieć pełną ścieżkę lokalną lub UNC oraz rozszerzenie .msi lub .exe.", nameof(targetId));
                    }
                    if (cleanTarget.IndexOfAny(['"', ';', '|', '&', '`']) >= 0)
                        throw new ArgumentException("Ścieżka instalatora zawiera niedozwolone znaki.", nameof(targetId));
                }
                if (cleanReason.IndexOfAny(['"', ';', '|', '&', '`', '$', '<', '>']) >= 0)
                    throw new ArgumentException("Parametry instalatora zawierają niedozwolone znaki.", nameof(reason));
                break;
        }

        return (cleanReason, cleanTarget);
    }

    public async Task<WorkstationActionResult> ExecuteActionAsync(
        string computerName,
        string action,
        int delaySeconds = 60,
        string reason = "",
        string targetId = "",
        CancellationToken cancellationToken = default)
    {
        if (_settings.ReadOnlyMode && action is not ("TestConnectivity" or "GetGpResult"))
            throw new InvalidOperationException($"Tryb „Tylko do odczytu” blokuje zdalną akcję „{action}”.");
        var host = ValidateHost(computerName);
        var (cleanReason, cleanTarget) = ValidateActionInputs(action, reason, targetId);
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Invoke-WorkstationAction.ps1");

        var args = new List<string>
        {
            "-ComputerName", host,
            "-Action", action,
            "-DelaySeconds", Math.Clamp(delaySeconds, 5, 3650).ToString(CultureInfo.InvariantCulture)
        };
        if (!string.IsNullOrWhiteSpace(cleanReason))
        {
            args.Add("-Reason");
            args.Add(cleanReason);
        }
        if (!string.IsNullOrWhiteSpace(cleanTarget))
        {
            args.Add("-TargetId");
            args.Add(cleanTarget);
        }

        try
        {
            var result = await _powerShell.RunScriptFileAsync(scriptPath, args, cancellationToken);
            WorkstationActionResult? parsed = null;
            if (!string.IsNullOrWhiteSpace(result.StandardOutput))
            {
                try { parsed = JsonSerializer.Deserialize<WorkstationActionResult>(result.StandardOutput, AdminPanelJson.Options); }
                catch { }
            }

            if (!result.Success || parsed is { Success: false })
            {
                var err = parsed?.Message ?? (string.IsNullOrWhiteSpace(result.StandardError)
                    ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                    : result.StandardError.Trim());
                throw new InvalidOperationException(err);
            }

            var response = parsed ?? new WorkstationActionResult
            {
                Success = true,
                ComputerName = host,
                Action = action,
                Message = "Operacja wykonana."
            };

            await _audit.WriteAsync($"Zdalna akcja – {action}", host, "Sukces", response.Message, CancellationToken.None);
            return response;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.WriteAsync($"Zdalna akcja – {action}", host, "Błąd", ex.Message, CancellationToken.None);
            throw;
        }
    }

    public async Task<WorkstationDiagnosticsResult> GetDiagnosticsAsync(
        string computerName,
        CancellationToken cancellationToken = default)
    {
        var host = ValidateHost(computerName);
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-WorkstationDiagnostics.ps1");

        var result = await _powerShell.RunScriptFileAsync(scriptPath, ["-ComputerName", host], cancellationToken);
        var parsed = !string.IsNullOrWhiteSpace(result.StandardOutput)
            ? JsonSerializer.Deserialize<WorkstationDiagnosticsResult>(result.StandardOutput, AdminPanelJson.Options)
            : null;

        if (parsed is null)
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StandardError)
                ? "Nie udało się pobrać diagnostyki stacji."
                : result.StandardError.Trim());
        }

        await _audit.WriteAsync(
            "Diagnostyka zdalna stacji",
            host,
            parsed.Success ? "Sukces" : "Błąd",
            parsed.Success
                ? $"Procesy: {parsed.Processes.Count}, Usługi: {parsed.Services.Count}, Zdarzenia: {parsed.Events.Count}"
                : parsed.ErrorMessage,
            CancellationToken.None);

        return parsed;
    }

    public async Task<string> SendWakeOnLanAsync(string computerName, string? knownMacAddresses = null, CancellationToken cancellationToken = default)
    {
        if (_settings.ReadOnlyMode)
            throw new InvalidOperationException("Tryb „Tylko do odczytu” blokuje Wake-on-LAN.");
        var host = ValidateHost(computerName);
        var macSource = string.IsNullOrWhiteSpace(knownMacAddresses)
            ? await _cache.GetMacAddressesAsync(host, cancellationToken)
            : knownMacAddresses;

        if (string.IsNullOrWhiteSpace(macSource))
            throw new InvalidOperationException("Brak zapisanego adresu MAC dla tego komputera. Wykonaj najpierw skanowanie, gdy stacja jest włączona.");

        var macList = macSource.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var sentCount = 0;

        foreach (var rawMac in macList)
        {
            var hex = Regex.Replace(rawMac, "[^0-9A-Fa-f]", string.Empty);
            if (hex.Length != 12) continue;

            var macBytes = Convert.FromHexString(hex);
            var packet = new byte[6 + 16 * 6];
            for (var i = 0; i < 6; i++) packet[i] = 0xFF;
            for (var i = 0; i < 16; i++) Array.Copy(macBytes, 0, packet, 6 + i * 6, 6);

            using var udp = new UdpClient { EnableBroadcast = true };
            await udp.SendAsync(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, 9));
            sentCount++;
        }

        if (sentCount == 0)
            throw new InvalidOperationException($"Nie rozpoznano poprawnego adresu MAC ({macSource}).");

        var msg = $"Wysłano pakiet Wake-on-LAN na {sentCount} adres(ów) MAC ({macSource}).";
        await _audit.WriteAsync("Wake-on-LAN", host, "Sukces", msg, CancellationToken.None);
        return msg;
    }

    public async Task LaunchRemoteDesktopAsync(string computerName)
    {
        var host = ValidateHost(computerName);
        var clientPath = InputValidation.ResolveRemoteDesktopExecutable(_settings.RemoteDesktopClientPath);
        StartExternalTool(clientPath, [$"/v:{host}"], "klienta RDP");

        await _audit.WriteAsync("Uruchomienie sesji RDP", host, "Sukces", $"Klient: {clientPath}", CancellationToken.None);
    }

    public async Task LaunchRemoteAssistanceAsync(string computerName)
    {
        var host = ValidateHost(computerName);
        var msraPath = InputValidation.ResolveSystemExecutable("msra.exe");
        StartExternalTool(msraPath, ["/offerra", host], "Pomocy zdalnej (MSRA)");

        await _audit.WriteAsync("Uruchomienie Pomocy zdalnej (MSRA)", host, "Sukces", $"Program: {msraPath}; argument: /offerra {host}", CancellationToken.None);
    }

    private static void StartExternalTool(string executablePath, IReadOnlyList<string> arguments, string toolLabel)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executablePath)!
        };
        foreach (var arg in arguments)
            startInfo.ArgumentList.Add(arg);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
                throw new InvalidOperationException($"System nie uruchomił procesu {toolLabel}: {executablePath}");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 740)
        {
            var elevatedStartInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(executablePath)!
            };
            foreach (var arg in arguments)
                elevatedStartInfo.ArgumentList.Add(arg);

            try
            {
                using var elevatedProcess = Process.Start(elevatedStartInfo);
                if (elevatedProcess is null)
                    throw new InvalidOperationException($"System nie uruchomił procesu {toolLabel}: {executablePath}");
            }
            catch (Win32Exception canceledEx) when (canceledEx.NativeErrorCode == 1223)
            {
                throw new InvalidOperationException($"Uruchomienie {toolLabel} zostało anulowane w oknie kontroli konta użytkownika (UAC).", canceledEx);
            }
            catch (Win32Exception elevationEx) when (elevationEx.NativeErrorCode == 740)
            {
                throw new InvalidOperationException(
                    $"System Windows wymaga podniesienia uprawnień dla „{executablePath}” (błąd 740). Uruchom AdminPanel bezpośrednio jako administrator albo sprawdź zasady UAC / zgodności aplikacji (RUNASADMIN) dla tego pliku.",
                    elevationEx);
            }
        }
    }
}
