namespace AdminPanel.Models;

public sealed class SoftwareInventoryItem
{
    public string ComputerName { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Publisher { get; init; } = string.Empty;
    public string InstallDate { get; init; } = string.Empty;
}
