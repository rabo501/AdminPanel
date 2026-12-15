using AdminPanel.Collections;
using System.IO;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class WindowsUpdateComplianceViewModel : ObservableObject
{
    private readonly ActiveDirectoryService _directory;
    private readonly WindowsUpdateService _updates;
    private readonly WorkstationInventoryService _inventory;
    private readonly TaskQueueService _queue;
    private readonly IDialogService _dialogs;
    public RangeObservableCollection<WindowsUpdateComplianceItem> Computers { get; } = [];

    [ObservableProperty] private bool includeServers;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Weryfikacja obejmuje aktualizacje oczekujące oraz restart wymagany przez system.";
    [ObservableProperty] private int scannedCount;
    [ObservableProperty] private int compliantCount;
    [ObservableProperty] private int updatesCount;
    [ObservableProperty] private int rebootCount;

    public WindowsUpdateComplianceViewModel(ActiveDirectoryService directory, WindowsUpdateService updates,
        WorkstationInventoryService inventory, TaskQueueService queue, IDialogService dialogs)
    { _directory = directory; _updates = updates; _inventory = inventory; _queue = queue; _dialogs = dialogs; }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Pobieranie listy komputerów domenowych…";
        try
        {
            var ad = await _directory.GetComputersAsync();
            var targets = ad.Computers.Where(x => x.Enabled && !string.IsNullOrWhiteSpace(x.DnsHostName) && (IncludeServers || !x.IsServer))
                .Select(x => x.DnsHostName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (targets.Length == 0) { StatusText = "Brak aktywnych komputerów do sprawdzenia."; return; }
            IReadOnlyList<WindowsUpdateScanResult> updateResults = [];
            IReadOnlyList<WorkstationInventory> inventoryResults = [];
            await _queue.EnqueueAndWaitAsync("Raport zgodności Windows Update", $"Skan zgodności {targets.Length} komputerów",
                string.Join(", ", targets), async (taskId, ct) =>
                {
                    await _queue.UpdateProgressAsync(taskId, 5, "Skanowanie Windows Update i stanu restartu.");
                    updateResults = await _updates.ScanAsync(targets, cancellationToken: ct);
                    await _queue.UpdateProgressAsync(taskId, 55, "Sprawdzanie stanu restartu i inwentaryzacji systemu.");
                    inventoryResults = await _inventory.ScanAsync(targets, cancellationToken: ct);
                    await _queue.UpdateProgressAsync(taskId, 100, "Raport zgodności zebrany.");
                });

            var inventory = inventoryResults.ToDictionary(x => x.ComputerName, StringComparer.OrdinalIgnoreCase);
            var rows = updateResults
                .OrderBy(x => x.ComputerName, StringComparer.OrdinalIgnoreCase)
                .Select(scan =>
                {
                    inventory.TryGetValue(scan.ComputerName, out var pc);
                    var rebootCheckSucceeded = pc?.Status == "Online";
                    var isCurrent = scan.Status == "Online" && rebootCheckSucceeded && scan.UpdateCount == 0 && pc?.RebootPending != true;
                    return new WindowsUpdateComplianceItem
                    {
                        ComputerName = scan.ComputerName,
                        ScanStatus = scan.Status,
                        PendingUpdates = scan.UpdateCount,
                        RebootCheckSucceeded = rebootCheckSucceeded,
                        RebootPending = pc?.RebootPending == true,
                        ScannedAt = scan.ScannedAt,
                        Details = !string.IsNullOrWhiteSpace(scan.ErrorMessage) ? scan.ErrorMessage :
                            !string.IsNullOrWhiteSpace(scan.WarningMessage) ? scan.WarningMessage :
                            !rebootCheckSucceeded ? "Nie udało się potwierdzić stanu restartu." :
                            isCurrent ? "Aktualny – brak oczekujących aktualizacji i restartu." : string.Empty
                    };
                });
            Computers.ReplaceAll(rows);
            ScannedCount = Computers.Count(x => x.ScanStatus == "Online" && x.RebootCheckSucceeded);
            CompliantCount = Computers.Count(x => x.ScanStatus == "Online" && x.RebootCheckSucceeded && x.PendingUpdates == 0 && !x.RebootPending);
            UpdatesCount = Computers.Sum(x => x.PendingUpdates);
            RebootCount = Computers.Count(x => x.RebootPending);
            StatusText = $"Raport zgodności: {CompliantCount}/{ScannedCount} komputerów zgodnych; {UpdatesCount} oczekujących aktualizacji; {RebootCount} wymagających restartu. Dane są aktualną migawką – ponów skan po restarcie, aby potwierdzić zgodność.";
        }
        catch (Exception ex) { StatusText = "Nie udało się przygotować raportu zgodności: " + ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        if (Computers.Count == 0) { StatusText = "Najpierw wykonaj skan zgodności."; return; }
        var filePath = _dialogs.ShowSaveFileDialog(
            "Eksport raportu zgodności Windows Update",
            "CSV (*.csv)|*.csv",
            ".csv",
            $"AdminPanel_Zgodnosc_WindowsUpdate_{DateTime.Now:yyyyMMdd_HHmm}.csv");
        if (string.IsNullOrWhiteSpace(filePath)) return;
        static string Csv(string? value) => InputValidation.CsvEscape(value);
        var lines = new List<string> { "Komputer;Status skanu;Oczekujące aktualizacje;Weryfikacja restartu;Wymagany restart;Czas skanu;Szczegóły" };
        lines.AddRange(Computers.Select(x => string.Join(";", Csv(x.ComputerName), Csv(x.ScanStatus),
            x.PendingUpdates.ToString(System.Globalization.CultureInfo.InvariantCulture), Csv(x.RebootCheckSucceeded ? "Sprawdzono" : "Niepotwierdzono"),
            Csv(x.RebootPending ? "Tak" : "Nie"), Csv(x.ScannedAt), Csv(x.Details))));
        try
        {
            await File.WriteAllTextAsync(filePath, "\uFEFF" + string.Join(Environment.NewLine, lines), System.Text.Encoding.UTF8);
            StatusText = "Raport zapisano: " + filePath;
        }
        catch (Exception ex) { StatusText = "Eksport nie powiódł się: " + ex.Message; }
    }
}
