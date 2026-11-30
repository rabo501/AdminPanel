namespace AdminPanel.Models;

public sealed class WorkstationInventory
{
    public string ComputerName { get; init; } = string.Empty;
    public string Status { get; init; } = "Nieznany";
    public string OperatingSystem { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string BuildNumber { get; init; } = string.Empty;
    public string LastBootUpTime { get; init; } = string.Empty;
    public string Uptime { get; init; } = string.Empty;
    public string CurrentUser { get; init; } = string.Empty;
    public string SessionStatus => string.IsNullOrWhiteSpace(CurrentUser) ? "Brak użytkownika" : "Zalogowany";
    public bool RebootPending { get; init; }
    public string Manufacturer { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public double TotalMemoryGb { get; init; }
    public double FreeMemoryGb { get; init; }
    public string Processor { get; init; } = string.Empty;
    public int LogicalProcessors { get; init; }
    public string IpAddresses { get; init; } = string.Empty;
    public string DiskSummary { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
}

public sealed partial class WorkstationTarget : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string DnsHostName { get; init; } = string.Empty;
    public string OperatingSystem { get; init; } = string.Empty;
    public bool Enabled { get; init; }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool isSelected;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private WorkstationInventory? inventory;

    public string InventoryStatus => Inventory?.Status ?? "Nieprzeskanowano";
    partial void OnInventoryChanged(WorkstationInventory? value) => OnPropertyChanged(nameof(InventoryStatus));
}
