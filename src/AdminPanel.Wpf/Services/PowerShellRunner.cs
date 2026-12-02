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
    private static readonly SemaphoreSlim BomRepairLock = new(1, 1);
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

    private static string ValidateScriptPath(string scriptPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptPath);
        var fullPath = Path.GetFullPath(scriptPath);
        if (!fullPath.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Dozwolone jest uruchamianie wyłącznie plików .ps1.");

        var allowedScriptsDir = EnsureTrailingSeparator(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Scripts")));
        var allowedTempDir = EnsureTrailingSeparator(Path.GetFullPath(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AdminPanel",
            "TemporaryScripts")));

        if (!fullPath.StartsWith(allowedScriptsDir, StringComparison.OrdinalIgnoreCase) &&
            !fullPath.StartsWith(allowedTempDir, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"Skrypt znajduje się poza dozwolonymi katalogami aplikacji: {fullPath}");
        }

        if (!File.Exists(fullPath))
            throw new FileNotFoundException("Nie znaleziono pliku skryptu.", fullPath);

        return fullPath;
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

    private static async Task<(string PathToExecute, string? TempCopyToDelete)> EnsureScriptHasUtf8BomAsync(
        string validatedPath,
        CancellationToken cancellationToken)
    {
        if (HasUtf8Bom(validatedPath))
            return (validatedPath, null);

        await BomRepairLock.WaitAsync(cancellationToken);
        try
        {
            if (HasUtf8Bom(validatedPath))
                return (validatedPath, null);

            var rawBytes = await File.ReadAllBytesAsync(validatedPath, cancellationToken);
            string text;
            try
            {
                text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(rawBytes);
            }
            catch (DecoderFallbackException)
            {
                text = Encoding.Default.GetString(rawBytes);
            }

            try
            {
                await File.WriteAllTextAsync(validatedPath, text, new UTF8Encoding(true), cancellationToken);
                return (validatedPath, null);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                var tempDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AdminPanel",
                    "TemporaryScripts");
                Directory.CreateDirectory(tempDir);
                var tempPath = Path.Combine(tempDir, $"Bom-{Guid.NewGuid():N}-{Path.GetFileName(validatedPath)}");
                await File.WriteAllTextAsync(tempPath, text, new UTF8Encoding(true), cancellationToken);
                return (tempPath, tempPath);
            }
        }
        finally
        {
            BomRepairLock.Release();
        }
    }

    private static bool HasUtf8Bom(string path)
    {
        Span<byte> header = stackalloc byte[3];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return stream.Read(header) == 3 && header[0] == 0xEF && header[1] == 0xBB && header[2] == 0xBF;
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
        var validatedPath = ValidateScriptPath(scriptPath);
        var (executionPath, tempCopyToDelete) = await EnsureScriptHasUtf8BomAsync(validatedPath, cancellationToken);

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
        startInfo.ArgumentList.Add(executionPath);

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
        finally
        {
            if (tempCopyToDelete is not null)
                try { if (File.Exists(tempCopyToDelete)) File.Delete(tempCopyToDelete); } catch { }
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
            var validatedPath = ValidateScriptPath(scriptPath);
            var (executionPath, tempCopyToDelete) = await EnsureScriptHasUtf8BomAsync(validatedPath, cancellationToken);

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
            startInfo.ArgumentList.Add(executionPath);
            if (arguments is not null)
                foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

            try
            {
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
            finally
            {
                if (tempCopyToDelete is not null)
                    try { if (File.Exists(tempCopyToDelete)) File.Delete(tempCopyToDelete); } catch { }
            }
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
