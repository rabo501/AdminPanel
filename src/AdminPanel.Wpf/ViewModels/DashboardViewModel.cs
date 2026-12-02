using System.Collections.ObjectModel;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class DashboardViewModel : ObservableObject
{
    private readonly DashboardService _dashboardService;
    private readonly TaskQueueService _taskQueue;

    public ObservableCollection<AuditEntry> RecentOperations { get; } = [];
    public ObservableCollection<ExpiryAlertItem> ExpiryAlerts { get; } = [];
    public ObservableCollection<WorkstationInventory> RebootPendingList { get; } = [];
    public ObservableCollection<WindowsUpdateScanResult> ComputersRequiringUpdates { get; } = [];
    public ObservableCollection<UpcomingMaintenanceWindow> UpcomingWindows { get; } = [];

    private DashboardSnapshot? _lastSnapshot;

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool hasCachedData;
    [ObservableProperty] private string welcomeText = "Przegląd infrastruktury IT";
    [ObservableProperty] private string domainText = "Domena: nieodczytana";
    [ObservableProperty] private string statusText = "Wczytywanie zapisanego stanu pulpitu…";
    [ObservableProperty] private string refreshedAtText = "Brak zapisanych danych";
    [ObservableProperty] private int totalComputers;
    [ObservableProperty] private int enabledComputers;
    [ObservableProperty] private int onlineComputers;
    [ObservableProperty] private int offlineComputers;
    [ObservableProperty] private int totalServers;
    [ObservableProperty] private int onlineServers;
    [ObservableProperty] private int computersWithUpdates;
    [ObservableProperty] private int availableUpdates;
    [ObservableProperty] private int rebootPendingComputers;
    [ObservableProperty] private int expiringAccountsCount;
    [ObservableProperty] private int expiredPasswordsCount;
    [ObservableProperty] private int expiringCertificatesCount;
    [ObservableProperty] private int totalExpiryAlertsCount;
    [ObservableProperty] private int scanProgress;
    [ObservableProperty] private string scanProgressText = string.Empty;

    public DashboardViewModel(DashboardService dashboardService, TaskQueueService taskQueue)
    {
        _dashboardService = dashboardService;
        _taskQueue = taskQueue;
    }

    public async Task LoadCachedAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var snapshot = await _dashboardService.GetCachedSnapshotAsync(cancellationToken);
            if (snapshot is null)
            {
                _lastSnapshot = null;
                HasCachedData = false;
                DomainText = "Domena: brak zapisanych danych";
                RefreshedAtText = "Nie wykonano jeszcze odświeżenia";
                StatusText = "Brak zapisanego stanu infrastruktury. Użyj przycisku „Odśwież stan infrastruktury”, aby pobrać dane.";
                ScanProgress = 0;
                ScanProgressText = "Oczekiwanie na ręczne odświeżenie";
                return;
            }

            ApplySnapshot(snapshot);
            HasCachedData = true;
            StatusText = "Wyświetlany jest ostatni zapisany stan infrastruktury. Dane nie są odświeżane automatycznie.";
            ScanProgress = 100;
            ScanProgressText = "Dane wczytane z lokalnej bazy";
        }
        catch (Exception ex)
        {
            HasCachedData = false;
            StatusText = $"Nie udało się wczytać zapisanego stanu pulpitu: {ex.Message}";
            ScanProgress = 0;
            ScanProgressText = "Błąd odczytu pamięci podręcznej";
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ScanProgress = 0;
        ScanProgressText = "Przygotowanie skanowania…";
        StatusText = "Trwa ręczne odświeżanie. Dla około 50 komputerów może to potrwać kilka minut.";

        try
        {
            DashboardSnapshot? snapshot = null;
            await _taskQueue.EnqueueAndWaitAsync(
                "Odświeżenie pulpitu",
                "Inwentaryzacja i skan aktualizacji infrastruktury",
                "Wszystkie aktywne stacje i serwery",
                async (taskId, cancellationToken) =>
                {
                    await _taskQueue.UpdateProgressAsync(taskId, 5, "Pobieranie danych domeny.");
                    snapshot = await _dashboardService.RefreshAsync(cancellationToken);
                    await _taskQueue.UpdateProgressAsync(taskId, 100, "Dane pulpitu zapisano w lokalnej bazie.");
                });

            if (snapshot is null)
                throw new InvalidOperationException("Nie otrzymano danych pulpitu.");

            ApplySnapshot(snapshot);
            HasCachedData = true;
            ScanProgress = 100;
            ScanProgressText = $"Zebrano dane z {snapshot.OnlineComputers} dostępnych komputerów";
            StatusText = $"Dane zapisano: domena {snapshot.Domain}; {snapshot.OnlineComputers} dostępnych (w tym serwery: {snapshot.OnlineServers}/{snapshot.TotalServers}), {snapshot.OfflineComputers} niedostępnych; {snapshot.ComputersWithUpdates} wymaga aktualizacji; {snapshot.RebootPendingComputers} oczekuje na restart.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Odświeżanie pulpitu anulowano.";
            ScanProgressText = "Operacja anulowana";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się odświeżyć pulpitu: {ex.Message}";
            ScanProgressText = "Odświeżanie nie powiodło się";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplySnapshot(DashboardSnapshot snapshot)
    {
        _lastSnapshot = snapshot;
        DomainText = $"Domena: {snapshot.Domain}";
        TotalComputers = snapshot.TotalComputers;
        EnabledComputers = snapshot.EnabledComputers;
        OnlineComputers = snapshot.OnlineComputers;
        OfflineComputers = snapshot.OfflineComputers;
        TotalServers = snapshot.TotalServers;
        OnlineServers = snapshot.OnlineServers;
        ComputersWithUpdates = snapshot.ComputersWithUpdates;
        AvailableUpdates = snapshot.AvailableUpdates;
        RebootPendingComputers = snapshot.RebootPendingComputers;
        ExpiringAccountsCount = snapshot.ExpiringAccountsCount;
        ExpiredPasswordsCount = snapshot.ExpiredPasswordsCount;
        ExpiringCertificatesCount = snapshot.ExpiringCertificatesCount;
        TotalExpiryAlertsCount = snapshot.ExpiringAccountsCount + snapshot.ExpiringCertificatesCount;
        ExpiryAlerts.Clear();
        if (snapshot.ExpiryAlerts is not null)
        {
            foreach (var alert in snapshot.ExpiryAlerts)
                ExpiryAlerts.Add(alert);
        }

        ComputersRequiringUpdates.Clear();
        foreach (var item in (snapshot.Updates ?? Array.Empty<WindowsUpdateScanResult>())
                     .Where(x => x.Status == "Online" && x.UpdateCount > 0)
                     .OrderByDescending(x => x.UpdateCount)
                     .ThenBy(x => x.ComputerName, StringComparer.OrdinalIgnoreCase))
            ComputersRequiringUpdates.Add(item);

        RebootPendingList.Clear();
        foreach (var item in snapshot.Inventory.Where(x => x.Status == "Online" && x.RebootPending))
            RebootPendingList.Add(item);

        UpcomingWindows.Clear();
        foreach (var window in snapshot.UpcomingWindows)
            UpcomingWindows.Add(window);

        RecentOperations.Clear();
        foreach (var entry in snapshot.RecentOperations)
            RecentOperations.Add(entry);

        RefreshedAtText = $"Ostatnia aktualizacja danych: {snapshot.RefreshedAt:yyyy-MM-dd HH:mm:ss}";
    }

    [RelayCommand]
    private async Task ExportReportAsync()
    {
        if (_lastSnapshot is null)
        {
            StatusText = "Brak zapisanych danych. Najpierw wykonaj ręczne odświeżenie pulpitu.";
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Zapisz raport stanu infrastruktury",
            Filter = "Raport CSV (*.csv)|*.csv",
            FileName = $"AdminPanel_Raport_{DateTime.Now:yyyyMMdd_HHmm}.csv",
            DefaultExt = ".csv",
            AddExtension = true
        };
        if (dialog.ShowDialog() != true) return;

        static string Csv(string? value) => InputValidation.CsvEscape(value);

        var snapshot = _lastSnapshot;
        var lines = new List<string>
        {
            "Sekcja;Komputer/operacja;Status;Szczegóły",
            string.Join(";", Csv("Podsumowanie"), Csv("Komputery w AD"), Csv(snapshot.TotalComputers.ToString(System.Globalization.CultureInfo.InvariantCulture)), Csv($"Aktywne konta: {snapshot.EnabledComputers}; Serwery: {snapshot.TotalServers}")),
            string.Join(";", Csv("Podsumowanie"), Csv("Dostępne komputery"), Csv(snapshot.OnlineComputers.ToString(System.Globalization.CultureInfo.InvariantCulture)), Csv($"Niedostępne: {snapshot.OfflineComputers}; Serwery online: {snapshot.OnlineServers}/{snapshot.TotalServers}")),
            string.Join(";", Csv("Podsumowanie"), Csv("Komputery z aktualizacjami"), Csv(snapshot.ComputersWithUpdates.ToString(System.Globalization.CultureInfo.InvariantCulture)), Csv($"Liczba aktualizacji: {snapshot.AvailableUpdates}")),
            string.Join(";", Csv("Podsumowanie"), Csv("Oczekujące restarty"), Csv(snapshot.RebootPendingComputers.ToString(System.Globalization.CultureInfo.InvariantCulture)), Csv("Restart nie został wykonany")),
            "Inwentaryzacja;Komputer;Status;System;Build;Restart wymagany"
        };

        foreach (var pc in snapshot.Inventory)
            lines.Add(string.Join(";", Csv("Inwentaryzacja"), Csv(pc.ComputerName), Csv(pc.Status),
                Csv(pc.OperatingSystem), Csv(pc.BuildNumber), Csv(pc.RebootPending ? "Tak" : "Nie")));

        lines.Add("Windows Update;Komputer;Status;Liczba aktualizacji;Ostrzeżenie/Błąd");
        foreach (var item in snapshot.Updates)
            lines.Add(string.Join(";", Csv("Windows Update"), Csv(item.ComputerName), Csv(item.Status),
                item.UpdateCount.ToString(System.Globalization.CultureInfo.InvariantCulture), Csv(item.ErrorMessage + " " + item.WarningMessage)));

        lines.Add("Audyt;Operacja;Status;Cel;Szczegóły");
        foreach (var entry in snapshot.RecentOperations)
            lines.Add(string.Join(";", Csv(entry.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")),
                Csv(entry.Action), Csv(entry.Status), Csv(entry.Target), Csv(entry.Details)));

        try
        {
            await System.IO.File.WriteAllTextAsync(dialog.FileName, "\uFEFF" + string.Join(Environment.NewLine, lines),
                System.Text.Encoding.UTF8);
            StatusText = $"Raport zapisano: {dialog.FileName}";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się zapisać raportu: {ex.Message}";
        }
    }
}
