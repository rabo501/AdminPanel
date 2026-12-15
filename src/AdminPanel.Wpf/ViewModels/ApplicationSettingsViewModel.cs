using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AdminPanel.Services;

namespace AdminPanel.ViewModels;

public partial class ApplicationSettingsViewModel : ObservableObject
{
    private readonly ApplicationSettingsService _settings;

    [ObservableProperty] private string domainController = string.Empty;
    [ObservableProperty] private string searchBase = string.Empty;
    [ObservableProperty] private string serverOuFilter = string.Empty;
    [ObservableProperty] private string disabledUsersOu = string.Empty;
    [ObservableProperty] private int maxConcurrentTasks = 5;
    [ObservableProperty] private int diskWarningThresholdPercent = 15;
    [ObservableProperty] private int certificateExpiryDays = 30;
    [ObservableProperty] private int inactiveAccountDays = 90;
    [ObservableProperty] private string remoteDesktopClientPath = "mstsc.exe";
    [ObservableProperty] private bool readOnlyMode;
    [ObservableProperty] private string statusText = "Ustawienia są przechowywane lokalnie w bazie AdminPanel.";
    [ObservableProperty] private bool isBusy;

    public bool IsReadOnlyModeActive => _settings.ReadOnlyMode;

    public ApplicationSettingsViewModel(ApplicationSettingsService settings)
    {
        _settings = settings;
        Load();
    }

    private void Load()
    {
        DomainController = _settings.DomainController;
        SearchBase = _settings.SearchBase;
        ServerOuFilter = _settings.ServerOuFilter;
        DisabledUsersOu = _settings.DisabledUsersOu;
        MaxConcurrentTasks = _settings.MaxConcurrentTasks;
        DiskWarningThresholdPercent = _settings.DiskWarningThresholdPercent;
        CertificateExpiryDays = _settings.CertificateExpiryDays;
        InactiveAccountDays = _settings.InactiveAccountDays;
        RemoteDesktopClientPath = _settings.RemoteDesktopClientPath;
        ReadOnlyMode = _settings.ReadOnlyMode;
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
        if (DiskWarningThresholdPercent is < 5 or > 50)
        {
            StatusText = "Próg ostrzegawczy dysku musi mieścić się w zakresie 5–50%.";
            return;
        }
        if (CertificateExpiryDays is < 7 or > 180)
        {
            StatusText = "Okres alertu certyfikatów musi mieścić się w zakresie 7–180 dni.";
            return;
        }
        if (InactiveAccountDays is < 14 or > 365)
        {
            StatusText = "Próg nieaktywnych kont musi mieścić się w zakresie 14–365 dni.";
            return;
        }

        IsBusy = true;
        try
        {
            await _settings.SaveAsync(
                DomainController,
                SearchBase,
                MaxConcurrentTasks,
                ServerOuFilter,
                DisabledUsersOu,
                DiskWarningThresholdPercent,
                CertificateExpiryDays,
                InactiveAccountDays,
                RemoteDesktopClientPath,
                ReadOnlyMode);

            OnPropertyChanged(nameof(IsReadOnlyModeActive));
            StatusText = ReadOnlyMode
                ? "Ustawienia zapisano. Tryb Tylko do odczytu jest aktywny — operacje modyfikujące zostały zablokowane."
                : "Ustawienia zapisano w bazie. Nowe limity równoległości, progi alertów, OU i narzędzia obowiązują od razu.";
        }
        catch (Exception ex)
        {
            StatusText = "Nie udało się zapisać ustawień: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ResetToDefaults()
    {
        DomainController = string.Empty;
        SearchBase = string.Empty;
        ServerOuFilter = string.Empty;
        DisabledUsersOu = string.Empty;
        MaxConcurrentTasks = 5;
        DiskWarningThresholdPercent = 15;
        CertificateExpiryDays = 30;
        InactiveAccountDays = 90;
        RemoteDesktopClientPath = "mstsc.exe";
        ReadOnlyMode = false;
        StatusText = "Przywrócono wartości domyślne w formularzu. Zapisz, aby je zastosować.";
    }
}
