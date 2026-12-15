using System.Security.Principal;
using System.Windows;
using System.Windows.Input;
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
    private readonly InfrastructureHealthViewModel _infrastructureHealth;
    private readonly SoftwareInventoryViewModel _softwareInventory;
    private readonly EventLogViewModel _eventLogs;
    private readonly NetworkDiagnosticsViewModel _networkDiagnostics;
    private readonly GpoViewModel _gpo;
    private readonly WindowsUpdateComplianceViewModel _updateCompliance;
    private readonly ServersViewModel _servers;
    private readonly WindowsUpdatesViewModel _windowsUpdates;
    private readonly AuditLogViewModel _auditLog;
    private readonly MaintenanceWindowsViewModel _maintenanceWindows;
    private readonly TaskQueueViewModel _taskQueue;
    private readonly ApplicationSettingsViewModel _settings;

    public bool IsReadOnlyMode => _settings.IsReadOnlyModeActive;
    private readonly EnvironmentCheckViewModel _environmentCheck;
    private readonly DirectorySecurityViewModel _directorySecurity;
    private readonly LapsViewModel _laps;
    private readonly DiskCleanupViewModel _diskCleanup;
    private readonly IServiceProvider _services;

    private CancellationTokenSource? _navigationCts;

    [ObservableProperty] private object currentView = null!;
    [ObservableProperty] private string currentViewActionText = string.Empty;
    [ObservableProperty] private ICommand? currentViewActionCommand;
    [ObservableProperty] private bool hasCurrentViewAction;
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
        InfrastructureHealthViewModel infrastructureHealth,
        SoftwareInventoryViewModel softwareInventory,
        EventLogViewModel eventLogs,
        NetworkDiagnosticsViewModel networkDiagnostics,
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
        _infrastructureHealth = infrastructureHealth;
        _softwareInventory = softwareInventory;
        _eventLogs = eventLogs;
        _networkDiagnostics = networkDiagnostics;
        _gpo = gpo;
        _updateCompliance = updateCompliance;
        _servers = servers;
        _windowsUpdates = windowsUpdates;
        _auditLog = auditLog;
        _maintenanceWindows = maintenanceWindows;
        _taskQueue = taskQueue;
        _settings = settings;
        _settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ApplicationSettingsViewModel.IsReadOnlyModeActive))
                OnPropertyChanged(nameof(IsReadOnlyMode));
        };
        _environmentCheck = environmentCheck;
        _directorySecurity = directorySecurity;
        _laps = laps;
        _diskCleanup = diskCleanup;
        _services = services;
        CurrentView = _dashboard;
    }

    private CancellationToken Navigate(string title, string subtitle, object viewModel)
    {
        _navigationCts?.Cancel();
        _navigationCts?.Dispose();
        _navigationCts = new CancellationTokenSource();

        _laps.ClearSecret();
        _adComputers.ClearRecoverySecret();
        PageTitle = title;
        PageSubtitle = subtitle;
        CurrentView = viewModel;
        (CurrentViewActionText, CurrentViewActionCommand) = viewModel switch
        {
            InfrastructureHealthViewModel => ("Sprawdź kondycję domeny", _infrastructureHealth.RefreshCommand),
            SoftwareInventoryViewModel => ("Skanuj oprogramowanie", _softwareInventory.RefreshCommand),
            _ => (string.Empty, null)
        };
        HasCurrentViewAction = CurrentViewActionCommand is not null;
        StatusMessage = $"Wybrano moduł: {title}.";
        return _navigationCts.Token;
    }

    [RelayCommand]
    private void NavigateDashboard()
    {
        Navigate("Pulpit główny", "Bieżący stan domeny, stacji roboczych, serwerów, aktualizacji i operacji administracyjnych", _dashboard);
        StatusMessage = _dashboard.StatusText;
    }

    [RelayCommand]
    private async Task NavigateAdAsync()
    {
        var token = Navigate("Active Directory – komputery", "Zarządzanie kontami komputerów domenowych, OU oraz odczyt kluczy BitLocker", _adComputers);
        await _adComputers.LoadIfNeededAsync();
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _adComputers))
            StatusMessage = _adComputers.StatusText;
    }

    [RelayCommand]
    private async Task NavigateUsersAsync()
    {
        var token = Navigate("Użytkownicy AD", "Zarządzanie kontami, szablonami onboardingu, offboardingiem, hasłami i grupami AD", _adUsers);
        await _adUsers.LoadIfNeededAsync();
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _adUsers))
            StatusMessage = _adUsers.StatusText;
    }

    [RelayCommand]
    private async Task NavigateComputersAsync()
    {
        var token = Navigate("Stacje robocze", "Inwentaryzacja CIM/WinRM, szybkie akcje wsparcia oraz zdalna diagnostyka", _workstations);
        await _workstations.LoadIfNeededAsync();
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _workstations))
            StatusMessage = _workstations.StatusText;
    }

    [RelayCommand]
    private async Task NavigateServersAsync()
    {
        var token = Navigate("Serwery", "Kontrola zdrowia serwerów, usług automatycznych, dysków, certyfikatów i okien restartów", _servers);
        await _servers.LoadIfNeededAsync();
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _servers))
            StatusMessage = _servers.StatusText;
    }

    [RelayCommand]
    private async Task NavigateUpdatesAsync()
    {
        var token = Navigate("Aktualizacje", "Skanowanie oraz kontrolowana instalacja aktualizacji Windows na stacjach i serwerach", _windowsUpdates);
        if (_windowsUpdates.Computers.Count == 0)
            await _windowsUpdates.LoadFromAdCommand.ExecuteAsync(null);
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _windowsUpdates))
            StatusMessage = _windowsUpdates.StatusText;
    }

    [RelayCommand]
    private async Task NavigateMonitoringAsync()
    {
        var token = Navigate("Monitoring infrastruktury", "Bieżący odczyt zasobów, dysków, usług i zdarzeń stacji roboczych", _monitoring);
        if (_monitoring.Results.Count == 0)
            await _monitoring.RefreshCommand.ExecuteAsync(null);
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _monitoring))
            StatusMessage = _monitoring.StatusText;
    }

    [RelayCommand]
    private async Task NavigateInfrastructureHealthAsync()
    {
        var token = Navigate("Centrum kondycji infrastruktury", "Kontrola kontrolerów domeny, replikacji, synchronizacji czasu i usług krytycznych", _infrastructureHealth);
        if (_infrastructureHealth.Controllers.Count == 0)
            await _infrastructureHealth.RefreshCommand.ExecuteAsync(null);
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _infrastructureHealth))
            StatusMessage = _infrastructureHealth.StatusText;
    }

    [RelayCommand]
    private async Task NavigateSoftwareInventoryAsync()
    {
        var token = Navigate("Inwentaryzacja oprogramowania", "Zestawienie zainstalowanych programów i wersji na stacjach roboczych", _softwareInventory);
        if (_softwareInventory.Items.Count == 0)
            await _softwareInventory.RefreshCommand.ExecuteAsync(null);
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _softwareInventory))
            StatusMessage = _softwareInventory.StatusText;
    }

    [RelayCommand]
    private void NavigateEventLogs()
    {
        Navigate("Analizator zdarzeń Windows", "Zdalny odczyt dzienników System i Application, filtrowanie po czasie i poziomie", _eventLogs);
    }

    [RelayCommand]
    private void NavigateNetworkDiagnostics()
    {
        Navigate("Diagnostyka sieci", "Test DNS, ICMP, WinRM i wybranych portów TCP z komputera administratora", _networkDiagnostics);
    }

    [RelayCommand]
    private async Task NavigateGpoAsync()
    {
        var token = Navigate("Zasady grupy (GPO)", "Odczyt zasad domenowych i ich powiązań z jednostkami OU", _gpo);
        if (_gpo.Gpos.Count == 0)
            await _gpo.RefreshCommand.ExecuteAsync(null);
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _gpo))
            StatusMessage = _gpo.StatusText;
    }

    [RelayCommand]
    private async Task NavigateUpdateComplianceAsync()
    {
        var token = Navigate("Zgodność Windows Update", "Raport aktualizacji oczekujących i wymaganych restartów", _updateCompliance);
        if (_updateCompliance.Computers.Count == 0)
            await _updateCompliance.RefreshCommand.ExecuteAsync(null);
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _updateCompliance))
            StatusMessage = _updateCompliance.StatusText;
    }

    [RelayCommand]
    private async Task NavigateMaintenanceAsync()
    {
        var token = Navigate("Okna serwisowe", "Planowanie terminów i zakresu prac konserwacyjnych", _maintenanceWindows);
        await _maintenanceWindows.LoadCommand.ExecuteAsync(null);
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _maintenanceWindows))
            StatusMessage = _maintenanceWindows.StatusText;
    }

    [RelayCommand]
    private async Task NavigateTasksAsync()
    {
        var token = Navigate("Konsola zadań", "Centralna kolejka, postęp i historia operacji administracyjnych", _taskQueue);
        await _taskQueue.RefreshCommand.ExecuteAsync(null);
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _taskQueue))
            StatusMessage = _taskQueue.StatusText;
    }

    [RelayCommand]
    private void OpenPowerShellConsole()
    {
        var targets = CurrentView switch
        {
            WorkstationsViewModel => _workstations.Workstations.Where(x => x.IsSelected).Select(x => x.TargetHost).ToArray(),
            ServersViewModel => _servers.Servers.Where(x => x.IsSelected).Select(x => x.TargetHost).ToArray(),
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
    private void NavigateLogs() => Navigate("Historia i logi", "Rejestr działań administratora, filtrowanie i eksport audytu", _auditLog);

    [RelayCommand]
    private void NavigateSettings() => Navigate("Konfiguracja", "Ustawienia domeny, jednostek OU, progów alertowych i narzędzi", _settings);

    [RelayCommand]
    private async Task NavigateSecurityAuditAsync()
    {
        var token = Navigate("Audyt bezpieczeństwa AD", "Kontrola kont uprzywilejowanych, haseł, Kerberos i nieaktywnych obiektów", _directorySecurity);
        if (_directorySecurity.Findings.Count == 0)
            await _directorySecurity.RunAuditCommand.ExecuteAsync(null);
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _directorySecurity))
            StatusMessage = _directorySecurity.StatusText;
    }

    [RelayCommand]
    private async Task NavigateLapsAsync()
    {
        var token = Navigate("Windows LAPS", "Stan rotacji haseł administratora lokalnego i kontrolowany odczyt", _laps);
        if (_laps.Computers.Count == 0)
            await _laps.RefreshCommand.ExecuteAsync(null);
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _laps))
            StatusMessage = _laps.StatusText;
    }

    [RelayCommand]
    private void NavigateDiskCleanup()
    {
        Navigate("Głębokie oczyszczanie dysku", "Odzyskiwanie miejsca na dysku systemowym i kontrola pakietów sterowników", _diskCleanup);
    }

    [RelayCommand]
    private async Task NavigateEnvironmentCheckAsync()
    {
        var token = Navigate("Stan środowiska", "Kontrola lokalnych składników wymaganych do pracy AdminPanel", _environmentCheck);
        await _environmentCheck.RunCommand.ExecuteAsync(null);
        if (!token.IsCancellationRequested && ReferenceEquals(CurrentView, _environmentCheck))
            StatusMessage = _environmentCheck.StatusText;
    }
}
