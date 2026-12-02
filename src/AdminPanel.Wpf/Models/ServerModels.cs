using CommunityToolkit.Mvvm.ComponentModel;

namespace AdminPanel.Models;

public sealed class ServerDiskInfo
{
    public string Drive { get; init; } = string.Empty;
    public string VolumeName { get; init; } = string.Empty;
    public double SizeGb { get; init; }
    public double FreeGb { get; init; }
    public double FreePercent { get; init; }
    public bool IsLow { get; set; }
    public string Summary => $"{Drive} {FreeGb:N1}/{SizeGb:N1} GB ({FreePercent:N1}% wolne)";
}

public sealed class ServerCertificateInfo
{
    public string Subject { get; init; } = string.Empty;
    public string Issuer { get; init; } = string.Empty;
    public string Thumbprint { get; init; } = string.Empty;
    public string NotAfter { get; init; } = string.Empty;
    public int DaysRemaining { get; init; }
}

public sealed class ServerScheduledTaskInfo
{
    public string TaskName { get; init; } = string.Empty;
    public string TaskPath { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public string LastRunTime { get; init; } = string.Empty;
    public long LastTaskResult { get; init; }
}

public sealed class ServerSessionInfo
{
    public string UserName { get; init; } = string.Empty;
    public string SessionName { get; init; } = string.Empty;
    public int Id { get; init; }
    public string State { get; init; } = string.Empty;
    public string IdleTime { get; init; } = string.Empty;
    public string LogonTime { get; init; } = string.Empty;
}


public sealed class ServerSmbOpenFileInfo
{
    public ulong FileId { get; init; }
    public string Path { get; init; } = string.Empty;
    public string ClientUserName { get; init; } = string.Empty;
    public string ClientComputerName { get; init; } = string.Empty;
}

public sealed class DomainControllerHealthInfo
{
    public string Name { get; init; } = string.Empty;
    public string HostName { get; init; } = string.Empty;
    public string Site { get; init; } = string.Empty;
    public string IpAddress { get; init; } = string.Empty;
    public bool IsGlobalCatalog { get; init; }
    public string ReplicationStatus { get; init; } = string.Empty;
    public string TimeStatus { get; init; } = string.Empty;
    public string CoreServicesStatus { get; init; } = string.Empty;
    public string Details { get; init; } = string.Empty;
}

public sealed class ServerHealthSnapshot
{
    private readonly List<ServerDiskInfo> _disks = [];
    private readonly List<RemoteServiceInfo> _allServices = [];
    private readonly List<RemoteServiceInfo> _stoppedAutoServices = [];
    private readonly List<ServerCertificateInfo> _expiringCertificates = [];
    private readonly List<ServerScheduledTaskInfo> _failedScheduledTasks = [];
    private readonly List<ServerSessionInfo> _activeRdpSessions = [];
    private readonly List<ServerSmbOpenFileInfo> _smbOpenFiles = [];
    private readonly List<RemoteEventLogEntry> _recentEvents = [];

    public string ComputerName { get; init; } = string.Empty;
    public string Status { get; init; } = "Nieznany";
    public string OperatingSystem { get; init; } = string.Empty;
    public string Uptime { get; init; } = string.Empty;
    public string LastBootUpTime { get; init; } = string.Empty;
    public bool RebootPending { get; init; }
    public double TotalMemoryGb { get; init; }
    public double FreeMemoryGb { get; init; }
    public string IpAddresses { get; init; } = string.Empty;
    public string MacAddresses { get; init; } = string.Empty;
    public int SmbSessionsCount { get; init; }
    public string RolesSummary { get; init; } = string.Empty;
    public List<ServerDiskInfo> Disks { get => _disks; init => _disks = value ?? []; }
    public List<RemoteServiceInfo> AllServices { get => _allServices; init => _allServices = value ?? []; }
    public List<RemoteServiceInfo> StoppedAutoServices { get => _stoppedAutoServices; init => _stoppedAutoServices = value ?? []; }
    public List<ServerCertificateInfo> ExpiringCertificates { get => _expiringCertificates; init => _expiringCertificates = value ?? []; }
    public List<ServerScheduledTaskInfo> FailedScheduledTasks { get => _failedScheduledTasks; init => _failedScheduledTasks = value ?? []; }
    public List<ServerSessionInfo> ActiveRdpSessions { get => _activeRdpSessions; init => _activeRdpSessions = value ?? []; }
    public List<ServerSmbOpenFileInfo> SmbOpenFiles { get => _smbOpenFiles; init => _smbOpenFiles = value ?? []; }
    public List<RemoteEventLogEntry> RecentEvents { get => _recentEvents; init => _recentEvents = value ?? []; }
    public string ErrorMessage { get; init; } = string.Empty;
    public DateTime? ScannedAtLocal { get; set; }

    public string DiskSummary => Disks.Count == 0
        ? string.Empty
        : string.Join("; ", Disks.Select(d => d.Summary));

    public int LowDiskAlertsCount => Disks.Count(d => d.IsLow);
    public string ScannedAtDisplay => ScannedAtLocal.HasValue
        ? ScannedAtLocal.Value.ToString("yyyy-MM-dd HH:mm")
        : "Brak";
}

public sealed partial class ServerTarget : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string DnsHostName { get; init; } = string.Empty;
    public string OperatingSystem { get; init; } = string.Empty;
    public string DistinguishedName { get; init; } = string.Empty;
    public bool Enabled { get; init; }
    public string TargetHost => string.IsNullOrWhiteSpace(DnsHostName) ? Name : DnsHostName;

    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private ServerHealthSnapshot? health;

    public string HealthStatus => Health?.Status ?? "Nieprzeskanowano";
    public int StoppedAutoServicesCount => Health?.StoppedAutoServices?.Count ?? 0;
    public int ExpiringCertsCount => Health?.ExpiringCertificates?.Count ?? 0;
    public int FailedTasksCount => Health?.FailedScheduledTasks?.Count ?? 0;
    public int LowDiskAlertsCount => Health?.LowDiskAlertsCount ?? 0;

    partial void OnHealthChanged(ServerHealthSnapshot? value)
    {
        OnPropertyChanged(nameof(HealthStatus));
        OnPropertyChanged(nameof(StoppedAutoServicesCount));
        OnPropertyChanged(nameof(ExpiringCertsCount));
        OnPropertyChanged(nameof(FailedTasksCount));
        OnPropertyChanged(nameof(LowDiskAlertsCount));
    }
}
