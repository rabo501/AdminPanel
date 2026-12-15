using CommunityToolkit.Mvvm.ComponentModel;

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
    public string MacAddresses { get; init; } = string.Empty;
    public string DomainRole { get; init; } = string.Empty;
    public string DiskSummary { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
    public DateTime? ScannedAtLocal { get; set; }
    public string ScannedAtDisplay => ScannedAtLocal.HasValue
        ? ScannedAtLocal.Value.ToString("yyyy-MM-dd HH:mm")
        : "Brak";
}

public sealed partial class WorkstationTarget : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string DnsHostName { get; init; } = string.Empty;
    public string OperatingSystem { get; init; } = string.Empty;
    public string DistinguishedName { get; init; } = string.Empty;
    public bool Enabled { get; init; }
    public bool IsServer => OperatingSystem.Contains("Server", StringComparison.OrdinalIgnoreCase);
    public string TargetHost => string.IsNullOrWhiteSpace(DnsHostName) ? Name : DnsHostName;

    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private WorkstationInventory? inventory;

    public string InventoryStatus => Inventory?.Status ?? "Nieprzeskanowano";

    partial void OnInventoryChanged(WorkstationInventory? value) => OnPropertyChanged(nameof(InventoryStatus));
}

public sealed class WorkstationDiagnosticsResult
{
    public string ComputerName { get; init; } = string.Empty;
    public bool Success { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public List<RemoteProcessInfo> Processes { get; init; } = [];
    public List<RemoteServiceInfo> Services { get; init; } = [];
    public List<RemoteEventLogEntry> Events { get; init; } = [];
    public List<RemoteSoftwareInfo> InstalledSoftware { get; init; } = [];
    public List<RemoteShareInfo> Shares { get; init; } = [];
    public List<RemotePortCheck> ConnectivityChecks { get; init; } = [];
}

public sealed class RemoteProcessInfo
{
    public int ProcessId { get; init; }
    public string Name { get; init; } = string.Empty;
    public double WorkingSetMb { get; init; }
    public double CpuSeconds { get; init; }
    public string CommandLine { get; init; } = string.Empty;
}

public sealed class RemoteServiceInfo
{
    public string Name { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public string StartMode { get; init; } = string.Empty;
    public string StartName { get; init; } = string.Empty;
}

public sealed class RemoteEventLogEntry
{
    public string LogName { get; init; } = string.Empty;
    public string TimeCreated { get; init; } = string.Empty;
    public string Level { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public int EventId { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class RemoteSoftwareInfo
{
    public string Name { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Publisher { get; init; } = string.Empty;
    public string InstallDate { get; init; } = string.Empty;
}

public sealed class RemoteShareInfo
{
    public string Name { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
}

public sealed class RemotePortCheck
{
    public string Service { get; init; } = string.Empty;
    public int Port { get; init; }
    public bool Reachable { get; init; }
    public string StatusText => Reachable ? "Otwarty" : "Zamknięty / niedostępny";
}

public sealed class WorkstationActionResult
{
    public bool Success { get; init; }
    public string ComputerName { get; init; } = string.Empty;
    public string Action { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}
