namespace AdminPanel.Models;

public sealed class WindowsUpdateComplianceItem
{
    public string ComputerName { get; init; } = string.Empty;
    public string ScanStatus { get; init; } = string.Empty;
    public int PendingUpdates { get; init; }
    public bool RebootCheckSucceeded { get; init; }
    public bool RebootPending { get; init; }
    public string ScannedAt { get; init; } = string.Empty;
    public string Details { get; init; } = string.Empty;
}
