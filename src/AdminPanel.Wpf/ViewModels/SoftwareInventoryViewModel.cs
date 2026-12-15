using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class SoftwareInventoryViewModel : ObservableObject
{
    private readonly ActiveDirectoryService _directory;
    private readonly SoftwareInventoryService _inventory;
    private readonly TaskQueueService _taskQueue;
    private CancellationTokenSource? _scanCts;
    public RangeObservableCollection<SoftwareInventoryItem> Items { get; } = [];
    [ObservableProperty] private string filterText = string.Empty;
    [ObservableProperty] private string statusText = "Uruchom skanowanie, aby zebrać listę zainstalowanych programów na komputerach domenowych.";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private int computerCount;
    [ObservableProperty] private int softwareCount;
    [ObservableProperty] private int distinctSoftwareCount;
    [ObservableProperty] private int failedComputerCount;
    public IRelayCommand CancelRefreshCommand { get; }

    public SoftwareInventoryViewModel(ActiveDirectoryService directory, SoftwareInventoryService inventory, TaskQueueService taskQueue)
    {
        _directory = directory;
        _inventory = inventory;
        _taskQueue = taskQueue;
        CancelRefreshCommand = new RelayCommand(() => _scanCts?.Cancel(), () => IsBusy);
    }

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    private IReadOnlyList<SoftwareInventoryItem> _allItems = [];

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        _scanCts = new CancellationTokenSource();
        IsBusy = true;
        CancelRefreshCommand.NotifyCanExecuteChanged();
        StatusText = "Pobieranie listy aktywnych komputerów z AD…";
        try
        {
            await _taskQueue.EnqueueAndWaitAsync("Inwentaryzacja oprogramowania", "Skanowanie oprogramowania stacji", "Aktywne stacje robocze z AD",
                async (taskId, queueToken) =>
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(queueToken, _scanCts.Token);
                    timeout.CancelAfter(TimeSpan.FromMinutes(10));
                    await _taskQueue.UpdateProgressAsync(taskId, 5, "Pobieranie listy aktywnych komputerów z AD.");
                    var ad = await _directory.GetComputersAsync(timeout.Token);
                    var targets = ad.Computers.Where(x => x.Enabled && !x.IsServer && !string.IsNullOrWhiteSpace(x.DnsHostName))
                        .Select(x => x.DnsHostName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if (targets.Length == 0)
                    {
                        _allItems = [];
                        Items.Clear();
                        ComputerCount = SoftwareCount = DistinctSoftwareCount = FailedComputerCount = 0;
                        StatusText = $"AD zwróciło {ad.Computers.Count} kont komputerów, ale żadne nie spełnia kryteriów aktywnej stacji roboczej z nazwą DNS.";
                        return;
                    }
                    StatusText = $"Odczyt listy programów z {targets.Length} stacji przez WinRM…";
                    await _taskQueue.UpdateProgressAsync(taskId, 15, $"Skanowanie {targets.Length} stacji przez WinRM.");
                    var scan = await _inventory.ScanAsync(targets, timeout.Token);
                    _allItems = scan.Items;
                    ComputerCount = scan.RespondingComputers.Count;
                    FailedComputerCount = scan.FailedComputers.Count;
                    SoftwareCount = _allItems.Count;
                    DistinctSoftwareCount = _allItems.Select(x => x.Name).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                    ApplyFilter();
                    var summary = $"Skanowanie zakończone: {SoftwareCount} wpisów oprogramowania na {ComputerCount} z {targets.Length} stacji; {DistinctSoftwareCount} unikalnych programów.";
                    if (FailedComputerCount > 0)
                        summary += $" Brak połączenia z {FailedComputerCount} komputerami: {string.Join(", ", scan.FailedComputers.Take(5))}{(FailedComputerCount > 5 ? "…" : "")}.";
                    if (SoftwareCount == 0) summary += " Nie znaleziono wpisów — sprawdź dostępność WinRM i uprawnienia do zdalnego odczytu rejestru.";
                    if (scan.ConnectionErrors.Count > 0) summary += $" Przykładowy błąd WinRM: {scan.ConnectionErrors[0]}";
                    StatusText = summary + " Wyniki są migawką odczytu.";
                    await _taskQueue.UpdateProgressAsync(taskId, 100, $"Zakończono: {ComputerCount}/{targets.Length} komputerów odpowiedziało.");
                });
        }
        catch (OperationCanceledException) { StatusText = "Inwentaryzacja została anulowana lub przekroczyła limit 10 minut."; }
        catch (Exception ex)
        {
            _allItems = [];
            Items.Clear();
            ComputerCount = SoftwareCount = DistinctSoftwareCount = FailedComputerCount = 0;
            StatusText = "Inwentaryzacja nie powiodła się: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
            _scanCts.Dispose();
            _scanCts = null;
            CancelRefreshCommand.NotifyCanExecuteChanged();
        }
    }

    private void ApplyFilter()
    {
        var q = FilterText.Trim();
        Items.ReplaceAll(string.IsNullOrEmpty(q) ? _allItems :
            _allItems.Where(x => x.ComputerName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Version.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase)));
    }
}
