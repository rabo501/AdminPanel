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
    private readonly MonitoringViewModel _monitoring;
    private readonly GpoViewModel _gpo;
    private readonly WindowsUpdateComplianceViewModel _updateCompliance;
    private readonly ServersViewModel _servers;
    private readonly WindowsUpdatesViewModel _windowsUpdates;
    private readonly AuditLogViewModel _auditLog;
    private readonly MaintenanceWindowsViewModel _maintenanceWindows;
    private readonly TaskQueueViewModel _taskQueue;
    private readonly ApplicationSettingsViewModel _settings;
    private readonly EnvironmentCheckViewModel _environmentCheck;
    private readonly DirectorySecurityViewModel _directorySecurity;
    private readonly LapsViewModel _laps;
    private readonly DiskCleanupViewModel _diskCleanup;
    private readonly IServiceProvider _services;

    [ObservableProperty] private object currentView = null!;
    [ObservableProperty] private string pageTitle = "Pulpit główny";
    [ObservableProperty] private string pageSubtitle = "Przegląd środowiska i najważniejszych zadań administracyjnych";
    [ObservableProperty] private string statusMessage = "Aplikacja uruchomiona.";
    [ObservableProperty] private string currentIdentity = WindowsIdentity.GetCurrent().Name;
    [ObservableProperty] private string environmentLabel = "Środowisko domenowe • bieżący kontekst Windows";

    public MainViewModel(
        DashboardViewModel dashboard,
        AdComputersViewModel adComputers,
        AdUsersViewModel adUsers,
        WorkstationsViewModel workstations,
        MonitoringViewModel monitoring,
        GpoViewModel gpo,
        WindowsUpdateComplianceViewModel updateCompliance,
        ServersViewModel servers,
        WindowsUpdatesViewModel windowsUpdates,
        AuditLogViewModel auditLog,
        MaintenanceWindowsViewModel maintenanceWindows,
        TaskQueueViewModel taskQueue,
        ApplicationSettingsViewModel settings,
        EnvironmentCheckViewModel environmentCheck,
        DirectorySecurityViewModel directorySecurity,
        LapsViewModel laps,
        DiskCleanupViewModel diskCleanup,
        IServiceProvider services)
    {
        _dashboard = dashboard;
        _adComputers = adComputers;
        _adUsers = adUsers;
        _workstations = workstations;
        _monitoring = monitoring;
        _gpo = gpo;
        _updateCompliance = updateCompliance;
        _servers = servers;
        _windowsUpdates = windowsUpdates;
        _auditLog = auditLog;
        _maintenanceWindows = maintenanceWindows;
        _taskQueue = taskQueue;
        _settings = settings;
        _environmentCheck = environmentCheck;
        _directorySecurity = directorySecurity;
        _laps = laps;
        _diskCleanup = diskCleanup;
        _services = services;
        CurrentView = new DashboardView { DataContext = _dashboard };
    }

    private void Navigate(string title, string subtitle, object view)
    {
        _laps.ClearSecret();
        PageTitle = title;
        PageSubtitle = subtitle;
        CurrentView = view;
        StatusMessage = $"Wybrano moduł: {title}.";
    }

    [RelayCommand]
    private void NavigateDashboard()
    {
        Navigate("Pulpit główny", "Bieżący stan domeny, stacji roboczych, serwerów, aktualizacji i operacji administracyjnych", new DashboardView { DataContext = _dashboard });
        StatusMessage = _dashboard.StatusText;
    }

    [RelayCommand]
    private async Task NavigateAdAsync()
    {
        Navigate("Active Directory – komputery", "Zarządzanie kontami komputerów domenowych, OU oraz odczyt kluczy BitLocker", new AdComputersView { DataContext = _adComputers });
        await _adComputers.RefreshDataAsync();
        StatusMessage = _adComputers.StatusText;
    }

    [RelayCommand]
    private async Task NavigateUsersAsync()
    {
        Navigate("Użytkownicy AD", "Zarządzanie kontami, szablonami onboardingu, offboardingiem, hasłami i grupami AD", new AdUsersView { DataContext = _adUsers });
        await _adUsers.LoadIfNeededAsync();
        StatusMessage = _adUsers.StatusText;
    }

    [RelayCommand]
    private async Task NavigateComputersAsync()
    {
        Navigate("Stacje robocze", "Inwentaryzacja CIM/WinRM, szybkie akcje wsparcia oraz zdalna diagnostyka", new WorkstationsView { DataContext = _workstations });
        await _workstations.LoadFromAdCommand.ExecuteAsync(null);
        StatusMessage = _workstations.StatusText;
    }

    [RelayCommand]
    private async Task NavigateServersAsync()
    {
        Navigate("Serwery", "Kontrola zdrowia serwerów, usług automatycznych, dysków, certyfikatów i okien restartów", new ServersView { DataContext = _servers });
        await _servers.LoadFromAdCommand.ExecuteAsync(null);
        StatusMessage = _servers.StatusText;
    }

    [RelayCommand]
    private async Task NavigateUpdatesAsync()
    {
        Navigate("Aktualizacje", "Skanowanie oraz kontrolowana instalacja aktualizacji Windows na stacjach i serwerach", new WindowsUpdatesView { DataContext = _windowsUpdates });
        if (_windowsUpdates.Computers.Count == 0)
            await _windowsUpdates.LoadFromAdCommand.ExecuteAsync(null);
        StatusMessage = _windowsUpdates.StatusText;
    }


    [RelayCommand]
    private async Task NavigateMonitoringAsync()
    {
        Navigate("Monitoring infrastruktury", "Bieżący odczyt zasobów, dysków, usług i zdarzeń stacji roboczych", new MonitoringView { DataContext = _monitoring });
        if (_monitoring.Results.Count == 0)
            await _monitoring.RefreshCommand.ExecuteAsync(null);
        StatusMessage = _monitoring.StatusText;
    }

    [RelayCommand]
    private async Task NavigateGpoAsync()
    {
        Navigate("Zasady grupy (GPO)", "Odczyt zasad domenowych i ich powiązań z jednostkami OU", new GpoView { DataContext = _gpo });
        if (_gpo.Gpos.Count == 0)
            await _gpo.RefreshCommand.ExecuteAsync(null);
        StatusMessage = _gpo.StatusText;
    }

    [RelayCommand]
    private async Task NavigateUpdateComplianceAsync()
    {
        Navigate("Zgodność Windows Update", "Raport aktualizacji oczekujących i wymaganych restartów", new WindowsUpdateComplianceView { DataContext = _updateCompliance });
        if (_updateCompliance.Computers.Count == 0)
            await _updateCompliance.RefreshCommand.ExecuteAsync(null);
        StatusMessage = _updateCompliance.StatusText;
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
        var targets = CurrentView switch
        {
            WorkstationsView => _workstations.Workstations.Where(x => x.IsSelected).Select(x => x.TargetHost).ToArray(),
            ServersView => _servers.Servers.Where(x => x.IsSelected).Select(x => x.TargetHost).ToArray(),
            _ => Array.Empty<string>()
        };

        var window = _services.GetRequiredService<PowerShellConsoleWindow>();
        if (targets.Length > 0)
            window.PrepopulateTargets(targets);
        window.Owner = Application.Current.MainWindow;
        window.Show();
        window.Activate();
    }

    [RelayCommand]
    private void NavigateLogs() => Navigate("Historia i logi", "Rejestr działań administratora, filtrowanie i eksport audytu", new AuditLogView { DataContext = _auditLog });

    [RelayCommand]
    private void NavigateSettings() => Navigate("Konfiguracja", "Ustawienia domeny, jednostek OU, progów alertowych i narzędzi", new ApplicationSettingsView { DataContext = _settings });

    [RelayCommand]
    private async Task NavigateSecurityAuditAsync()
    {
        Navigate("Audyt bezpieczeństwa AD", "Kontrola kont uprzywilejowanych, haseł, Kerberos i nieaktywnych obiektów", new DirectorySecurityView { DataContext = _directorySecurity });
        if (_directorySecurity.Findings.Count == 0)
            await _directorySecurity.RunAuditCommand.ExecuteAsync(null);
        StatusMessage = _directorySecurity.StatusText;
    }

    [RelayCommand]
    private async Task NavigateLapsAsync()
    {
        Navigate("Windows LAPS", "Stan rotacji haseł administratora lokalnego i kontrolowany odczyt", new LapsView { DataContext = _laps });
        if (_laps.Computers.Count == 0)
            await _laps.RefreshCommand.ExecuteAsync(null);
        StatusMessage = _laps.StatusText;
    }

    [RelayCommand]
    private void NavigateDiskCleanup()
    {
        Navigate("Głębokie oczyszczanie dysku", "Odzyskiwanie miejsca na dysku systemowym i kontrola pakietów sterowników", new DiskCleanupView { DataContext = _diskCleanup });
    }

    [RelayCommand]
    private async Task NavigateEnvironmentCheckAsync()
    {
        Navigate("Stan środowiska", "Kontrola lokalnych składników wymaganych do pracy AdminPanel", new EnvironmentCheckView { DataContext = _environmentCheck });
        await _environmentCheck.RunCommand.ExecuteAsync(null);
        StatusMessage = _environmentCheck.StatusText;
    }
}
