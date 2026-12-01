using System.Windows;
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
                    services.AddSingleton<PowerShellRunner>();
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

            var environmentCheck = _host.Services.GetRequiredService<EnvironmentCheckViewModel>();
            await environmentCheck.RunAsync();
            if (environmentCheck.ProblemCount > 0)
            {
                MessageBox.Show(
                    $"Wykryto {environmentCheck.ProblemCount} brakujących lub wymagających uwagi składników środowiska.\n\n" +
                    "AdminPanel uruchomi się, ale część funkcji może być niedostępna. Szczegóły znajdziesz w module „Stan środowiska”.",
                    "Kontrola wymaga uwagi",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            var taskQueue = _host.Services.GetRequiredService<TaskQueueService>();
            await taskQueue.StartAsync();

            _host.Services.GetRequiredService<MaintenanceScheduleService>().Start();

            var audit = _host.Services.GetRequiredService<AuditLogService>();
            await audit.WriteAsync(
                "Uruchomienie aplikacji",
                Environment.MachineName,
                "Sukces",
                $"Baza danych: {database.DatabasePath}");

            await _host.Services.GetRequiredService<AuditLogViewModel>().LoadAsync();

            var dashboard = _host.Services.GetRequiredService<DashboardViewModel>();
            await dashboard.LoadCachedAsync();

            var window = _host.Services.GetRequiredService<MainWindow>();
            window.Show();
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
}
