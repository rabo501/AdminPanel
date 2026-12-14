namespace AdminPanel.Models;

public sealed class WorkstationMonitoringResult
{
    private readonly List<DiskMonitoringInfo> _disks = [];
    private readonly List<ServiceMonitoringInfo> _services = [];

    public string ComputerName { get; init; } = string.Empty;
    public bool Success { get; init; }
    public string Status { get; init; } = "Nieznany";
    public string CollectedAt { get; init; } = string.Empty;
    public double CpuLoadPercent { get; init; }
    public double MemoryTotalGb { get; init; }
    public double MemoryFreeGb { get; init; }
    public double MemoryUsedPercent => MemoryTotalGb <= 0 ? 0 : Math.Clamp((MemoryTotalGb - MemoryFreeGb) / MemoryTotalGb * 100, 0, 100);
    public List<DiskMonitoringInfo> Disks { get => _disks; init => _disks = value ?? []; }
    public List<ServiceMonitoringInfo> Services { get => _services; init => _services = value ?? []; }
    public int CriticalEvents24h { get; init; }
    public string SecureChannelStatus { get; init; } = "Nieznany";
    public string AntivirusStatus { get; init; } = "Nieznany";
    public string WindowsUpdateServiceStatus { get; init; } = "Nieznany";
    public bool RebootPending { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public bool HasWarning => !Success || CpuLoadPercent >= 90 || MemoryUsedPercent >= 90 || CriticalEvents24h > 0 || RebootPending || SecureChannelStatus is "Błąd" || AntivirusStatus is "Brak" || WindowsUpdateServiceStatus is "Zatrzymana" || Disks.Any(x => x.IsWarning) || Services.Any(x => x.IsWarning);
    public string AlertSummary
    {
        get
        {
            var alerts = new List<string>();
            if (!Success) alerts.Add(string.IsNullOrWhiteSpace(ErrorMessage) ? "Brak łączności" : ErrorMessage);
            if (CpuLoadPercent >= 90) alerts.Add($"CPU {CpuLoadPercent:N0}%");
            if (MemoryUsedPercent >= 90) alerts.Add($"RAM {MemoryUsedPercent:N0}%");
            if (Disks.Any(x => x.IsWarning)) alerts.Add("Mało miejsca: " + string.Join(", ", Disks.Where(x => x.IsWarning).Select(x => x.DeviceId)));
            if (Services.Any(x => x.IsWarning)) alerts.Add("Zatrzymana usługa automatyczna: " + string.Join(", ", Services.Where(x => x.IsWarning).Select(x => x.Name)));
            if (CriticalEvents24h > 0) alerts.Add($"Błędy/krytyczne zdarzenia System: {CriticalEvents24h}");
            if (RebootPending) alerts.Add("Oczekuje na restart");
            if (SecureChannelStatus == "Błąd") alerts.Add("Uszkodzony kanał zabezpieczeń domeny");
            if (AntivirusStatus == "Brak") alerts.Add("Nie wykryto zarejestrowanego antywirusa");
            if (WindowsUpdateServiceStatus == "Zatrzymana") alerts.Add("Usługa Windows Update jest zatrzymana");
            return alerts.Count == 0 ? "Brak" : string.Join("; ", alerts);
        }
    }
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
