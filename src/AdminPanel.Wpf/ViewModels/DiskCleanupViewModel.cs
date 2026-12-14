using System.Collections.ObjectModel;
using System.Windows;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class DiskCleanupViewModel : ObservableObject
{
    private readonly DiskCleanupService _service;
    public ObservableCollection<DiskCleanupArea> Areas { get; } = [];
    public ObservableCollection<DiskCleanupDriver> Drivers { get; } = [];

    [ObservableProperty] private string computerName = Environment.MachineName;
    [ObservableProperty] private string statusText = "Wybierz komputer i rozpocznij analizę dysku.";
    [ObservableProperty] private string driveSummary = "Nie wykonano analizy.";
    [ObservableProperty] private string cleanupSummary = "";
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(CleanSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedDriverCommand))]
    private bool isBusy;
    [ObservableProperty] private DiskCleanupDriver? selectedDriver;
    [ObservableProperty] private long freeBytes;

    public DiskCleanupViewModel(DiskCleanupService service) => _service = service;

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task ScanAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = $"Analizowanie dysku systemowego na {ComputerName}…";
        CleanupSummary = "";
        try
        {
            await Task.Delay(100); // pozostaw czas na wyrenderowanie statusu przed uruchomieniem PowerShell
            await ScanCoreAsync();
        }
        catch (Exception ex) { StatusText = "Błąd analizy: " + ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task CleanSelectedAsync()
    {
        if (IsBusy) return;
        var selected = Areas.Where(x => x.IsSelected).Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (selected.Length == 0)
        {
            StatusText = "Zaznacz kategorie, które mają zostać oczyszczone.";
            return;
        }

        var names = string.Join(Environment.NewLine, Areas.Where(x => x.IsSelected).Select(x => "• " + x.Name));
        var confirm = MessageBox.Show(
            $"Czy wykonać oczyszczanie na komputerze {ComputerName} dla kategorii:{Environment.NewLine}{names}{Environment.NewLine}{Environment.NewLine}" +
            "Operacja usuwa pliki tymczasowe i pamięci podręczne. Nie można jej cofnąć.",
            "Potwierdzenie głębokiego oczyszczania",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        IsBusy = true;
        CleanupSummary = "";
        StatusText = $"Przygotowywanie głębokiego oczyszczania na {ComputerName}…";
        try
        {
            await Task.Delay(100); // pozwól UI pokazać stan przygotowania
            StatusText = $"Trwa oczyszczanie {selected.Length} kategorii na {ComputerName}. To może potrwać kilka minut…";
            await Task.Delay(100); // odśwież animację i komunikat przed długą operacją

            var result = await _service.CleanAsync(ComputerName, selected);
            var total = result.Results.Sum(x => x.FreedBytes);
            var details = string.Join(Environment.NewLine, result.Results.Select(x => $"{x.Name}: {(x.FreedBytes > 0 ? FormatBytes(x.FreedBytes) : x.Message)}"));
            CleanupSummary = $"Zakończono. Wykryty odzysk: {FormatBytes(total)}{Environment.NewLine}{details}";

            StatusText = "Oczyszczanie zakończone. Ponownie analizuję dysk i aktualizuję listę…";
            await Task.Delay(100);
            await ScanCoreAsync();
            StatusText = "Oczyszczanie i ponowna analiza zakończone.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd oczyszczania: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartOperation))]
    private async Task RemoveSelectedDriverAsync()
    {
        if (IsBusy || SelectedDriver is null) return;
        var driver = SelectedDriver;
        if (!driver.Candidate || driver.Inbox || driver.BootCritical)
        {
            StatusText = "Ten pakiet nie został oznaczony jako bezpieczny kandydat do weryfikacji/usunięcia.";
            return;
        }
        var confirm = MessageBox.Show(
            $"Usunąć pakiet {driver.PublishedName}?{Environment.NewLine}{driver.Provider}{Environment.NewLine}{driver.OriginalName}{Environment.NewLine}Wersja: {driver.Version}{Environment.NewLine}{Environment.NewLine}" +
            "Usuwanie zostanie wykonane bez wymuszania (/force). Jeśli Windows uzna pakiet za używany, operacja zostanie odrzucona.",
            "Potwierdzenie usunięcia pakietu sterownika",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        IsBusy = true;
        StatusText = $"Usuwanie pakietu {driver.PublishedName} na {ComputerName}…";
        try
        {
            await Task.Delay(100);
            StatusText = await _service.RemoveDriverAsync(ComputerName, driver.PublishedName);
            StatusText += " Trwa ponowna analiza…";
            await Task.Delay(100);
            await ScanCoreAsync();
            StatusText = "Usuwanie sterownika i ponowna analiza zakończone.";
        }
        catch (Exception ex) { StatusText = "Nie usunięto sterownika: " + ex.Message; }
        finally { IsBusy = false; }
    }

    private bool CanStartOperation() => !IsBusy;

    private async Task ScanCoreAsync()
    {
        StatusText = $"Pobieranie informacji o dysku i plikach na {ComputerName}…";
        var result = await _service.ScanAsync(ComputerName);
        Areas.Clear();
        foreach (var area in result.Areas) Areas.Add(area);
        Drivers.Clear();
        foreach (var driver in result.Drivers.OrderByDescending(x => x.Candidate).ThenBy(x => x.Provider).ThenBy(x => x.PublishedName))
            Drivers.Add(driver);
        FreeBytes = result.FreeBytes;
        DriveSummary = $"{result.Drive} — wolne {FormatBytes(result.FreeBytes)} z {FormatBytes(result.TotalBytes)}";
        StatusText = $"Analiza zakończona: {result.Areas.Count(x => x.Bytes > 0)} kategorii zawiera dane; wykryto {result.DriverCandidates.Count} potencjalnie starszych pakietów sterowników.";
    }

    [RelayCommand]
    private void SelectRecommended()
    {
        foreach (var area in Areas) area.IsSelected = area.Id is "WindowsTemp" or "UserTemp" or "WindowsUpdateCache" or "DeliveryOptimization" or "ErrorReports" or "Thumbnails" or "RecycleBin" or "ComponentStore";
    }

    private static string FormatBytes(long bytes) => bytes >= 1024L * 1024 * 1024
        ? $"{bytes / 1024d / 1024d / 1024d:N2} GB"
        : $"{bytes / 1024d / 1024d:N1} MB";
}
