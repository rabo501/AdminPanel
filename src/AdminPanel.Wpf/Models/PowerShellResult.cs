namespace AdminPanel.Models;

public sealed record PowerShellResult(
    bool Success,
    string StandardOutput,
    string StandardError,
    int ExitCode,
    TimeSpan Duration);
