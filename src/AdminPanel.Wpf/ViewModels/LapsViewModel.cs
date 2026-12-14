using System.Windows;
using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class LapsViewModel : ObservableObject
{
    private readonly DirectorySecurityService _service;
    private readonly IDialogService _dialogs;
    private CancellationTokenSource? _secretTimeout;
    public RangeObservableCollection<LapsComputerStatus> Computers { get; } = [];

    [ObservableProperty] private LapsComputerStatus? selectedComputer;
    [ObservableProperty] private LapsPasswordResult? revealedPassword;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusText = "Wczytaj stan LAPS z Active Directory.";

    public IEnumerable<LapsComputerStatus> FilteredComputers =>
        string.IsNullOrWhiteSpace(SearchText) ? Computers :
        Computers.Where(x => x.ComputerName.Contains(SearchText, StringComparison.OrdinalIgnoreCase));
    partial void OnSearchTextChanged(string value) => OnPropertyChanged(nameof(FilteredComputers));
    partial void OnSelectedComputerChanged(LapsComputerStatus? value) => ClearSecret();

    public LapsViewModel(DirectorySecurityService service, IDialogService dialogs)
    {
        _service = service;
        _dialogs = dialogs;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ClearSecret();
        try
        {
            var rows = await _service.GetLapsStatusesAsync();
            Computers.ReplaceAll(rows);
            OnPropertyChanged(nameof(FilteredComputers));
            StatusText = $"Sprawdzono {Computers.Count} aktywnych komputerów. Brak danych LAPS: {Computers.Count(x => x.Status == "Brak danych")}; wygasłe: {Computers.Count(x => x.Status == "Wygasło")}.";
        }
        catch (Exception ex) { StatusText = "Nie udało się sprawdzić LAPS: " + ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task RevealPasswordAsync()
    {
        if (IsBusy || SelectedComputer is null) return;
        if (!_dialogs.Confirm(
                $"Czy odczytać hasło LAPS dla komputera {SelectedComputer.ComputerName}?\n\nOdczyt zostanie zapisany w audycie. Hasło nie będzie zapisywane w bazie ani logach.",
                "Kontrolowany odczyt hasła LAPS",
                isWarning: true))
            return;

        IsBusy = true;
        ClearSecret();
        try
        {
            RevealedPassword = await _service.RevealLapsPasswordAsync(SelectedComputer.ComputerName);
            _secretTimeout?.Cancel();
            _secretTimeout?.Dispose();
            _secretTimeout = new CancellationTokenSource();
            _ = ClearSecretAfterDelayAsync(_secretTimeout.Token);
            StatusText = $"Hasło odczytano dla {RevealedPassword.Account}. Zostanie automatycznie ukryte po 60 sekundach.";
        }
        catch (Exception ex) { StatusText = "Nie udało się odczytać hasła LAPS: " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task ClearSecretAfterDelayAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(60), cancellationToken);
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is not null)
            {
                await dispatcher.InvokeAsync(() =>
                {
                    ClearSecret();
                    StatusText = "Hasło LAPS zostało automatycznie ukryte.";
                });
            }
            else
            {
                ClearSecret();
                StatusText = "Hasło LAPS zostało automatycznie ukryte.";
            }
        }
        catch (OperationCanceledException) { }
    }

    [RelayCommand]
    public void ClearSecret()
    {
        _secretTimeout?.Cancel();
        _secretTimeout?.Dispose();
        _secretTimeout = null;
        RevealedPassword = null;
        OnPropertyChanged(nameof(RevealedPassword));
    }
}
