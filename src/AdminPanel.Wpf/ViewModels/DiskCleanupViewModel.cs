using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class DiskCleanupViewModel : ObservableObject
{
    private readonly DiskCleanupService _service;
    private readonly IDialogService _dialogs;
    public RangeObservableCollection<DiskCleanupArea> Areas { get; } = [];
    public RangeObservableCollection<DiskCleanupDriver> Drivers { get; } = [];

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

    public DiskCleanupViewModel(DiskCleanupService service, IDialogService dialogs)
    {
        _service = service;
        _dialogs = dialogs;
    }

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
        var dataWarning = new List<string>();
        if (selected.Contains("RecycleBin", StringComparer.OrdinalIgnoreCase))
            dataWarning.Add("Kosz: cała zawartość zostanie trwale usunięta i nie będzie można jej odzyskać.");
        if (selected.Contains("ErrorReports", StringComparer.OrdinalIgnoreCase))
            dataWarning.Add("Raporty błędów: starsze niż 7 dni zrzuty pamięci i raporty przydatne w diagnostyce zostaną usunięte.");
        var operationNotes = new List<string>
        {
            "Pliki młodsze niż 7 dni pozostaną na dysku. Nie są usuwane dokumenty użytkowników."
        };
        if (selected.Contains("ComponentStore", StringComparer.OrdinalIgnoreCase))
            operationNotes.Add("Konserwacja magazynu składników nie używa /ResetBase i zachowuje możliwość odinstalowania aktualizacji.");
        operationNotes.AddRange(dataWarning);
        var warningText = Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, operationNotes);
        if (!_dialogs.Confirm(
                $"Czy wykonać oczyszczanie na komputerze {ComputerName} dla kategorii:{Environment.NewLine}{names}{Environment.NewLine}{Environment.NewLine}" +
                "Operacja usuwa wyłącznie zawartość zaznaczonych kategorii i nie można jej cofnąć." + warningText,
                "Potwierdzenie głębokiego oczyszczania",
                isWarning: true))
            return;

        IsBusy = true;
        CleanupSummary = "";
        StatusText = $"Przygotowywanie głębokiego oczyszczania na {ComputerName}…";
        var freeBytesBeforeCleanup = FreeBytes;
        try
        {
            await Task.Delay(100); // pozwól UI pokazać stan przygotowania
            StatusText = $"Trwa oczyszczanie {selected.Length} kategorii na {ComputerName}. To może potrwać kilka minut…";
            await Task.Delay(100); // odśwież animację i komunikat przed długą operacją

            var result = await _service.CleanAsync(ComputerName, selected);
            var total = result.Results.Sum(x => x.FreedBytes);
            var details = string.Join(Environment.NewLine, result.Results.Select(x =>
                $"{x.Name}: {(x.FreedBytes > 0 ? FormatBytes(x.FreedBytes) + " — " : "")}{x.Message}"));

            StatusText = "Oczyszczanie zakończone. Ponownie analizuję dysk i aktualizuję listę…";
            await Task.Delay(100);
            await ScanCoreAsync();
            var observedChange = FreeBytes - freeBytesBeforeCleanup;
            var observedText = observedChange >= 0
                ? $"Wolnego miejsca przybyło: {FormatBytes(observedChange)}."
                : $"Wolnego miejsca ubyło: {FormatBytes(Math.Abs(observedChange))} (zmiany innych procesów mogły wpłynąć na pomiar).";
            CleanupSummary = $"Szacowany rozmiar usuniętych plików: {FormatBytes(total)}. {observedText}{Environment.NewLine}{details}";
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
        if (!_dialogs.Confirm(
                $"Usunąć pakiet {driver.PublishedName}?{Environment.NewLine}{driver.Provider}{Environment.NewLine}{driver.OriginalName}{Environment.NewLine}Wersja: {driver.Version}{Environment.NewLine}{Environment.NewLine}" +
                "Usuwanie zostanie wykonane bez wymuszania (/force). Jeśli Windows uzna pakiet za używany, operacja zostanie odrzucona. Usunięcie pakietu może odebrać możliwość powrotu do starszej wersji sterownika.",
                "Potwierdzenie usunięcia pakietu sterownika",
                isWarning: true))
            return;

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
        Areas.ReplaceAll(result.Areas);
        Drivers.ReplaceAll(result.Drivers.OrderByDescending(x => x.Candidate).ThenBy(x => x.Provider).ThenBy(x => x.PublishedName));
        FreeBytes = result.FreeBytes;
        DriveSummary = $"{result.Drive} — wolne {FormatBytes(result.FreeBytes)} z {FormatBytes(result.TotalBytes)}";
        StatusText = $"Analiza zakończona: {result.Areas.Count(x => x.Bytes > 0)} kategorii zawiera dane; wykryto {result.DriverCandidates.Count} potencjalnie starszych pakietów sterowników.";
    }

    [RelayCommand]
    private void SelectRecommended()
    {
        foreach (var area in Areas) area.IsSelected = area.Id is "WindowsTemp" or "UserTemp" or "WindowsUpdateCache" or "DeliveryOptimization" or "Thumbnails" or "ComponentStore";
    }

    private static string FormatBytes(long bytes) => bytes >= 1024L * 1024 * 1024
        ? $"{bytes / 1024d / 1024d / 1024d:N2} GB"
        : $"{bytes / 1024d / 1024d:N1} MB";
}
