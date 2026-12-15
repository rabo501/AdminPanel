namespace AdminPanel.Models;

public sealed class SoftwareInventoryItem
{
    public string ComputerName { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Publisher { get; init; } = string.Empty;
    public string InstallDate { get; init; } = string.Empty;
}

/// <summary>Wynik skanowania wraz z informacją o dostępności poszczególnych komputerów.</summary>
public sealed class SoftwareInventoryScanResult
{
    public List<SoftwareInventoryItem> Items { get; init; } = [];
    public int RequestedComputerCount { get; init; }
    public List<string> RespondingComputers { get; init; } = [];
    public List<string> FailedComputers { get; init; } = [];
    public List<string> ConnectionErrors { get; init; } = [];
}
