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
    public RangeObservableCollection<SoftwareInventoryItem> Items { get; } = [];
    [ObservableProperty] private string filterText = string.Empty;
    [ObservableProperty] private string statusText = "Uruchom skanowanie, aby zebrać listę zainstalowanych programów na komputerach domenowych.";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private int computerCount;
    [ObservableProperty] private int softwareCount;
    [ObservableProperty] private int distinctSoftwareCount;
    [ObservableProperty] private int failedComputerCount;

    public SoftwareInventoryViewModel(ActiveDirectoryService directory, SoftwareInventoryService inventory)
    { _directory = directory; _inventory = inventory; }

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    private IReadOnlyList<SoftwareInventoryItem> _allItems = [];

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Pobieranie listy aktywnych komputerów z AD…";
        try
        {
            var ad = await _directory.GetComputersAsync();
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
            var scan = await _inventory.ScanAsync(targets);
            _allItems = scan.Items;
            ComputerCount = scan.RespondingComputers.Count;
            FailedComputerCount = scan.FailedComputers.Count;
            SoftwareCount = _allItems.Count;
            DistinctSoftwareCount = _allItems.Select(x => x.Name).Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).Count();
            ApplyFilter();

            var summary = $"Skanowanie zakończone: {SoftwareCount} wpisów oprogramowania na {ComputerCount} z {targets.Length} stacji; " +
                $"{DistinctSoftwareCount} unikalnych programów.";
            if (FailedComputerCount > 0)
            {
                var failedSample = string.Join(", ", scan.FailedComputers.Take(5));
                summary += $" Brak połączenia z {FailedComputerCount} komputerami: {failedSample}" +
                    (FailedComputerCount > 5 ? "…" : "") + ".";
            }
            if (SoftwareCount == 0)
                summary += " Nie znaleziono wpisów — sprawdź dostępność WinRM i uprawnienia do zdalnego odczytu rejestru.";
            if (scan.ConnectionErrors.Count > 0)
                summary += $" Przykładowy błąd WinRM: {scan.ConnectionErrors[0]}";
            StatusText = summary + " Wyniki są migawką odczytu.";
        }
        catch (Exception ex)
        {
            _allItems = [];
            Items.Clear();
            ComputerCount = SoftwareCount = DistinctSoftwareCount = FailedComputerCount = 0;
            StatusText = "Inwentaryzacja nie powiodła się: " + ex.Message;
        }
        finally { IsBusy = false; }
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
