using System.Collections.ObjectModel;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class WorkstationsViewModel : ObservableObject
{
    private readonly ActiveDirectoryService _activeDirectory;
    private readonly WorkstationInventoryService _inventoryService;

    public ObservableCollection<WorkstationTarget> Workstations { get; } = [];

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Wczytaj komputery z Active Directory, a następnie zaznacz stacje do inwentaryzacji.";
    [ObservableProperty] private int workstationCount;
    [ObservableProperty] private int onlineCount;
    [ObservableProperty] private int unavailableCount;

    public WorkstationsViewModel(
        ActiveDirectoryService activeDirectory,
        WorkstationInventoryService inventoryService)
    {
        _activeDirectory = activeDirectory;
        _inventoryService = inventoryService;
    }

    [RelayCommand]
    private async Task LoadFromAdAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Pobieranie listy komputerów z Active Directory…";
        try
        {
            var snapshot = await _activeDirectory.GetComputersAsync();
            Workstations.Clear();
            foreach (var computer in snapshot.Computers.OrderBy(x => x.Name))
            {
                Workstations.Add(new WorkstationTarget
                {
                    Name = computer.Name,
                    DnsHostName = computer.DnsHostName,
                    OperatingSystem = computer.OperatingSystem,
                    Enabled = computer.Enabled
                });
            }
            WorkstationCount = Workstations.Count;
            OnlineCount = 0;
            UnavailableCount = 0;
            StatusText = $"Wczytano {WorkstationCount} komputerów z domeny {snapshot.Domain}. Zaznacz stacje do skanowania.";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się wczytać listy AD: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ScanSelectedAsync()
    {
        if (IsBusy) return;
        var selected = Workstations.Where(x => x.IsSelected && x.Enabled)
            .Select(x => string.IsNullOrWhiteSpace(x.DnsHostName) ? x.Name : x.DnsHostName)
            .ToArray();

        if (selected.Length == 0)
        {
            StatusText = "Zaznacz co najmniej jedno aktywne konto komputera z nazwą DNS.";
            return;
        }

        IsBusy = true;
        var completed = 0;
        StatusText = $"Rozpoczynanie inwentaryzacji {selected.Length} stacji…";
        try
        {
            var progress = new Progress<string>(message => StatusText = $"{message} ({++completed}/{selected.Length})");
            var results = await _inventoryService.ScanAsync(selected, progress);
            var byName = results.ToDictionary(x => x.ComputerName, StringComparer.OrdinalIgnoreCase);
            foreach (var workstation in Workstations)
            {
                var key = string.IsNullOrWhiteSpace(workstation.DnsHostName) ? workstation.Name : workstation.DnsHostName;
                if (byName.TryGetValue(key, out var inventory))
                    workstation.Inventory = inventory;
            }

            OnlineCount = results.Count(x => x.Status == "Online");
            UnavailableCount = results.Length - OnlineCount;
            StatusText = $"Zakończono skanowanie: {OnlineCount} dostępnych, {UnavailableCount} niedostępnych lub z błędem.";
        }
        catch (Exception ex)
        {
            StatusText = $"Inwentaryzacja nie powiodła się: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var workstation in Workstations.Where(x => x.Enabled))
            workstation.IsSelected = true;
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var workstation in Workstations)
            workstation.IsSelected = false;
    }
}
