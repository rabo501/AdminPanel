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
    private readonly TaskQueueService _taskQueue;

    public ObservableCollection<WorkstationTarget> Workstations { get; } = [];

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Wczytaj komputery z Active Directory, a następnie zaznacz stacje do inwentaryzacji.";
    [ObservableProperty] private int workstationCount;
    [ObservableProperty] private int onlineCount;
    [ObservableProperty] private int unavailableCount;
    [ObservableProperty] private int scanProgress;
    [ObservableProperty] private string scanProgressText = string.Empty;
    [ObservableProperty] private bool isScanProgressVisible;

    public WorkstationsViewModel(ActiveDirectoryService activeDirectory, WorkstationInventoryService inventoryService, TaskQueueService taskQueue)
    {
        _activeDirectory = activeDirectory;
        _inventoryService = inventoryService;
        _taskQueue = taskQueue;
    }

    [RelayCommand]
    private async Task LoadFromAdAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        IsScanProgressVisible = false;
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
        finally { IsBusy = false; }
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
        ScanProgress = 0;
        IsScanProgressVisible = true;
        ScanProgressText = $"0 / {selected.Length}";
        StatusText = $"Rozpoczynanie inwentaryzacji {selected.Length} stacji…";
        try
        {
            IReadOnlyList<WorkstationInventory> results = [];
            long queueTaskId = 0;
            var progress = new Progress<WorkstationScanProgress>(update =>
            {
                ScanProgress = update.Total == 0 ? 0 : (int)Math.Round(update.Completed * 100.0 / update.Total);
                ScanProgressText = $"{update.Completed} / {update.Total} ({ScanProgress}%)";
                StatusText = update.Phase == "Skanowanie"
                    ? $"Skanowanie: {update.ComputerName} — aktywne zadania: {update.ActiveCount}/{update.MaxConcurrency}. Zakończono {update.Completed} z {update.Total}."
                    : $"Zakończono: {update.ComputerName}. Postęp {update.Completed} z {update.Total}.";
                if (queueTaskId > 0)
                    _ = _taskQueue.UpdateProgressAsync(queueTaskId,
                        update.Total == 0 ? 0 : (int)Math.Round(update.Completed * 100.0 / update.Total),
                        $"{update.ComputerName}: {update.Phase}; wykonano {update.Completed}/{update.Total}.");
            });

            await _taskQueue.EnqueueAndWaitAsync(
                "Inwentaryzacja stacji",
                $"Inwentaryzacja {selected.Length} stacji",
                string.Join(", ", selected),
                async (taskId, cancellationToken) =>
                {
                    queueTaskId = taskId;
                    results = await _inventoryService.ScanAsync(selected, progress, cancellationToken);
                });
            var byName = results.ToDictionary(x => x.ComputerName, StringComparer.OrdinalIgnoreCase);
            foreach (var workstation in Workstations)
            {
                var key = string.IsNullOrWhiteSpace(workstation.DnsHostName) ? workstation.Name : workstation.DnsHostName;
                if (byName.TryGetValue(key, out var inventory))
                    workstation.Inventory = inventory;
            }

            OnlineCount = results.Count(x => x.Status == "Online");
            UnavailableCount = results.Count - OnlineCount;
            ScanProgress = 100;
            ScanProgressText = $"{selected.Length} / {selected.Length} (100%)";
            StatusText = $"Zakończono skanowanie: {OnlineCount} dostępnych, {UnavailableCount} niedostępnych lub z błędem.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Inwentaryzacja została anulowana przed rozpoczęciem.";
        }
        catch (Exception ex)
        {
            StatusText = $"Inwentaryzacja nie powiodła się: {ex.Message}";
        }
        finally { IsBusy = false; }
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