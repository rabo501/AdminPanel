using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class MonitoringViewModel : ObservableObject
{
    private readonly ActiveDirectoryService _directory;
    private readonly WorkstationMonitoringService _monitoring;
    private readonly TaskQueueService _queue;
    private readonly MonitoringHistoryService _history;
    public RangeObservableCollection<WorkstationMonitoringResult> Results { get; } = [];
    public RangeObservableCollection<MonitoringHistoryEntry> History { get; } = [];

    [ObservableProperty] private bool includeServers;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Uruchom odczyt monitoringu, aby sprawdzić zasoby i stan usług komputerów domenowych.";
    [ObservableProperty] private int totalCount;
    [ObservableProperty] private int onlineCount;
    [ObservableProperty] private int warningCount;
    [ObservableProperty] private WorkstationMonitoringResult? selectedResult;

    public MonitoringViewModel(ActiveDirectoryService directory, WorkstationMonitoringService monitoring, TaskQueueService queue, MonitoringHistoryService history)
    { _directory = directory; _monitoring = monitoring; _queue = queue; _history = history; }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Pobieranie listy komputerów z Active Directory…";
        try
        {
            var ad = await _directory.GetComputersAsync();
            var targets = ad.Computers.Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.DnsHostName) && (IncludeServers || !x.IsServer))
                .Select(x => x.DnsHostName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (targets.Length == 0) { StatusText = "Brak aktywnych komputerów do monitorowania."; return; }
            IReadOnlyList<WorkstationMonitoringResult> result = [];
            long queueTaskId = 0;
            var progress = new Progress<WorkstationMonitoringProgress>(item =>
            {
                StatusText = $"Monitoring {item.ComputerName}: wykonano {item.Completed}/{item.Total}; aktywne zadania {item.ActiveCount}/{item.MaxConcurrency}.";
                if (queueTaskId > 0)
                    _queue.ReportProgress(queueTaskId,
                        item.Total == 0 ? 0 : (int)Math.Round(item.Completed * 100.0 / item.Total),
                        $"Monitoring {item.ComputerName}; wykonano {item.Completed}/{item.Total}.");
            });
            await _queue.EnqueueAndWaitAsync("Monitoring infrastruktury", $"Odczyt monitoringu {targets.Length} komputerów",
                string.Join(", ", targets), async (taskId, ct) =>
                {
                    queueTaskId = taskId;
                    await _queue.UpdateProgressAsync(taskId, 1, "Rozpoczęto odczyt monitoringu.");
                    result = await _monitoring.ScanAsync(targets, progress, ct);
                    await _queue.UpdateProgressAsync(taskId, 100, "Zakończono odczyt monitoringu.");
                });
            await _history.SaveAsync(result);
            History.ReplaceAll(await _history.GetRecentAsync(300));
            SelectedResult = null;
            Results.ReplaceAll(result.OrderByDescending(x => x.HasWarning).ThenBy(x => x.ComputerName));
            TotalCount = Results.Count;
            OnlineCount = Results.Count(x => x.Success);
            WarningCount = Results.Count(x => x.HasWarning);
            StatusText = $"Monitoring zakończony: {OnlineCount}/{TotalCount} dostępnych; {WarningCount} komputerów wymaga uwagi. Dane są migawką z bieżącego odczytu, nie ciągłym monitoringiem.";
        }
        catch (Exception ex) { StatusText = "Monitoring nie powiódł się: " + ex.Message; }
        finally { IsBusy = false; }
    }
}
