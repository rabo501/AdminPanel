using System.Collections.ObjectModel;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class DashboardViewModel : ObservableObject
{
    private readonly DashboardService _dashboardService;

    public ObservableCollection<AuditEntry> RecentOperations { get; } = [];
    public ObservableCollection<WorkstationInventory> RebootPendingList { get; } = [];

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string welcomeText = "Przegląd infrastruktury IT";
    [ObservableProperty] private string domainText = "Domena: nieodczytana";
    [ObservableProperty] private string statusText = "Odśwież dane, aby pobrać aktualny stan stacji i aktualizacji.";
    [ObservableProperty] private string refreshedAtText = "Brak aktualnych danych";
    [ObservableProperty] private int totalComputers;
    [ObservableProperty] private int enabledComputers;
    [ObservableProperty] private int onlineComputers;
    [ObservableProperty] private int offlineComputers;
    [ObservableProperty] private int computersWithUpdates;
    [ObservableProperty] private int availableUpdates;
    [ObservableProperty] private int rebootPendingComputers;
    [ObservableProperty] private int scanProgress;
    [ObservableProperty] private string scanProgressText = string.Empty;

    public DashboardViewModel(DashboardService dashboardService) => _dashboardService = dashboardService;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ScanProgress = 0;
        ScanProgressText = "Pobieranie danych domeny i skanowanie stacji…";
        StatusText = "Trwa odświeżanie pulpitu. Dla około 50 komputerów może to potrwać kilka minut.";
        try
        {
            var snapshot = await _dashboardService.RefreshAsync();
            DomainText = $"Domena: {snapshot.Domain}";
            TotalComputers = snapshot.TotalComputers;
            EnabledComputers = snapshot.EnabledComputers;
            OnlineComputers = snapshot.OnlineComputers;
            OfflineComputers = snapshot.OfflineComputers;
            ComputersWithUpdates = snapshot.ComputersWithUpdates;
            AvailableUpdates = snapshot.AvailableUpdates;
            RebootPendingComputers = snapshot.RebootPendingComputers;
            RebootPendingList.Clear();
            foreach (var item in snapshot.Inventory.Where(x => x.Status == "Online" && x.RebootPending))
                RebootPendingList.Add(item);
            RecentOperations.Clear();
            foreach (var entry in snapshot.RecentOperations)
                RecentOperations.Add(entry);
            RefreshedAtText = $"Ostatnia aktualizacja: {snapshot.RefreshedAt:yyyy-MM-dd HH:mm:ss}";
            ScanProgress = 100;
            ScanProgressText = $"Zebrano dane z {snapshot.OnlineComputers} dostępnych stacji";
            StatusText = $"Domena {snapshot.Domain}: {snapshot.OnlineComputers} dostępnych, {snapshot.OfflineComputers} niedostępnych; {snapshot.ComputersWithUpdates} stacji wymaga aktualizacji; {snapshot.RebootPendingComputers} oczekuje na restart.";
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
}
