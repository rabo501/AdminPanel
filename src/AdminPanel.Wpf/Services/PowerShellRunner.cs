using System.Diagnostics;
using System.IO;
using AdminPanel.Models;

namespace AdminPanel.Services;

/// <summary>
/// Uruchamia zatwierdzone skrypty w osobnym procesie Windows PowerShell 5.1.
/// Nie udostępnia interfejsu do wykonywania dowolnego tekstu wpisanego przez użytkownika.
/// </summary>
public sealed class PowerShellRunner
{
    private readonly AuditLogService _auditLog;

    public PowerShellRunner(AuditLogService auditLog)
    {
        _auditLog = auditLog;
    }

    /// <summary>
    /// Uruchamia skrypt podany przez administratora w osobnym procesie Windows PowerShell 5.1.
    /// Plik tymczasowy jest przechowywany w katalogu użytkownika i usuwany po zakończeniu.
    /// </summary>
    public async Task<PowerShellResult> RunCustomScriptAsync(
        string scriptText,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptText);
        if (scriptText.Length > 1_000_000)
            throw new ArgumentException("Skrypt przekracza dozwolony rozmiar 1 MB.", nameof(scriptText));

        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AdminPanel", "TemporaryScripts");
        Directory.CreateDirectory(directory);

        var scriptPath = Path.Combine(directory, $"Custom-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(scriptPath, scriptText, new System.Text.UTF8Encoding(false), cancellationToken);
            return await RunScriptFileAsync(scriptPath, cancellationToken: cancellationToken);
        }
        finally
        {
            try { if (File.Exists(scriptPath)) File.Delete(scriptPath); }
            catch { /* Pozostały plik tymczasowy nie może przesłonić wyniku wykonania. */ }
        }
    }

    public async Task<PowerShellResult> RunScriptFileAsync(
        string scriptPath,
        IEnumerable<string>? arguments = null,
        CancellationToken cancellationToken = default,
        string? standardInput = null)
    {
        var scriptName = Path.GetFileName(scriptPath);
        PowerShellResult result;

        try
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("PowerShell 5.1 runner wymaga Windows.");

            if (!File.Exists(scriptPath))
                throw new FileNotFoundException("Nie znaleziono pliku skryptu.", scriptPath);

            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                                        @"WindowsPowerShell\v1.0\powershell.exe"),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = standardInput is not null
            };

            startInfo.ArgumentList.Add("-NoLogo");
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("RemoteSigned");
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(Path.GetFullPath(scriptPath));

            if (arguments is not null)
            {
                foreach (var argument in arguments)
                    startInfo.ArgumentList.Add(argument);
            }

            using var process = new Process { StartInfo = startInfo };
            var stopwatch = Stopwatch.StartNew();

            process.Start();
            if (standardInput is not null)
            {
                await process.StandardInput.WriteAsync(standardInput.AsMemory(), cancellationToken);
                await process.StandardInput.FlushAsync(cancellationToken);
                process.StandardInput.Close();
            }
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

            try
            {
                await process.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Proces zakończył się pomiędzy sprawdzeniem stanu a próbą zakończenia.
                }

                await process.WaitForExitAsync(CancellationToken.None);
                throw;
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            stopwatch.Stop();

            result = new PowerShellResult(
                process.ExitCode == 0,
                stdout,
                stderr,
                process.ExitCode,
                stopwatch.Elapsed);
        }
        catch (Exception ex)
        {
            try
            {
                await _auditLog.WriteAsync(
                    "Błąd wykonania skryptu PowerShell",
                    scriptName,
                    "Błąd",
                    $"{ex.GetType().Name}: {ex.Message}",
                    CancellationToken.None);
            }
            catch
            {
                // Nie zastępuj pierwotnego wyjątku błędem zapisu dziennika.
            }

            throw;
        }

        await _auditLog.WriteAsync(
            "Uruchomienie skryptu PowerShell",
            scriptName,
            result.Success ? "Sukces" : "Błąd",
            $"Kod zakończenia: {result.ExitCode}; czas: {result.Duration.TotalSeconds:F1} s.",
            CancellationToken.None);

        return result;
    }
}