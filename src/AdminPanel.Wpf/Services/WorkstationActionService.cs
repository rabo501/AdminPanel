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
    private static readonly Regex SafeComputerName = new(
        @"^[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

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

    private static void ValidateHost(string computerName)
    {
        if (string.IsNullOrWhiteSpace(computerName) || !SafeComputerName.IsMatch(computerName.Trim()))
            throw new ArgumentException($"Nieprawidłowa nazwa komputera: {computerName}");
    }

    public async Task<WorkstationActionResult> ExecuteActionAsync(
        string computerName,
        string action,
        int delaySeconds = 60,
        string reason = "",
        string targetId = "",
        CancellationToken cancellationToken = default)
    {
        ValidateHost(computerName);
        var host = computerName.Trim();
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Invoke-WorkstationAction.ps1");

        var args = new List<string>
        {
            "-ComputerName", host,
            "-Action", action,
            "-DelaySeconds", Math.Clamp(delaySeconds, 5, 3600).ToString(CultureInfo.InvariantCulture)
        };
        if (!string.IsNullOrWhiteSpace(reason))
        {
            args.Add("-Reason");
            args.Add(reason.Trim());
        }
        if (!string.IsNullOrWhiteSpace(targetId))
        {
            args.Add("-TargetId");
            args.Add(targetId.Trim());
        }

        try
        {
            var result = await _powerShell.RunScriptFileAsync(scriptPath, args, cancellationToken);
            WorkstationActionResult? parsed = null;
            if (!string.IsNullOrWhiteSpace(result.StandardOutput))
            {
                try { parsed = JsonSerializer.Deserialize<WorkstationActionResult>(result.StandardOutput, JsonOptions); }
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
        ValidateHost(computerName);
        var host = computerName.Trim();
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-WorkstationDiagnostics.ps1");

        var result = await _powerShell.RunScriptFileAsync(scriptPath, ["-ComputerName", host], cancellationToken);
        var parsed = !string.IsNullOrWhiteSpace(result.StandardOutput)
            ? JsonSerializer.Deserialize<WorkstationDiagnosticsResult>(result.StandardOutput, JsonOptions)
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
        ValidateHost(computerName);
        var host = computerName.Trim();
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
        ValidateHost(computerName);
        var host = computerName.Trim();
        var client = _settings.RemoteDesktopClientPath;
        Process.Start(new ProcessStartInfo
        {
            FileName = client,
            Arguments = $"/v:{host}",
            UseShellExecute = true
        });
        await _audit.WriteAsync("Uruchomienie sesji RDP", host, "Sukces", $"Klient: {client}", CancellationToken.None);
    }

    public async Task LaunchRemoteAssistanceAsync(string computerName)
    {
        ValidateHost(computerName);
        var host = computerName.Trim();

        // Nie polegamy na wyszukiwaniu msra.exe przez PATH/ShellExecute.
        // Sysnative pozwala 32-bitowemu procesowi dotrzeć do natywnego System32.
        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var candidates = new List<string>();
        if (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess)
            candidates.Add(Path.Combine(windowsDirectory, "Sysnative", "msra.exe"));
        candidates.Add(Path.Combine(systemDirectory, "msra.exe"));
        candidates.Add(Path.Combine(windowsDirectory, "System32", "msra.exe"));

        var msraPath = candidates.Distinct(StringComparer.OrdinalIgnoreCase).FirstOrDefault(File.Exists);
        if (msraPath is null)
        {
            throw new FileNotFoundException(
                "Nie znaleziono msra.exe w katalogu systemowym Windows. Sprawdź, czy składnik Pomoc zdalna jest dostępny i zainstalowany w tej wersji systemu.",
                candidates.FirstOrDefault() ?? "msra.exe");
        }

        var process = Process.Start(new ProcessStartInfo
        {
            FileName = msraPath,
            Arguments = $"/offerra {host}",
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(msraPath)!
        });
        if (process is null)
            throw new InvalidOperationException($"System nie uruchomił procesu Pomocy zdalnej: {msraPath}");

        await _audit.WriteAsync("Uruchomienie Pomocy zdalnej (MSRA)", host, "Sukces", $"Program: {msraPath}; argument: /offerra {host}", CancellationToken.None);
    }
}
