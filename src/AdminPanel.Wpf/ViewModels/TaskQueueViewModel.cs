using System.Windows;
using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class TaskQueueViewModel : ObservableObject, IDisposable
{
    private readonly TaskQueueService _queue;

    public RangeObservableCollection<TaskQueueItem> Tasks { get; } = [];
    [ObservableProperty] private TaskQueueItem? selectedTask;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Kolejka zadań administracyjnych.";

    public TaskQueueViewModel(TaskQueueService queue)
    {
        _queue = queue;
        _queue.TaskUpdated += OnQueueTaskUpdated;
    }

    private void OnQueueTaskUpdated(TaskProgressUpdate update)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => ApplyProgressUpdate(update));
            return;
        }
        ApplyProgressUpdate(update);
    }

    private void ApplyProgressUpdate(TaskProgressUpdate update)
    {
        var idx = -1;
        for (var i = 0; i < Tasks.Count; i++)
        {
            if (Tasks[i].Id == update.Id)
            {
                idx = i;
                break;
            }
        }

        if (idx < 0)
        {
            if (!IsBusy)
                _ = RefreshAsync();
            return;
        }

        var current = Tasks[idx];
        var wasSelected = SelectedTask?.Id == current.Id;
        var startedUtc = current.StartedUtc ?? (update.Status == "W trakcie" ? DateTime.UtcNow : null);
        var completedUtc = update.Status is "Zakończono" or "Błąd" or "Anulowano"
            ? (current.CompletedUtc ?? DateTime.UtcNow)
            : current.CompletedUtc;

        var updated = current with
        {
            Status = update.Status,
            Progress = update.Progress,
            Message = string.IsNullOrEmpty(update.Message) ? current.Message : update.Message,
            StartedUtc = startedUtc,
            CompletedUtc = completedUtc
        };

        Tasks[idx] = updated;
        if (wasSelected)
            SelectedTask = updated;

        StatusText = $"Wyświetlono {Tasks.Count} ostatnich zadań. Zadania oczekujące: {Tasks.Count(x => x.Status == "Oczekuje")}; w trakcie: {Tasks.Count(x => x.Status == "W trakcie")}.";
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var selectedId = SelectedTask?.Id;
            var items = await _queue.GetRecentAsync();
            Tasks.ReplaceAll(items);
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

    public void Dispose()
    {
        _queue.TaskUpdated -= OnQueueTaskUpdated;
    }
}
