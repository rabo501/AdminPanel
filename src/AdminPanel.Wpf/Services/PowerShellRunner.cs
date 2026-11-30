using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Channels;
using AdminPanel.Models;

namespace AdminPanel.Services;

/// <summary>
/// Uruchamia skrypty w osobnym procesie Windows PowerShell 5.1.
/// </summary>
public sealed class PowerShellRunner
{
    private readonly AuditLogService _auditLog;

    public PowerShellRunner(AuditLogService auditLog) => _auditLog = auditLog;

    public async Task<PowerShellResult> RunCustomScriptAsync(
        string scriptText,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptText);
        if (scriptText.Length > 1_000_000)
            throw new ArgumentException("Skrypt przekracza dozwolony rozmiar 1 MB.", nameof(scriptText));

        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AdminPanel", "TemporaryScripts");
        Directory.CreateDirectory(directory);
        var scriptPath = Path.Combine(directory, $"Custom-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(scriptPath, scriptText, new UTF8Encoding(true), cancellationToken);
            return await RunScriptFileAsync(scriptPath, cancellationToken: cancellationToken);
        }
        finally
        {
            try { if (File.Exists(scriptPath)) File.Delete(scriptPath); } catch { }
        }
    }

    /// <summary>
    /// Uruchamia skrypt z otwartym stdin i strumieniowym wyjściem. Umożliwia obsługę
    /// Read-Host oraz standardowych promptów hosta konsolowego.
    /// </summary>
    public async Task<PowerShellResult> RunCustomScriptInteractiveAsync(
        string scriptText,
        ChannelReader<string> input,
        Action<string, bool> output,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptText);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        if (scriptText.Length > 1_000_000)
            throw new ArgumentException("Skrypt przekracza dozwolony rozmiar 1 MB.", nameof(scriptText));

        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AdminPanel", "TemporaryScripts");
        Directory.CreateDirectory(directory);
        var scriptPath = Path.Combine(directory, $"Custom-{Guid.NewGuid():N}.ps1");

        try
        {
            await File.WriteAllTextAsync(scriptPath, scriptText, new UTF8Encoding(true), cancellationToken);
            return await RunInteractiveScriptFileAsync(scriptPath, input, output, cancellationToken);
        }
        finally
        {
            try { if (File.Exists(scriptPath)) File.Delete(scriptPath); } catch { }
        }
    }

    private async Task<PowerShellResult> RunInteractiveScriptFileAsync(
        string scriptPath,
        ChannelReader<string> input,
        Action<string, bool> output,
        CancellationToken cancellationToken)
    {
        var scriptName = Path.GetFileName(scriptPath);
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
            RedirectStandardInput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        // Celowo bez -NonInteractive: skrypt może używać Read-Host i promptów hosta.
                startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(Path.GetFullPath(scriptPath));

        using var process = new Process { StartInfo = startInfo };
        var stopwatch = Stopwatch.StartNew();
        try
        {
            process.Start();
            using var ioCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            async Task PumpAsync(StreamReader reader, bool isError)
            {
                var buffer = new char[512];
                while (true)
                {
                    var count = await reader.ReadAsync(buffer.AsMemory(), ioCancellation.Token);
                    if (count == 0) break;
                    output(new string(buffer, 0, count), isError);
                }
            }

            async Task FeedInputAsync()
            {
                try
                {
                    await foreach (var line in input.ReadAllAsync(ioCancellation.Token))
                    {
                        await process.StandardInput.WriteLineAsync(line);
                        await process.StandardInput.FlushAsync(ioCancellation.Token);
                    }
                }
                catch (OperationCanceledException) { }
                catch (IOException) { }
            }

            var stdoutTask = PumpAsync(process.StandardOutput, false);
            var stderrTask = PumpAsync(process.StandardError, true);
            var inputTask = FeedInputAsync();

            try
            {
                await process.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                await process.WaitForExitAsync(CancellationToken.None);
                throw;
            }
            finally
            {
                ioCancellation.Cancel();
            }

            await Task.WhenAll(stdoutTask, stderrTask, inputTask);
            stopwatch.Stop();

            var result = new PowerShellResult(process.ExitCode == 0, string.Empty, string.Empty,
                process.ExitCode, stopwatch.Elapsed);
            await _auditLog.WriteAsync("Uruchomienie skryptu PowerShell", scriptName,
                result.Success ? "Sukces" : "Błąd",
                $"Kod zakończenia: {result.ExitCode}; czas: {result.Duration.TotalSeconds:F1} s.",
                CancellationToken.None);
            return result;
        }
        catch (Exception ex)
        {
            try
            {
                await _auditLog.WriteAsync("Błąd wykonania skryptu PowerShell", scriptName, "Błąd",
                    $"{ex.GetType().Name}: {ex.Message}", CancellationToken.None);
            }
            catch { }
            throw;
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
                RedirectStandardInput = standardInput is not null,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            startInfo.ArgumentList.Add("-NoLogo");
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            if (standardInput is not null)
                startInfo.StandardInputEncoding = new UTF8Encoding(false);
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(Path.GetFullPath(scriptPath));
            if (arguments is not null)
                foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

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
            try { await process.WaitForExitAsync(cancellationToken); }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                await process.WaitForExitAsync(CancellationToken.None);
                throw;
            }
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            stopwatch.Stop();
            result = new PowerShellResult(process.ExitCode == 0, stdout, stderr, process.ExitCode, stopwatch.Elapsed);
        }
        catch (Exception ex)
        {
            try
            {
                await _auditLog.WriteAsync("Błąd wykonania skryptu PowerShell", scriptName, "Błąd",
                    $"{ex.GetType().Name}: {ex.Message}", CancellationToken.None);
            }
            catch { }
            throw;
        }

        await _auditLog.WriteAsync("Uruchomienie skryptu PowerShell", scriptName,
            result.Success ? "Sukces" : "Błąd",
            $"Kod zakończenia: {result.ExitCode}; czas: {result.Duration.TotalSeconds:F1} s.",
            CancellationToken.None);
        return result;
    }
}
