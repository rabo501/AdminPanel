using AdminPanel.Models;

namespace AdminPanel.Services;

/// <summary>
/// Zbiera aktualny obraz infrastruktury na potrzeby pulpitu. Skanowanie jest
/// uruchamiane jawnie przez administratora, nie w tle przy każdym odświeżeniu widoku.
/// </summary>
public sealed class DashboardService
{
    private readonly ActiveDirectoryService _activeDirectory;
    private readonly WorkstationInventoryService _inventory;
    private readonly WindowsUpdateService _updates;
    private readonly AuditLogService _audit;
    private readonly MaintenanceWindowService _maintenance;
    private readonly DashboardCacheService _cache;

    public DashboardService(
        ActiveDirectoryService activeDirectory,
        WorkstationInventoryService inventory,
        WindowsUpdateService updates,
        AuditLogService audit,
        MaintenanceWindowService maintenance,
        DashboardCacheService cache)
    {
        _activeDirectory = activeDirectory;
        _inventory = inventory;
        _updates = updates;
        _audit = audit;
        _maintenance = maintenance;
        _cache = cache;
    }

    public Task<DashboardSnapshot?> GetCachedSnapshotAsync(CancellationToken cancellationToken = default)
        => _cache.LoadAsync(cancellationToken);

    public async Task<DashboardSnapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var directory = await _activeDirectory.GetComputersAsync(cancellationToken);
        var targets = directory.Computers
            .Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.DnsHostName))
            .Select(x => x.DnsHostName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        // Skanowania wykonujemy kolejno, aby łączna liczba zdalnych sesji
        // nie przekraczała skonfigurowanego limitu równoległości.
        var inventory = await _inventory.ScanAsync(targets, cancellationToken: cancellationToken);
        var updates = await _updates.ScanAsync(targets, cancellationToken: cancellationToken);
        var recent = await _audit.GetRecentAsync(10, cancellationToken);
        var windows = await _maintenance.GetAllAsync(cancellationToken);
        var upcoming = windows.Select(x => new { Window = x, Next = x.NextOccurrence })
            .Where(x => x.Next.HasValue)
            .OrderBy(x => x.Next)
            .Take(5)
            .Select(x => new UpcomingMaintenanceWindow(x.Window.Name, x.Next!.Value, x.Window.DurationMinutes, x.Window.Scope))
            .ToArray();

        var snapshot = new DashboardSnapshot(
            directory.Domain,
            directory.Computers.Count,
            directory.Computers.Count(x => x.Enabled),
            inventory.Count(x => x.Status == "Online"),
            inventory.Count(x => x.Status != "Online"),
            updates.Count(x => x.Status == "Online" && x.UpdateCount > 0),
            updates.Sum(x => x.UpdateCount),
            inventory.Count(x => x.Status == "Online" && x.RebootPending),
            inventory,
            updates,
            recent,
            upcoming,
            DateTime.Now);

        await _cache.SaveAsync(snapshot, cancellationToken);
        return snapshot;
    }
}

public sealed record DashboardSnapshot(
    string Domain,
    int TotalComputers,
    int EnabledComputers,
    int OnlineComputers,
    int OfflineComputers,
    int ComputersWithUpdates,
    int AvailableUpdates,
    int RebootPendingComputers,
    IReadOnlyList<WorkstationInventory> Inventory,
    IReadOnlyList<WindowsUpdateScanResult> Updates,
    IReadOnlyList<AuditEntry> RecentOperations,
    IReadOnlyList<UpcomingMaintenanceWindow> UpcomingWindows,
    DateTime RefreshedAt);

public sealed record UpcomingMaintenanceWindow(string Name, DateTime StartLocal, int DurationMinutes, string Scope);
