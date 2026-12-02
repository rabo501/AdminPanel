using System.Collections.ObjectModel;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class MaintenanceWindowsViewModel : ObservableObject
{
    private readonly MaintenanceWindowService _service;
    public ObservableCollection<MaintenanceWindow> Windows { get; } = [];

    [ObservableProperty] private MaintenanceWindow? selectedWindow;
    [ObservableProperty] private string startTime = "22:00";
    [ObservableProperty] private string statusText = "Okna serwisowe służą do planowania prac. Nie uruchamiają instalacji ani restartów automatycznie.";
    [ObservableProperty] private bool isBusy;

    public MaintenanceWindowsViewModel(MaintenanceWindowService service) => _service = service;

    partial void OnSelectedWindowChanged(MaintenanceWindow? value)
    {
        if (value is not null) StartTime = value.StartLocal.ToString("HH:mm");
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var items = await _service.GetAllAsync();
            Windows.Clear();
            foreach (var item in items) Windows.Add(item);
            SelectedWindow = Windows.FirstOrDefault();
            StatusText = $"Wczytano {Windows.Count} okien serwisowych.";
        }
        catch (Exception ex) { StatusText = $"Nie udało się wczytać okien: {ex.Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void AddNew()
    {
        var item = new MaintenanceWindow { Name = "Nowe okno serwisowe", StartLocal = DateTime.Now.Date.AddDays(1).AddHours(22) };
        Windows.Add(item);
        SelectedWindow = item;
        StatusText = "Uzupełnij dane i zapisz nowe okno serwisowe.";
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy || SelectedWindow is null) return;
        if (!TimeSpan.TryParse(StartTime, out var time) || time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))
        {
            StatusText = "Podaj prawidłową godzinę w formacie HH:mm.";
            return;
        }

        SelectedWindow.StartLocal = SelectedWindow.StartLocal.Date.Add(time);
        IsBusy = true;
        try
        {
            await _service.SaveAsync(SelectedWindow);
            var savedId = SelectedWindow.Id;
            var refreshed = await _service.GetAllAsync();
            Windows.Clear();
            foreach (var item in refreshed) Windows.Add(item);
            SelectedWindow = Windows.FirstOrDefault(x => x.Id == savedId) ?? Windows.LastOrDefault();
            StatusText = "Okno serwisowe zostało zapisane w lokalnej bazie AdminPanel.";
        }
        catch (Exception ex) { StatusText = $"Nie udało się zapisać okna: {ex.Message}"; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (IsBusy || SelectedWindow is null) return;
        var item = SelectedWindow;
        if (item.Id != 0) await _service.DeleteAsync(item.Id);
        Windows.Remove(item);
        SelectedWindow = Windows.FirstOrDefault();
        StatusText = "Okno serwisowe zostało usunięte.";
    }
}
