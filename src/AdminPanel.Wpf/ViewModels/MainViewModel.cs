using System.Security.Principal;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AdminPanel.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AdminPanel.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly DashboardViewModel _dashboard;
    private readonly AdComputersViewModel _adComputers;
    private readonly AdUsersViewModel _adUsers;
    private readonly WorkstationsViewModel _workstations;
    private readonly WindowsUpdatesViewModel _windowsUpdates;
    private readonly AuditLogViewModel _auditLog;
    private readonly MaintenanceWindowsViewModel _maintenanceWindows;
    private readonly TaskQueueViewModel _taskQueue;
    private readonly ApplicationSettingsViewModel _settings;
    private readonly EnvironmentCheckViewModel _environmentCheck;
    private readonly IServiceProvider _services;

    [ObservableProperty] private object currentView = null!;
    [ObservableProperty] private string pageTitle = "Pulpit główny";
    [ObservableProperty] private string pageSubtitle = "Przegląd środowiska i najważniejszych zadań administracyjnych";
    [ObservableProperty] private string statusMessage = "Aplikacja uruchomiona. Moduły inwentaryzacji działają w trybie tylko do odczytu.";
    [ObservableProperty] private string currentIdentity = WindowsIdentity.GetCurrent().Name;
    [ObservableProperty] private string environmentLabel = "Środowisko domenowe • bieżący kontekst Windows";

    public MainViewModel(
        DashboardViewModel dashboard,
        AdComputersViewModel adComputers,
        AdUsersViewModel adUsers,
        WorkstationsViewModel workstations,
        WindowsUpdatesViewModel windowsUpdates,
        AuditLogViewModel auditLog,
        MaintenanceWindowsViewModel maintenanceWindows, TaskQueueViewModel taskQueue,
        ApplicationSettingsViewModel settings, EnvironmentCheckViewModel environmentCheck, IServiceProvider services)
    {
        _dashboard = dashboard;
        _adComputers = adComputers;
        _adUsers = adUsers;
        _workstations = workstations;
        _windowsUpdates = windowsUpdates;
        _auditLog = auditLog;
        _maintenanceWindows = maintenanceWindows;
        _taskQueue = taskQueue;
        _settings = settings;
        _environmentCheck = environmentCheck;
        _services = services;
        CurrentView = new DashboardView { DataContext = _dashboard };
    }

    private void Navigate(string title, string subtitle, object view)
    {
        PageTitle = title;
        PageSubtitle = subtitle;
        CurrentView = view;
        StatusMessage = $"Wybrano moduł: {title}.";
    }

    [RelayCommand]
    private void NavigateDashboard()
    {
        // Powrót do pulpitu tylko przełącza widok. Dane są odświeżane
        // automatycznie raz podczas startu aplikacji lub na żądanie użytkownika.
        Navigate("Pulpit główny", "Bieżący stan domeny, stacji roboczych, aktualizacji i operacji administracyjnych", new DashboardView { DataContext = _dashboard });
        StatusMessage = _dashboard.StatusText;
    }

    [RelayCommand]
    private async Task NavigateAdAsync()
    {
        Navigate("Active Directory", "Inwentaryzacja komputerów domenowych – tryb tylko do odczytu", new AdComputersView { DataContext = _adComputers });
        await _adComputers.RefreshDataAsync();
        StatusMessage = _adComputers.StatusText;
    }

    [RelayCommand]
    private async Task NavigateUsersAsync()
    {
        Navigate("Użytkownicy AD", "Zarządzanie kontami, hasłami, blokadami i jednostkami organizacyjnymi Active Directory", new AdUsersView { DataContext = _adUsers });
        await _adUsers.LoadIfNeededAsync();
        StatusMessage = _adUsers.StatusText;
    }

    [RelayCommand]
    private async Task NavigateComputersAsync()
    {
        Navigate("Stacje robocze", "Zdalna inwentaryzacja przez CIM/WinRM – tryb tylko do odczytu", new WorkstationsView { DataContext = _workstations });
        await _workstations.LoadFromAdCommand.ExecuteAsync(null);
        StatusMessage = _workstations.StatusText;
    }

    [RelayCommand]
    private async Task NavigateUpdatesAsync()
    {
        Navigate("Aktualizacje", "Skanowanie oraz kontrolowana instalacja aktualizacji Windows na stacjach roboczych", new WindowsUpdatesView { DataContext = _windowsUpdates });
        if (_windowsUpdates.Computers.Count == 0)
            await _windowsUpdates.LoadFromAdCommand.ExecuteAsync(null);
        StatusMessage = _windowsUpdates.StatusText;
    }
    [RelayCommand]
    private async Task NavigateMaintenanceAsync()
    {
        Navigate("Okna serwisowe", "Planowanie terminów i zakresu prac konserwacyjnych", new MaintenanceWindowsView { DataContext = _maintenanceWindows });
        await _maintenanceWindows.LoadCommand.ExecuteAsync(null);
        StatusMessage = _maintenanceWindows.StatusText;
    }

    [RelayCommand]
    private async Task NavigateTasksAsync()
    {
        Navigate("Konsola zadań", "Centralna kolejka, postęp i historia operacji administracyjnych", new TaskQueueView { DataContext = _taskQueue });
        await _taskQueue.RefreshCommand.ExecuteAsync(null);
        StatusMessage = _taskQueue.StatusText;
    }
    [RelayCommand]
    private void OpenPowerShellConsole()
    {
        var window = _services.GetRequiredService<PowerShellConsoleWindow>();
        window.Owner = Application.Current.MainWindow;
        window.Show();
        window.Activate();
    }

    [RelayCommand] private void NavigateLogs() => Navigate("Historia i logi", "Rejestr działań administratora i wyników operacji", new AuditLogView { DataContext = _auditLog });
    [RelayCommand]
    private void NavigateSettings() => Navigate("Konfiguracja", "Ustawienia domeny i limitów zadań", new ApplicationSettingsView { DataContext = _settings });

    [RelayCommand]
    private async Task NavigateEnvironmentCheckAsync()
    {
        Navigate("Stan środowiska", "Kontrola lokalnych składników wymaganych do pracy AdminPanel", new EnvironmentCheckView { DataContext = _environmentCheck });
        await _environmentCheck.RunCommand.ExecuteAsync(null);
        StatusMessage = _environmentCheck.StatusText;
    }
}
