using System.Collections.ObjectModel;
using System.Windows;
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
    [ObservableProperty] private string installResultText = string.Empty;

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
    private async Task InstallSelectedAsync()
    {
        if (IsBusy) return;

        var selectedComputers = Computers
            .Where(x => x.IsSelected && x.Enabled)
            .ToArray();

        if (selectedComputers.Length != 1)
        {
            StatusText = "Instalacja jest obecnie dostępna tylko dla jednej stacji. Zaznacz dokładnie jeden komputer.";
            return;
        }

        var target = selectedComputers[0];
        if (!string.Equals(target.ScanStatus, "Online", StringComparison.OrdinalIgnoreCase))
        {
            StatusText = "Najpierw wykonaj poprawne skanowanie Windows Update wybranej stacji.";
            return;
        }

        var selectedUpdates = Updates
            .Where(x => x.IsSelected)
            .ToArray();

        if (selectedUpdates.Length == 0)
        {
            StatusText = "Zaznacz co najmniej jedną aktualizację na liście.";
            return;
        }

        var targetHost = string.IsNullOrWhiteSpace(target.DnsHostName) ? target.Name : target.DnsHostName;
        if (selectedUpdates.Any(x =>
            !string.Equals(x.ComputerName, targetHost, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(x.ComputerName, target.Name, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText = "Zaznaczone aktualizacje nie należą do wybranej stacji. Wykonaj skanowanie tylko tego komputera.";
            return;
        }

        var updateDescription = string.Join(Environment.NewLine, selectedUpdates.Select(x =>
            string.IsNullOrWhiteSpace(x.KbArticles) ? x.Title : $"{x.Title} ({x.KbArticles})"));

        var confirmation = MessageBox.Show(
            $"Czy rozpocząć pobieranie i instalację {selectedUpdates.Length} aktualizacji na komputerze {targetHost}?\n\n" +
            $"{updateDescription}\n\n" +
            "Operacja może potrwać dłuższy czas. Komputer NIE zostanie automatycznie uruchomiony ponownie.",
            "Potwierdzenie instalacji Windows Update",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (confirmation != MessageBoxResult.Yes)
        {
            StatusText = "Instalacja została anulowana przez użytkownika.";
            return;
        }

        IsBusy = true;
        InstallResultText = string.Empty;
        ScanProgress = 0;
        ScanProgressText = "Instalacja w toku";
        StatusText = $"Przygotowywanie instalacji na {targetHost}…";

        foreach (var update in selectedUpdates)
            update.IsSelected = false;

        try
        {
            var progress = new Progress<WindowsUpdateInstallProgress>(update =>
            {
                StatusText = $"{update.ComputerName}: {update.Message}";
                ScanProgressText = update.Phase;
                if (update.Phase == "Zakończono")
                    ScanProgress = 100;
            });

            var selections = selectedUpdates.Select(x => new WindowsUpdateSelection
            {
                UpdateId = x.UpdateId,
                RevisionNumber = x.RevisionNumber,
                Title = x.Title,
                KbArticles = x.KbArticles
            }).ToArray();

            var result = await _updateService.InstallSelectedAsync(
                targetHost,
                selections,
                progress);

            target.ScanStatus = result.Status;
            target.ErrorMessage = result.Message;

            var installed = result.Items.Count(x => x.ResultCode is 2 or 3);
            var failed = result.Items.Count(x => x.ResultCode >= 4);
            var rebootText = result.RebootRequired
                ? " WYMAGANY RESTART – nie został wykonany."
                : " Restart nie jest obecnie wymagany.";

            StatusText = $"Instalacja na {targetHost}: {result.Status}. Pobieranie: {result.DownloadStatus}; instalacja: {result.InstallStatus}. Zainstalowano: {installed}; błędy: {failed}.{rebootText} {result.Message}";
            InstallResultText = result.Items.Count > 0
                ? string.Join(Environment.NewLine, result.Items.Select(x => $"{x.Title}: {x.Status} (kod {x.ResultCode}, HRESULT {x.HResult})"))
                : result.Message;
            ScanProgress = 100;
            ScanProgressText = "Instalacja zakończona";

            if (result.Status == "Zakonczono" || result.Status == "Czesciowy blad")
            {
                var refreshed = await _updateService.ScanAsync([targetHost]);
                var scan = refreshed.FirstOrDefault();
                if (scan is not null)
                {
                    target.ScanStatus = scan.Status;
                    target.UpdateCount = scan.UpdateCount;
                    target.ErrorMessage = scan.WarningMessage;
                    Updates.Clear();
                    foreach (var item in scan.Updates)
                        Updates.Add(item);
                    UpdatesFound = scan.UpdateCount;
                    ComputersWithUpdates = scan.UpdateCount > 0 ? 1 : 0;
                    StatusText += $" Ponowne sprawdzenie: pozostało {scan.UpdateCount} dostępnych aktualizacji.";
                }
            }
        }
        catch (Exception ex)
        {
            target.ScanStatus = "Błąd instalacji";
            target.ErrorMessage = ex.Message;
            StatusText = $"Instalacja Windows Update nie powiodła się: {ex.Message}";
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
