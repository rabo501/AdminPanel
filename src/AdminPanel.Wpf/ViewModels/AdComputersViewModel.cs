using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class AdComputersViewModel : ObservableObject
{
    private readonly ActiveDirectoryService _activeDirectory;

    public ObservableCollection<AdComputer> Computers { get; } = [];
    public ICollectionView FilteredComputers { get; }

    [ObservableProperty] private string domainName = "Niepołączono";
    [ObservableProperty] private string domainController = string.Empty;
    [ObservableProperty] private string statusText = "Wybierz „Odśwież listę”, aby pobrać komputery z domeny.";
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private int computerCount;
    [ObservableProperty] private int enabledCount;
    [ObservableProperty] private int disabledCount;

    public AdComputersViewModel(ActiveDirectoryService activeDirectory)
    {
        _activeDirectory = activeDirectory;
        FilteredComputers = CollectionViewSource.GetDefaultView(Computers);
        FilteredComputers.Filter = FilterComputer;
    }

    partial void OnSearchTextChanged(string value) => FilteredComputers.Refresh();

    private bool FilterComputer(object item)
    {
        if (item is not AdComputer computer)
            return false;

        if (string.IsNullOrWhiteSpace(SearchText))
            return true;

        var term = SearchText.Trim();
        return computer.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || computer.DnsHostName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || computer.OperatingSystem.Contains(term, StringComparison.OrdinalIgnoreCase)
            || computer.DistinguishedName.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        StatusText = "Łączenie z Active Directory i pobieranie listy komputerów…";

        try
        {
            var snapshot = await _activeDirectory.GetComputersAsync();
            Computers.Clear();
            foreach (var computer in snapshot.Computers)
                Computers.Add(computer);

            DomainName = snapshot.Domain;
            DomainController = snapshot.DomainController;
            ComputerCount = Computers.Count;
            EnabledCount = Computers.Count(x => x.Enabled);
            DisabledCount = ComputerCount - EnabledCount;
            FilteredComputers.Refresh();
            StatusText = $"Pobrano {ComputerCount} obiektów komputerów.";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się pobrać danych: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public Task RefreshDataAsync() => RefreshAsync();
}
