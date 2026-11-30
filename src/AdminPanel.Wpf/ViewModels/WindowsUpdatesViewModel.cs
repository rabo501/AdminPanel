using System.Collections.ObjectModel;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class WindowsUpdatesViewModel : ObservableObject
{
    private readonly ActiveDirectoryService _activeDirectory;
    private readonly WindowsUpdateService _updateService;

    public ObservableCollection<WindowsUpdateTarget> Computers { get; } = [];
    public ObservableCollection<WindowsUpdateInfo> Updates { get; } = [];

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Wczytaj komputery z Active Directory i zaznacz stacje do sprawdzenia.";
    [ObservableProperty] private int computerCount;
    [ObservableProperty] private int scannedComputerCount;
    [ObservableProperty] private int computersWithUpdates;
    [ObservableProperty] private int unavailableCount;
    [ObservableProperty] private int updatesFound;
    [ObservableProperty] private int scanProgress;
    [ObservableProperty] private string scanProgressText = "Oczekiwanie na skanowanie";

    public WindowsUpdatesViewModel(
        ActiveDirectoryService activeDirectory,
        WindowsUpdateService updateService)
    {
        _activeDirectory = activeDirectory;
        _updateService = updateService;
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
            Computers.Clear();
            foreach (var computer in snapshot.Computers.OrderBy(x => x.Name))
            {
                Computers.Add(new WindowsUpdateTarget
                {
                    Name = computer.Name,
                    DnsHostName = computer.DnsHostName,
                    OperatingSystem = computer.OperatingSystem,
                    Enabled = computer.Enabled
                });
            }

            ComputerCount = Computers.Count;
            ScannedComputerCount = 0;
            ComputersWithUpdates = 0;
            UnavailableCount = 0;
            UpdatesFound = 0;
            Updates.Clear();
            ScanProgress = 0;
            ScanProgressText = "Lista komputerów wczytana";
            StatusText = $"Wczytano {ComputerCount} komputerów z domeny {snapshot.Domain}. Zaznacz stacje do sprawdzenia.";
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

        var selected = Computers
            .Where(x => x.IsSelected && x.Enabled)
            .ToArray();

        if (selected.Length == 0)
        {
            StatusText = "Zaznacz co najmniej jedno aktywne konto komputera.";
            return;
        }

        IsBusy = true;
        ScannedComputerCount = 0;
        ComputersWithUpdates = 0;
        UnavailableCount = 0;
        UpdatesFound = 0;
        ScanProgress = 0;
        Updates.Clear();

        foreach (var computer in selected)
        {
            computer.ScanStatus = "Oczekuje";
            computer.UpdateCount = 0;
            computer.ErrorMessage = string.Empty;
        }

        ScanProgressText = $"0 / {selected.Length}";
        StatusText = $"Rozpoczynanie sprawdzania Windows Update na {selected.Length} stacjach…";

        try
        {
            var progress = new Progress<WindowsUpdateScanProgress>(update =>
            {
                ScanProgress = update.Total == 0
                    ? 0
                    : (int)Math.Round(update.Completed * 100.0 / update.Total);
                ScanProgressText = $"{update.Completed} / {update.Total} ({ScanProgress}%)";

                if (update.Result is not null)
                {
                    var target = selected.FirstOrDefault(x =>
                        string.Equals(x.DnsHostName, update.Result.ComputerName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(x.Name, update.Result.ComputerName, StringComparison.OrdinalIgnoreCase));

                    if (target is not null)
                    {
                        target.ScanStatus = update.Result.Status;
                        target.UpdateCount = update.Result.UpdateCount;
                        target.ErrorMessage = string.IsNullOrWhiteSpace(update.Result.ErrorMessage)
                            ? update.Result.WarningMessage
                            : update.Result.ErrorMessage;
                    }

                    foreach (var item in update.Result.Updates)
                        Updates.Add(item);

                    ScannedComputerCount = update.Completed;
                    UpdatesFound = Updates.Count;
                    ComputersWithUpdates = selected.Count(x => x.UpdateCount > 0);
                    UnavailableCount = selected.Count(x =>
                        x.ScanStatus == "Niedostępny" || x.ScanStatus == "Błąd");
                    StatusText = $"Zakończono: {update.Result.ComputerName}. Znaleziono {update.Result.UpdateCount} aktualizacji. Postęp {update.Completed}/{update.Total}.";
                }
                else
                {
                    StatusText = $"Sprawdzanie Windows Update: {update.ComputerName}. Aktywne zadania: {update.ActiveCount}/{update.MaxConcurrency}. Zakończono {update.Completed}/{update.Total}.";
                }
            });

            var results = await _updateService.ScanAsync(
                selected.Select(x => string.IsNullOrWhiteSpace(x.DnsHostName) ? x.Name : x.DnsHostName),
                progress);

            ScannedComputerCount = results.Count;
            UpdatesFound = results.Sum(x => x.UpdateCount);
            ComputersWithUpdates = results.Count(x => x.Status == "Online" && x.UpdateCount > 0);
            UnavailableCount = results.Count(x => x.Status != "Online");
            ScanProgress = 100;
            ScanProgressText = $"{results.Count} / {results.Count} (100%)";
            StatusText = $"Zakończono skanowanie Windows Update: {results.Count(x => x.Status == "Online")} poprawnych, {UnavailableCount} z błędem/niedostępnych; znaleziono {UpdatesFound} aktualizacji na {ComputersWithUpdates} stacjach.";
        }
        catch (Exception ex)
        {
            StatusText = $"Skanowanie Windows Update nie powiodło się: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var computer in Computers.Where(x => x.Enabled))
            computer.IsSelected = true;
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var computer in Computers)
            computer.IsSelected = false;
    }
}
