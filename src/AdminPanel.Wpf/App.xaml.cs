using System.IO;
using System.Windows;
using System.Windows.Threading;
using AdminPanel.Services;
using AdminPanel.ViewModels;
using AdminPanel.Views;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AdminPanel;

public partial class App : Application
{
    private IHost? _host;

    private async void Application_Startup(object sender, StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            _host = Host.CreateDefaultBuilder()
                .ConfigureAppConfiguration((_, configuration) =>
                {
                    configuration.SetBasePath(AppContext.BaseDirectory);
                    configuration.AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);
                })
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddDebug();
                })
                .ConfigureServices((context, services) =>
                {
                    services.AddSingleton<IDialogService, WpfDialogService>();
                    services.AddSingleton<PowerShellRunner>();
                    services.AddSingleton<DiskCleanupService>();
                    services.AddSingleton<DiskCleanupViewModel>();
                    services.AddSingleton<ApplicationSettingsService>();
                    services.AddSingleton<EnvironmentCheckService>();
                    services.AddSingleton<ApplicationSettingsViewModel>();
                    services.AddSingleton<EnvironmentCheckViewModel>();
                    services.AddSingleton<DatabaseInitializer>();
                    services.AddSingleton<AuditLogService>();
                    services.AddSingleton<HostInventoryCacheService>();
                    services.AddSingleton<PowerShellSnippetService>();
                    services.AddSingleton<UserTemplateService>();
                    services.AddSingleton<ActiveDirectoryService>();
                    services.AddSingleton<DirectorySecurityService>();
                    services.AddSingleton<ActiveDirectoryUserService>();
                    services.AddSingleton<WorkstationInventoryService>();
                    services.AddSingleton<WorkstationMonitoringService>();
                    services.AddSingleton<MonitoringHistoryService>();
                    services.AddSingleton<SoftwareInventoryService>();
                    services.AddSingleton<WindowsEventLogService>();
                    services.AddSingleton<NetworkDiagnosticsService>();
                    services.AddSingleton<GpoInventoryService>();
                    services.AddSingleton<WorkstationActionService>();
                    services.AddSingleton<ServerManagementService>();
                    services.AddSingleton<WindowsUpdateService>();
                    services.AddSingleton<TaskQueueService>();
                    services.AddSingleton<MaintenanceScheduleService>();
                    services.AddSingleton<DashboardCacheService>();
                    services.AddSingleton<DashboardService>();
                    services.AddSingleton<MaintenanceWindowService>();
                    services.AddSingleton<MaintenanceWindowsViewModel>();
                    services.AddSingleton<TaskQueueViewModel>();
                    services.AddSingleton<MainViewModel>();
                    services.AddSingleton<DashboardViewModel>();
                    services.AddSingleton<AdComputersViewModel>();
                    services.AddSingleton<DirectorySecurityViewModel>();
                    services.AddSingleton<LapsViewModel>();
                    services.AddSingleton<AdUsersViewModel>();
                    services.AddSingleton<WorkstationsViewModel>();
                    services.AddSingleton<MonitoringViewModel>();
                    services.AddSingleton<InfrastructureHealthViewModel>();
                    services.AddSingleton<SoftwareInventoryViewModel>();
                    services.AddSingleton<EventLogViewModel>();
                    services.AddSingleton<NetworkDiagnosticsViewModel>();
                    services.AddSingleton<GpoViewModel>();
                    services.AddSingleton<WindowsUpdateComplianceViewModel>();
                    services.AddSingleton<ServersViewModel>();
                    services.AddSingleton<WindowsUpdatesViewModel>();
                    services.AddSingleton<AuditLogViewModel>();
                    services.AddSingleton<MainWindow>();
                    services.AddTransient<PowerShellConsoleWindow>();
                })
                .Build();

            await _host.StartAsync();

            var database = _host.Services.GetRequiredService<DatabaseInitializer>();
            await database.InitializeAsync();

            var applicationSettings = _host.Services.GetRequiredService<ApplicationSettingsService>();
            await applicationSettings.LoadAsync();

            var taskQueue = _host.Services.GetRequiredService<TaskQueueService>();
            await taskQueue.StartAsync();

            _host.Services.GetRequiredService<MaintenanceScheduleService>().Start();

            // Pokazujemy główne okno bez oczekiwania na kontrolę domeny/WinRM,
            // historię audytu i odczyt snapshotu pulpitu.
            var window = _host.Services.GetRequiredService<MainWindow>();
            window.Show();

            _ = CompleteStartupAsync(database, window);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Nie udało się uruchomić AdminPanel.\n\n{ex.Message}",
                "Błąd uruchamiania",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private async Task CompleteStartupAsync(DatabaseInitializer database, MainWindow window)
    {
        try
        {
            var audit = _host!.Services.GetRequiredService<AuditLogService>();
            await audit.WriteAsync(
                "Uruchomienie aplikacji",
                Environment.MachineName,
                "Sukces",
                $"Baza danych: {database.DatabasePath}");

            var environmentCheck = _host.Services.GetRequiredService<EnvironmentCheckViewModel>();
            var auditHistory = _host.Services.GetRequiredService<AuditLogViewModel>();
            var dashboard = _host.Services.GetRequiredService<DashboardViewModel>();

            await Task.WhenAll(
                environmentCheck.RunAsync(),
                auditHistory.LoadAsync(),
                dashboard.LoadCachedAsync());

            if (environmentCheck.ProblemCount > 0 && window.IsVisible)
            {
                MessageBox.Show(
                    $"Wykryto {environmentCheck.ProblemCount} brakujących lub wymagających uwagi składników środowiska.\n\n" +
                    "AdminPanel uruchomił się, ale część funkcji może być niedostępna. Szczegóły znajdziesz w module „Stan środowiska”.",
                    "Kontrola wymaga uwagi",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            WriteCrashLog("StartupBackground", ex);
        }
    }

    private async void Application_Exit(object sender, ExitEventArgs e)
    {
        if (_host is not null)
        {
            try
            {
                await _host.Services.GetRequiredService<MaintenanceScheduleService>().StopAsync();
                await _host.Services.GetRequiredService<TaskQueueService>().StopAsync();
                await _host.StopAsync();
            }
            finally
            {
                _host.Dispose();
            }
        }
    }

    private static void WriteCrashLog(string source, Exception exception)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AdminPanel");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "crash.log");
            var entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {exception}{Environment.NewLine}{new string('-', 60)}{Environment.NewLine}";
            File.AppendAllText(logPath, entry);
        }
        catch { }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog("Dispatcher", e.Exception);
        MessageBox.Show(
            $"Wystąpił nieoczekiwany błąd interfejsu:\n\n{e.Exception.Message}\n\nSzczegóły zapisano w %LOCALAPPDATA%\\AdminPanel\\crash.log.",
            "Błąd aplikacji AdminPanel",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog("UnobservedTask", e.Exception);
        e.SetObserved();
    }
}
