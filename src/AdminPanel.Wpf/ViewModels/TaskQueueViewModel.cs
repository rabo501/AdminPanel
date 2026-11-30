using System.Collections.ObjectModel;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class TaskQueueViewModel : ObservableObject
{
    private readonly TaskQueueService _queue;
    public ObservableCollection<TaskQueueItem> Tasks { get; } = [];
    [ObservableProperty] private TaskQueueItem? selectedTask;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Kolejka zadań administracyjnych.";

    public TaskQueueViewModel(TaskQueueService queue) => _queue = queue;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var selectedId = SelectedTask?.Id;
            var items = await _queue.GetRecentAsync();
            Tasks.Clear();
            foreach (var item in items) Tasks.Add(item);
            SelectedTask = selectedId.HasValue ? Tasks.FirstOrDefault(x => x.Id == selectedId.Value) : null;
            StatusText = $"Wyświetlono {Tasks.Count} ostatnich zadań. Zadania oczekujące: {Tasks.Count(x => x.Status == "Oczekuje")}; w trakcie: {Tasks.Count(x => x.Status == "W trakcie")}.";
        }
        catch (Exception ex) { StatusText = $"Nie udało się odświeżyć kolejki: {ex.Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task CancelSelectedAsync()
    {
        if (SelectedTask is null) return;
        var cancelled = await _queue.CancelPendingAsync(SelectedTask.Id);
        var taskId = SelectedTask.Id;
        await RefreshAsync();
        StatusText = cancelled
            ? $"Zadanie {taskId} anulowano przed uruchomieniem."
            : "Nie można anulować zadania, które już się rozpoczęło lub zakończyło.";
    }
}
