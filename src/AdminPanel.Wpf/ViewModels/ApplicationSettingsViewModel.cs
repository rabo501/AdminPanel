using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AdminPanel.Services;

namespace AdminPanel.ViewModels;

public partial class ApplicationSettingsViewModel : ObservableObject
{
    private readonly ApplicationSettingsService _settings;

    [ObservableProperty] private string domainController = string.Empty;
    [ObservableProperty] private string searchBase = string.Empty;
    [ObservableProperty] private int maxConcurrentTasks = 5;
    [ObservableProperty] private string statusText = "Ustawienia są przechowywane lokalnie w bazie AdminPanel.";
    [ObservableProperty] private bool isBusy;

    public ApplicationSettingsViewModel(ApplicationSettingsService settings)
    {
        _settings = settings;
        Load();
    }

    private void Load()
    {
        DomainController = _settings.DomainController;
        SearchBase = _settings.SearchBase;
        MaxConcurrentTasks = _settings.MaxConcurrentTasks;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        if (MaxConcurrentTasks is < 1 or > 20)
        {
            StatusText = "Limit równoległości musi mieścić się w zakresie 1–20.";
            return;
        }

        IsBusy = true;
        try
        {
            await _settings.SaveAsync(DomainController, SearchBase, MaxConcurrentTasks);
            StatusText = "Ustawienia zapisano w bazie. Kontroler domeny i SearchBase są używane od razu. Zmiana limitu równoległości będzie aktywna po ponownym uruchomieniu aplikacji.";
        }
        catch (Exception ex)
        {
            StatusText = "Nie udało się zapisać ustawień: " + ex.Message;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void ResetToDefaults()
    {
        DomainController = string.Empty;
        SearchBase = string.Empty;
        MaxConcurrentTasks = 5;
        StatusText = "Przywrócono wartości domyślne w formularzu. Zapisz, aby je zastosować.";
    }
}
