namespace AdminPanel.Models;

public sealed class MonitoringHistoryEntry
{
    public long Id { get; init; }
    public DateTime CollectedAtUtc { get; init; }
    public string ComputerName { get; init; } = string.Empty;
    public bool Success { get; init; }
    public double CpuLoadPercent { get; init; }
    public double MemoryUsedPercent { get; init; }
    public int CriticalEvents24h { get; init; }
    public string DiskSummary { get; init; } = string.Empty;
    public string AlertSummary { get; init; } = string.Empty;
}
