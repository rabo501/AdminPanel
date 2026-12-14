using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class EventLogViewModel : ObservableObject
{
    private readonly WindowsEventLogService _events;
    private readonly TaskQueueService _queue;
    public RangeObservableCollection<RemoteEventLogResult> Entries { get; } = [];
    private IReadOnlyList<RemoteEventLogResult> _allEntries = [];

    [ObservableProperty] private string computerName = string.Empty;
    [ObservableProperty] private string selectedLog = "System";
    [ObservableProperty] private string selectedLevel = "Wszystkie";
    [ObservableProperty] private int hours = 24;
    [ObservableProperty] private int maxEvents = 100;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Podaj nazwę komputera i uruchom odczyt dziennika.";
    [ObservableProperty] private int errorCount;
    [ObservableProperty] private int warningCount;

    partial void OnSelectedLevelChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var filtered = SelectedLevel switch
        {
            "Błędy" => _allEntries.Where(x => x.Level is "Błąd" or "Krytyczny"),
            "Krytyczne" => _allEntries.Where(x => x.Level == "Krytyczny"),
            "Ostrzeżenia" => _allEntries.Where(x => x.Level == "Ostrzeżenie"),
            _ => _allEntries
        };
        Entries.ReplaceAll(filtered);
    }

    public EventLogViewModel(WindowsEventLogService events, TaskQueueService queue)
    {
        _events = events;
        _queue = queue;
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            IReadOnlyList<RemoteEventLogResult> result = [];
            await _queue.EnqueueAndWaitAsync("Analiza zdarzeń Windows",
                $"Odczyt {SelectedLog} z {ComputerName}", ComputerName,
                async (id, ct) =>
                {
                    await _queue.UpdateProgressAsync(id, 5, "Łączenie z komputerem.");
                    result = await _events.ReadAsync(ComputerName, SelectedLog, Hours, MaxEvents, ct);
                    await _queue.UpdateProgressAsync(id, 100, $"Pobrano {result.Count} zdarzeń.");
                });
            _allEntries = result.OrderByDescending(x => DateTime.TryParse(x.TimeCreated, out var d) ? d : DateTime.MinValue).ToArray();
            ApplyFilter();
            ErrorCount = Entries.Count(x => x.Level is "Błąd" or "Krytyczny");
            WarningCount = Entries.Count(x => x.Level == "Ostrzeżenie");
            StatusText = $"Pobrano {Entries.Count} zdarzeń z {ComputerName}. Błędy: {ErrorCount}; ostrzeżenia: {WarningCount}.";
        }
        catch (OperationCanceledException) { StatusText = "Odczyt anulowano."; }
        catch (Exception ex) { StatusText = "Nie udało się odczytać dziennika: " + ex.Message; }
        finally { IsBusy = false; }
    }
}
