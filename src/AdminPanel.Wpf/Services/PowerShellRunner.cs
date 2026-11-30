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
    public async Task<PowerShellResult> RunScriptFileAsync(
        string scriptPath,
        IEnumerable<string>? arguments = null,
        CancellationToken cancellationToken = default)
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
            RedirectStandardError = true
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
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        stopwatch.Stop();

        return new PowerShellResult(
            process.ExitCode == 0,
            stdout,
            stderr,
            process.ExitCode,
            stopwatch.Elapsed);
    }
}