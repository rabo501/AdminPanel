namespace AdminPanel.Models;

public sealed class WorkstationMonitoringResult
{
    public string ComputerName { get; init; } = string.Empty;
    public bool Success { get; init; }
    public string Status { get; init; } = "Nieznany";
    public string CollectedAt { get; init; } = string.Empty;
    public double CpuLoadPercent { get; init; }
    public double MemoryTotalGb { get; init; }
    public double MemoryFreeGb { get; init; }
    public double MemoryUsedPercent => MemoryTotalGb <= 0 ? 0 : Math.Clamp((MemoryTotalGb - MemoryFreeGb) / MemoryTotalGb * 100, 0, 100);
    public List<DiskMonitoringInfo> Disks { get; init; } = [];
    public List<ServiceMonitoringInfo> Services { get; init; } = [];
    public int CriticalEvents24h { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public bool HasWarning => !Success || CpuLoadPercent >= 90 || MemoryUsedPercent >= 90 || CriticalEvents24h > 0 || Disks.Any(x => x.IsWarning) || Services.Any(x => x.IsWarning);
    public string DiskSummary => string.Join("; ", Disks.Select(x => $"{x.DeviceId}: {x.FreePercent:N0}% wolne"));
}

public sealed class DiskMonitoringInfo
{
    public string DeviceId { get; init; } = string.Empty;
    public double SizeGb { get; init; }
    public double FreeGb { get; init; }
    public double FreePercent { get; init; }
    public bool IsWarning { get; init; }
}

public sealed class ServiceMonitoringInfo
{
    public string Name { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public string StartMode { get; init; } = string.Empty;
    public bool IsWarning { get; init; }
}
