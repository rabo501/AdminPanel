using System.Globalization;
using AdminPanel.Models;

namespace AdminPanel.Services;

public sealed class DashboardService
{
    private readonly ActiveDirectoryService _activeDirectory;
    private readonly ActiveDirectoryUserService _users;
    private readonly WorkstationInventoryService _inventory;
    private readonly WindowsUpdateService _updates;
    private readonly AuditLogService _audit;
    private readonly MaintenanceWindowService _maintenance;
    private readonly DashboardCacheService _cache;
    private readonly HostInventoryCacheService _hostCache;
    private readonly ApplicationSettingsService _settings;

    public DashboardService(
        ActiveDirectoryService activeDirectory,
        ActiveDirectoryUserService users,
        WorkstationInventoryService inventory,
        WindowsUpdateService updates,
        AuditLogService audit,
        MaintenanceWindowService maintenance,
        DashboardCacheService cache,
        HostInventoryCacheService hostCache,
        ApplicationSettingsService settings)
    {
        _activeDirectory = activeDirectory;
        _users = users;
        _inventory = inventory;
        _updates = updates;
        _audit = audit;
        _maintenance = maintenance;
        _cache = cache;
        _hostCache = hostCache;
        _settings = settings;
    }

    public Task<DashboardSnapshot?> GetCachedSnapshotAsync(CancellationToken cancellationToken = default)
        => _cache.LoadAsync(cancellationToken);

    public async Task<DashboardSnapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var directory = await _activeDirectory.GetComputersAsync(cancellationToken);
        var enabledComputers = directory.Computers
            .Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.DnsHostName))
            .ToArray();
        var serverHosts = new HashSet<string>(
            enabledComputers.Where(x => x.IsServer).Select(x => x.DnsHostName),
            StringComparer.OrdinalIgnoreCase);

        var targets = enabledComputers
            .Select(x => x.DnsHostName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var inventory = await _inventory.ScanAsync(targets, cancellationToken: cancellationToken);
        var updates = await _updates.ScanAsync(targets, cancellationToken: cancellationToken);
        // Po zakończeniu dwóch ciężkich skanów pobieramy niezależne dane uzupełniające
        // równolegle. Nie uruchamiamy równocześnie inwentaryzacji i Windows Update,
        // aby nie zwiększać skokowo obciążenia stacji i kontrolera domeny.
        async Task<AdUserDirectorySnapshot?> LoadUsersSafelyAsync()
        {
            try { return await _users.GetUsersAsync(cancellationToken); }
            catch { return null; }
        }

        async Task<Dictionary<string, ServerHealthSnapshot>> LoadServersSafelyAsync()
        {
            try { return await _hostCache.LoadServersAsync(cancellationToken); }
            catch { return new Dictionary<string, ServerHealthSnapshot>(StringComparer.OrdinalIgnoreCase); }
        }

        var recentTask = _audit.GetRecentAsync(10, cancellationToken);
        var windowsTask = _maintenance.GetAllAsync(cancellationToken);
        var usersTask = LoadUsersSafelyAsync();
        var serversTask = LoadServersSafelyAsync();
        await Task.WhenAll(recentTask, windowsTask, usersTask, serversTask);

        var recent = await recentTask;
        var windows = await windowsTask;
        var userSnapshot = await usersTask;
        var cachedServers = await serversTask;
        var upcoming = windows.Select(x => new { Window = x, Next = x.NextOccurrence })
            .Where(x => x.Next.HasValue)
            .OrderBy(x => x.Next)
            .Take(5)
            .Select(x => new UpcomingMaintenanceWindow(x.Window.Name, x.Next!.Value, x.Window.DurationMinutes, x.Window.Scope))
            .ToArray();

        var expiryAlerts = new List<ExpiryAlertItem>();
        var expiringAccountsCount = 0;
        var expiredPasswordsCount = 0;
        var expiringCertificatesCount = 0;

        if (userSnapshot is not null)
        {
            var now = DateTimeOffset.Now;
            foreach (var u in userSnapshot.Users.Where(x => x.Enabled))
            {
                if (u.PasswordExpired)
                    expiredPasswordsCount++;

                if (!string.IsNullOrWhiteSpace(u.AccountExpirationDate) &&
                    DateTimeOffset.TryParse(u.AccountExpirationDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var expDate))
                {
                    var days = (int)Math.Floor((expDate - now).TotalDays);
                    if (days <= 14 && days >= -30)
                    {
                        expiringAccountsCount++;
                        expiryAlerts.Add(new ExpiryAlertItem(
                            "Konto AD",
                            $"{u.Name} ({u.SamAccountName})",
                            days < 0 ? "Konto wygasło" : "Konto wygasa wkrótce",
                            days,
                            expDate.ToLocalTime().ToString("yyyy-MM-dd")));
                    }
                }
            }
        }

        var certWindow = Math.Max(7, _settings.CertificateExpiryDays);
        foreach (var srv in cachedServers.Values)
        {
            foreach (var cert in srv.ExpiringCertificates.Where(c => c.DaysRemaining <= certWindow))
            {
                expiringCertificatesCount++;
                expiryAlerts.Add(new ExpiryAlertItem(
                    "Certyfikat serwera",
                    srv.ComputerName,
                    cert.Subject,
                    cert.DaysRemaining,
                    cert.NotAfter));
            }
        }

        var sortedAlerts = expiryAlerts
            .OrderBy(x => x.DaysRemaining)
            .Take(40)
            .ToArray();

        var totalServers = directory.Computers.Count(x => x.IsServer);
        var onlineServers = inventory.Count(x => x.Status == "Online" && serverHosts.Contains(x.ComputerName));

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
            DateTime.Now,
            totalServers,
            onlineServers,
            expiringAccountsCount,
            expiredPasswordsCount,
            expiringCertificatesCount,
            sortedAlerts);

        await _cache.SaveAsync(snapshot, cancellationToken);
        return snapshot;
    }
}

public sealed record ExpiryAlertItem(
    string Category,
    string Target,
    string Details,
    int DaysRemaining,
    string ExpiresAtDisplay);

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
    DateTime RefreshedAt,
    int TotalServers = 0,
    int OnlineServers = 0,
    int ExpiringAccountsCount = 0,
    int ExpiredPasswordsCount = 0,
    int ExpiringCertificatesCount = 0,
    IReadOnlyList<ExpiryAlertItem>? ExpiryAlerts = null);

public sealed record UpcomingMaintenanceWindow(string Name, DateTime StartLocal, int DurationMinutes, string Scope);
