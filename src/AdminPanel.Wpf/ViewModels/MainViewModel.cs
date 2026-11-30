using System.Security.Principal;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AdminPanel.Views;

namespace AdminPanel.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly DashboardViewModel _dashboard;
    private readonly AdComputersViewModel _adComputers;
    private readonly AuditLogViewModel _auditLog;

    [ObservableProperty] private object currentView = null!;
    [ObservableProperty] private string pageTitle = "Pulpit główny";
    [ObservableProperty] private string pageSubtitle = "Przegląd środowiska i najważniejszych zadań administracyjnych";
    [ObservableProperty] private string statusMessage = "Aplikacja uruchomiona. Moduł Active Directory działa w trybie tylko do odczytu.";
    [ObservableProperty] private string currentIdentity = WindowsIdentity.GetCurrent().Name;
    [ObservableProperty] private string environmentLabel = "Środowisko domenowe • bieżący kontekst Windows";

    public MainViewModel(
        DashboardViewModel dashboard,
        AdComputersViewModel adComputers,
        AuditLogViewModel auditLog)
    {
        _dashboard = dashboard;
        _adComputers = adComputers;
        _auditLog = auditLog;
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
    private void NavigateDashboard() => Navigate("Pulpit główny", "Przegląd środowiska i najważniejszych zadań administracyjnych", new DashboardView { DataContext = _dashboard });

    [RelayCommand]
    private async Task NavigateAdAsync()
    {
        Navigate("Active Directory", "Inwentaryzacja komputerów domenowych – tryb tylko do odczytu", new AdComputersView { DataContext = _adComputers });
        await _adComputers.RefreshDataAsync();
        StatusMessage = _adComputers.StatusText;
    }

    [RelayCommand] private void NavigateComputers() => Navigate("Stacje robocze", "Diagnostyka i zdalne zarządzanie komputerami domenowymi", new PlaceholderView("Stacje robocze", "Moduł będzie korzystał z WinRM i CIM. Operacje będą wykonywane w kontrolowanej kolejce."));
    [RelayCommand] private void NavigateUpdates() => Navigate("Aktualizacje", "Inwentaryzacja i obsługa Windows Update na stacjach roboczych", new PlaceholderView("Aktualizacje Windows", "Najpierw przygotujemy skanowanie i raportowanie. Instalacja zostanie dodana po testach."));
    [RelayCommand] private void NavigateTasks() => Navigate("Konsola zadań", "Wykonywanie i monitorowanie zadań administracyjnych", new PlaceholderView("Konsola zadań", "Tutaj pojawi się kolejka zadań, postęp, wynik i możliwość anulowania."));
    [RelayCommand] private void NavigateLogs() => Navigate("Historia i logi", "Rejestr działań administratora i wyników operacji", new AuditLogView { DataContext = _auditLog });
    [RelayCommand] private void NavigateSettings() => Navigate("Konfiguracja", "Ustawienia połączeń, limitów i zachowania aplikacji", new PlaceholderView("Konfiguracja", "Ustawienia domeny i limitów równoległych zadań zostaną dodane w kolejnych etapach."));
}
