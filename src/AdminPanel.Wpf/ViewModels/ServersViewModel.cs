using System.ComponentModel;
using System.Windows.Data;
using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class ServersViewModel : ObservableObject
{
    private readonly ActiveDirectoryService _activeDirectory;
    private readonly ServerManagementService _serverService;
    private readonly WorkstationActionService _actionService;
    private readonly HostInventoryCacheService _cacheService;
    private readonly ApplicationSettingsService _settings;
    private readonly TaskQueueService _taskQueue;
    private readonly IDialogService _dialogs;
    private bool _hasLoaded;
    private CancellationTokenSource? _scanCancellation;

    public RangeObservableCollection<ServerTarget> Servers { get; } = [];
    public RangeObservableCollection<RemoteServiceInfo> SelectedServerServices { get; } = [];
    public RangeObservableCollection<DomainControllerHealthInfo> DomainControllers { get; } = [];
    public ICollectionView FilteredServices { get; }

    [ObservableProperty] private ServerTarget? selectedServer;
    [ObservableProperty] private RemoteServiceInfo? selectedService;
    [ObservableProperty] private ServerSmbOpenFileInfo? selectedSmbFile;
    [ObservableProperty] private bool showOnlyStoppedAutoServices = true;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Wczytaj serwery z Active Directory, a następnie uruchom kontrolę stanu.";
    [ObservableProperty] private int serverCount;
    [ObservableProperty] private int onlineCount;
    [ObservableProperty] private int stoppedAutoServicesTotal;
    [ObservableProperty] private int diskAlertCount;
    [ObservableProperty] private int expiringCertsTotal;
    [ObservableProperty] private int scanProgress;
    [ObservableProperty] private string scanProgressText = string.Empty;
    [ObservableProperty] private bool isScanProgressVisible;
    [ObservableProperty] private bool isScanRunning;

    private string _lastPreCheckServicesCsv = string.Empty;
    private string _lastPreCheckServer = string.Empty;

    public ServersViewModel(
        ActiveDirectoryService activeDirectory,
        ServerManagementService serverService,
        WorkstationActionService actionService,
        HostInventoryCacheService cacheService,
        ApplicationSettingsService settings,
        TaskQueueService taskQueue,
        IDialogService dialogs)
    {
        _activeDirectory = activeDirectory;
        _serverService = serverService;
        _actionService = actionService;
        _cacheService = cacheService;
        _settings = settings;
        _taskQueue = taskQueue;
        _dialogs = dialogs;

        FilteredServices = CollectionViewSource.GetDefaultView(SelectedServerServices);
        FilteredServices.Filter = FilterService;
    }

    public async Task LoadIfNeededAsync()
    {
        if (!_hasLoaded)
            await LoadFromAdAsync();
    }

    partial void OnShowOnlyStoppedAutoServicesChanged(bool value) => FilteredServices.Refresh();

    partial void OnSelectedServerChanged(ServerTarget? value)
    {
        if (value?.Health is { } health)
            SelectedServerServices.ReplaceAll(health.AllServices);
        else
            SelectedServerServices.Clear();
        FilteredServices.Refresh();
    }

    private bool FilterService(object item)
    {
        if (item is not RemoteServiceInfo svc) return false;
        if (!ShowOnlyStoppedAutoServices) return true;
        return svc.StartMode.Equals("Auto", StringComparison.OrdinalIgnoreCase)
            && !svc.State.Equals("Running", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private async Task LoadFromAdAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        IsScanProgressVisible = false;
        StatusText = "Pobieranie listy serwerów z Active Directory…";

        try
        {
            var snapshot = await _activeDirectory.GetComputersAsync();
            var cached = await _cacheService.LoadServersAsync();
            var ouFilter = _settings.ServerOuFilter;

            var targets = snapshot.Computers
                .Where(x => x.IsServer || (!string.IsNullOrWhiteSpace(ouFilter) && x.DistinguishedName.Contains(ouFilter, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(x => x.Name)
                .Select(computer =>
                {
                    var target = new ServerTarget
                    {
                        Name = computer.Name,
                        DnsHostName = computer.DnsHostName,
                        OperatingSystem = computer.OperatingSystem,
                        DistinguishedName = computer.DistinguishedName,
                        Enabled = computer.Enabled,
                        IsSelected = computer.Enabled
                    };

                    if (cached.TryGetValue(target.TargetHost, out var health) || cached.TryGetValue(target.Name, out health))
                        target.Health = health;

                    return target;
                });

            Servers.ReplaceAll(targets);
            UpdateSummaryCounters();
            SelectedServer = Servers.FirstOrDefault();
            _hasLoaded = true;
            StatusText = $"Wczytano {ServerCount} serwerów z domeny {snapshot.Domain} (w pamięci podręcznej online: {OnlineCount}).";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się wczytać serwerów AD: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void UpdateSummaryCounters()
    {
        ServerCount = Servers.Count;
        OnlineCount = Servers.Count(x => x.Health?.Status == "Online");
        StoppedAutoServicesTotal = Servers.Sum(x => x.StoppedAutoServicesCount);
        DiskAlertCount = Servers.Sum(x => x.LowDiskAlertsCount);
        ExpiringCertsTotal = Servers.Sum(x => x.ExpiringCertsCount);
    }

    [RelayCommand]
    private async Task ScanSelectedAsync()
    {
        if (IsBusy) return;
        var selected = Servers.Where(x => x.IsSelected && x.Enabled).Select(x => x.TargetHost).ToArray();
        if (selected.Length == 0)
        {
            StatusText = "Zaznacz co najmniej jeden aktywny serwer.";
            return;
        }

        IsBusy = true;
        IsScanRunning = true;
        _scanCancellation?.Dispose();
        _scanCancellation = new CancellationTokenSource();
        ScanProgress = 0;
        IsScanProgressVisible = true;
        ScanProgressText = $"0 / {selected.Length}";
        StatusText = $"Kontrola zdrowia {selected.Length} serwerów…";

        try
        {
            IReadOnlyList<ServerHealthSnapshot> results = [];
            long queueTaskId = 0;

            var progress = new Progress<ServerScanProgress>(update =>
            {
                ScanProgress = update.Total == 0 ? 0 : (int)Math.Round(update.Completed * 100.0 / update.Total);
                ScanProgressText = $"{update.Completed} / {update.Total} ({ScanProgress}%)";
                StatusText = $"{update.Phase}: {update.ComputerName} ({update.Completed}/{update.Total})";
                if (queueTaskId > 0)
                    _taskQueue.ReportProgress(queueTaskId, ScanProgress, StatusText);
            });

            await _taskQueue.EnqueueAndWaitAsync(
                "Kontrola serwerów",
                $"Skanowanie stanu {selected.Length} serwerów",
                string.Join(", ", selected),
                async (taskId, ct) =>
                {
                    queueTaskId = taskId;
                    using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                        ct, _scanCancellation?.Token ?? CancellationToken.None);
                    results = await _serverService.ScanServersAsync(selected, progress, linkedCancellation.Token);
                });

            var map = results.ToDictionary(x => x.ComputerName, StringComparer.OrdinalIgnoreCase);
            foreach (var srv in Servers)
            {
                if (map.TryGetValue(srv.TargetHost, out var health))
                    srv.Health = health;
            }

            if (SelectedServer is not null)
                OnSelectedServerChanged(SelectedServer);

            UpdateSummaryCounters();
            ScanProgress = 100;
            ScanProgressText = $"{selected.Length} / {selected.Length} (100%)";
            StatusText = $"Zakończono kontrolę serwerów: {OnlineCount}/{ServerCount} online, zatrzymanych usług Auto: {StoppedAutoServicesTotal}, alertów dyskowych: {DiskAlertCount}.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Skanowanie serwerów zostało anulowane. Trwające wywołanie PowerShell/WinRM przerwano.";
        }
        catch (Exception ex)
        {
            StatusText = $"Błąd kontroli serwerów: {ex.Message}";
        }
        finally
        {
            _scanCancellation?.Dispose();
            _scanCancellation = null;
            IsScanRunning = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelScan()
    {
        if (!IsScanRunning || _scanCancellation is null)
            return;

        _scanCancellation.Cancel();
        StatusText = "Wysłano żądanie anulowania skanowania serwerów…";
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var s in Servers.Where(x => x.Enabled)) s.IsSelected = true;
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var s in Servers) s.IsSelected = false;
    }

    [RelayCommand]
    private Task StartServiceAsync() => RunServiceCommandAsync("ServiceStart");

    [RelayCommand]
    private Task RestartServiceAsync() => RunServiceCommandAsync("ServiceRestart");

    private async Task RunServiceCommandAsync(string action)
    {
        if (IsBusy || SelectedServer is null || SelectedService is null) return;
        var host = SelectedServer.TargetHost;
        var svc = SelectedService;

        IsBusy = true;
        try
        {
            var res = await _actionService.ExecuteActionAsync(host, action, targetId: svc.Name);
            StatusText = $"{host}: {res.Message}";
        }
        catch (Exception ex)
        {
            StatusText = $"Błąd operacji na usłudze {svc.Name} ({host}): {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RunPreCheckAsync()
    {
        if (IsBusy || SelectedServer is null) return;
        IsBusy = true;
        var host = SelectedServer.TargetHost;
        try
        {
            _lastPreCheckServicesCsv = await _serverService.CapturePreCheckAsync(host);
            _lastPreCheckServer = host;
            var count = _lastPreCheckServicesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries).Length;
            StatusText = $"Pre-Check {host}: zapisano stan bazowy {count} uruchomionych usług automatycznych.";
        }
        catch (Exception ex)
        {
            StatusText = $"Błąd Pre-Check {host}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RunPostCheckAsync()
    {
        if (IsBusy || SelectedServer is null) return;
        var host = SelectedServer.TargetHost;
        if (!string.Equals(_lastPreCheckServer, host, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(_lastPreCheckServicesCsv))
        {
            StatusText = $"Najpierw wykonaj Pre-Check dla serwera {host}.";
            return;
        }

        IsBusy = true;
        try
        {
            var (_, msg) = await _serverService.VerifyPostCheckAsync(host, _lastPreCheckServicesCsv);
            StatusText = $"Post-Check {host}: {msg}";
        }
        catch (Exception ex)
        {
            StatusText = $"Błąd Post-Check {host}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SafeRestartServerAsync()
    {
        if (IsBusy || SelectedServer is null) return;
        var host = SelectedServer.TargetHost;
        if (!_dialogs.Confirm(
                $"Wykonać kontrolowany restart serwera {host}?\n\nNajpierw zostanie zapisany punkt bazowy usług automatycznych (Pre-Check), a następnie uruchomiony restart z opóźnieniem 60 s.",
                "Kontrolowany restart serwera",
                isWarning: true))
            return;

        IsBusy = true;
        try
        {
            _lastPreCheckServicesCsv = await _serverService.CapturePreCheckAsync(host);
            _lastPreCheckServer = host;
            var res = await _actionService.ExecuteActionAsync(host, "Restart", 60, "Kontrolowany restart serwisowy z AdminPanel");
            StatusText = $"{host}: zapisano Pre-Check i wysłano restart ({res.Message}). Po powrocie serwera kliknij „Post-Check usług”.";
        }
        catch (Exception ex)
        {
            StatusText = $"Błąd restartu serwera {host}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LaunchRdpAsync()
    {
        if (SelectedServer is null) return;
        try
        {
            await _actionService.LaunchRemoteDesktopAsync(SelectedServer.TargetHost);
            StatusText = $"Uruchomiono RDP do serwera {SelectedServer.TargetHost}.";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się uruchomić RDP: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task GpUpdateServerAsync()
    {
        if (IsBusy || SelectedServer is null) return;
        IsBusy = true;
        try
        {
            var res = await _actionService.ExecuteActionAsync(SelectedServer.TargetHost, "GpUpdate");
            StatusText = $"{SelectedServer.TargetHost}: {res.Message}";
        }
        catch (Exception ex)
        {
            StatusText = $"Błąd gpupdate na {SelectedServer.TargetHost}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CheckDomainControllersAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Sprawdzanie kondycji kontrolerów domeny, replikacji AD oraz synchronizacji czasu…";
        try
        {
            var dcs = await _serverService.GetDomainControllersHealthAsync();
            DomainControllers.ReplaceAll(dcs);
            var issues = dcs.Count(x => !string.Equals(x.ReplicationStatus, "OK", StringComparison.OrdinalIgnoreCase));
            StatusText = $"Sprawdzono {dcs.Count} kontrolerów domeny. Problemy z replikacją: {issues}.";
        }
        catch (Exception ex)
        {
            StatusText = $"Błąd kontroli kontrolerów domeny: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CloseSmbFileAsync()
    {
        if (IsBusy || SelectedServer is null || SelectedSmbFile is null) return;
        var host = SelectedServer.TargetHost;
        var file = SelectedSmbFile;
        if (!_dialogs.Confirm(
                $"Czy zamknąć otwarty uchwyt SMB?\n\nPlik: {file.Path}\nUżytkownik: {file.ClientUserName} ({file.ClientComputerName})",
                "Zamknięcie pliku SMB",
                isWarning: true))
            return;

        IsBusy = true;
        try
        {
            var res = await _actionService.ExecuteActionAsync(host, "CloseSmbOpenFile", targetId: file.FileId.ToString());
            SelectedServer.Health?.SmbOpenFiles.Remove(file);
            var current = SelectedServer;
            SelectedServer = null;
            SelectedServer = current;
            StatusText = $"{host}: {res.Message}";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się zamknąć pliku SMB: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

}
