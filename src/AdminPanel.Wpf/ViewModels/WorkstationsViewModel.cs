using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class WorkstationsViewModel : ObservableObject
{
    private readonly ActiveDirectoryService _activeDirectory;
    private readonly WorkstationInventoryService _inventoryService;
    private readonly WorkstationActionService _actionService;
    private readonly HostInventoryCacheService _cacheService;
    private readonly TaskQueueService _taskQueue;

    private readonly List<WorkstationTarget> _allTargets = [];

    public ObservableCollection<WorkstationTarget> Workstations { get; } = [];
    public ICollectionView FilteredWorkstations { get; }

    public ObservableCollection<RemoteProcessInfo> DiagnosticsProcesses { get; } = [];
    public ObservableCollection<RemoteServiceInfo> DiagnosticsServices { get; } = [];
    public ObservableCollection<RemoteEventLogEntry> DiagnosticsEvents { get; } = [];
    public ObservableCollection<RemoteSoftwareInfo> DiagnosticsSoftware { get; } = [];
    public ObservableCollection<RemoteShareInfo> DiagnosticsShares { get; } = [];
    public ObservableCollection<RemotePortCheck> DiagnosticsPorts { get; } = [];

    [ObservableProperty] private WorkstationTarget? selectedWorkstation;
    [ObservableProperty] private RemoteProcessInfo? selectedProcess;
    [ObservableProperty] private RemoteServiceInfo? selectedService;

    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool includeServers;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Wczytaj komputery z Active Directory, a następnie zaznacz stacje do inwentaryzacji lub szybkich akcji.";
    [ObservableProperty] private string diagnosticsStatusText = "Wybierz stację i kliknij „Pobierz diagnostykę”, aby zobaczyć procesy, usługi, zdarzenia i oprogramowanie.";
    [ObservableProperty] private int workstationCount;
    [ObservableProperty] private int onlineCount;
    [ObservableProperty] private int unavailableCount;
    [ObservableProperty] private int scanProgress;
    [ObservableProperty] private string scanProgressText = string.Empty;
    [ObservableProperty] private bool isScanProgressVisible;
    [ObservableProperty] private string remoteMessageText = "Uwaga: za 10 minut planowane prace serwisowe. Prosimy zapisać otwarte dokumenty.";
    [ObservableProperty] private string packageInstallPath = string.Empty;
    [ObservableProperty] private string packageInstallArgs = string.Empty;
    [ObservableProperty] private int oldProfileDays = 90;
    [ObservableProperty] private string gpResultOutputText = "Wybierz stację i kliknij „Pobierz gpresult”, aby odczytać zastosowane zasady GPO.";

    public WorkstationsViewModel(
        ActiveDirectoryService activeDirectory,
        WorkstationInventoryService inventoryService,
        WorkstationActionService actionService,
        HostInventoryCacheService cacheService,
        TaskQueueService taskQueue)
    {
        _activeDirectory = activeDirectory;
        _inventoryService = inventoryService;
        _actionService = actionService;
        _cacheService = cacheService;
        _taskQueue = taskQueue;

        FilteredWorkstations = CollectionViewSource.GetDefaultView(Workstations);
        FilteredWorkstations.Filter = FilterWorkstation;
    }

    partial void OnSearchTextChanged(string value) => FilteredWorkstations.Refresh();

    partial void OnIncludeServersChanged(bool value) => RebuildVisibleWorkstations();

    partial void OnSelectedWorkstationChanged(WorkstationTarget? value)
    {
        DiagnosticsProcesses.Clear();
        DiagnosticsServices.Clear();
        DiagnosticsEvents.Clear();
        DiagnosticsSoftware.Clear();
        DiagnosticsShares.Clear();
        DiagnosticsPorts.Clear();
        GpResultOutputText = value is null ? "Wybierz stację z listy." : $"Wybierz „Pobierz gpresult”, aby odczytać wynik GPO dla {value.Name}.";
        DiagnosticsStatusText = value is null
            ? "Wybierz stację z listy."
            : $"Wybrano: {value.Name} ({value.TargetHost}). Kliknij „Pobierz diagnostykę”, aby odpytać procesy, usługi i dziennik zdarzeń.";
    }

    private bool FilterWorkstation(object item)
    {
        if (item is not WorkstationTarget target) return false;
        if (string.IsNullOrWhiteSpace(SearchText)) return true;

        var term = SearchText.Trim();
        return target.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || target.DnsHostName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || target.OperatingSystem.Contains(term, StringComparison.OrdinalIgnoreCase)
            || (target.Inventory?.CurrentUser.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
            || (target.Inventory?.IpAddresses.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private void RebuildVisibleWorkstations()
    {
        var previousName = SelectedWorkstation?.Name;
        Workstations.Clear();
        foreach (var item in _allTargets.Where(x => IncludeServers || !x.IsServer))
            Workstations.Add(item);

        WorkstationCount = Workstations.Count;
        OnlineCount = Workstations.Count(x => x.Inventory?.Status == "Online");
        UnavailableCount = Workstations.Count(x => x.Inventory is not null && x.Inventory.Status != "Online");
        FilteredWorkstations.Refresh();

        SelectedWorkstation = string.IsNullOrWhiteSpace(previousName)
            ? Workstations.FirstOrDefault()
            : Workstations.FirstOrDefault(x => x.Name.Equals(previousName, StringComparison.OrdinalIgnoreCase))
              ?? Workstations.FirstOrDefault();
    }

    [RelayCommand]
    private async Task LoadFromAdAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        IsScanProgressVisible = false;
        StatusText = "Pobieranie listy komputerów z Active Directory oraz wczytywanie pamięci podręcznej…";

        try
        {
            var snapshot = await _activeDirectory.GetComputersAsync();
            var cached = await _cacheService.LoadWorkstationsAsync();

            _allTargets.Clear();
            foreach (var computer in snapshot.Computers.OrderBy(x => x.Name))
            {
                var target = new WorkstationTarget
                {
                    Name = computer.Name,
                    DnsHostName = computer.DnsHostName,
                    OperatingSystem = computer.OperatingSystem,
                    DistinguishedName = computer.DistinguishedName,
                    Enabled = computer.Enabled
                };

                var key = target.TargetHost;
                if (cached.TryGetValue(key, out var inv) || cached.TryGetValue(target.Name, out inv))
                    target.Inventory = inv;

                _allTargets.Add(target);
            }

            RebuildVisibleWorkstations();
            StatusText = $"Wczytano {WorkstationCount} stacji z domeny {snapshot.Domain} (w pamięci podręcznej: {OnlineCount} online).";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się wczytać listy AD: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ScanSelectedAsync()
    {
        if (IsBusy) return;
        var selected = Workstations.Where(x => x.IsSelected && x.Enabled)
            .Select(x => x.TargetHost)
            .ToArray();

        if (selected.Length == 0)
        {
            StatusText = "Zaznacz co najmniej jedno aktywne konto komputera.";
            return;
        }

        IsBusy = true;
        ScanProgress = 0;
        IsScanProgressVisible = true;
        ScanProgressText = $"0 / {selected.Length}";
        StatusText = $"Rozpoczynanie inwentaryzacji {selected.Length} stacji…";

        try
        {
            IReadOnlyList<WorkstationInventory> results = [];
            long queueTaskId = 0;

            var progress = new Progress<WorkstationScanProgress>(update =>
            {
                ScanProgress = update.Total == 0 ? 0 : (int)Math.Round(update.Completed * 100.0 / update.Total);
                ScanProgressText = $"{update.Completed} / {update.Total} ({ScanProgress}%)";
                StatusText = update.Phase == "Skanowanie"
                    ? $"Skanowanie: {update.ComputerName} — aktywne zadania: {update.ActiveCount}/{update.MaxConcurrency}. Zakończono {update.Completed} z {update.Total}."
                    : $"Zakończono: {update.ComputerName}. Postęp {update.Completed} z {update.Total}.";

                if (queueTaskId > 0)
                    _ = _taskQueue.UpdateProgressAsync(queueTaskId,
                        update.Total == 0 ? 0 : (int)Math.Round(update.Completed * 100.0 / update.Total),
                        $"{update.ComputerName}: {update.Phase}; wykonano {update.Completed}/{update.Total}.");
            });

            await _taskQueue.EnqueueAndWaitAsync(
                "Inwentaryzacja stacji",
                $"Inwentaryzacja {selected.Length} stacji",
                string.Join(", ", selected),
                async (taskId, cancellationToken) =>
                {
                    queueTaskId = taskId;
                    results = await _inventoryService.ScanAsync(selected, progress, cancellationToken);
                });

            var byName = results.ToDictionary(x => x.ComputerName, StringComparer.OrdinalIgnoreCase);
            foreach (var workstation in Workstations)
            {
                if (byName.TryGetValue(workstation.TargetHost, out var inventory))
                    workstation.Inventory = inventory;
            }

            OnlineCount = Workstations.Count(x => x.Inventory?.Status == "Online");
            UnavailableCount = Workstations.Count(x => x.Inventory is not null && x.Inventory.Status != "Online");
            ScanProgress = 100;
            ScanProgressText = $"{selected.Length} / {selected.Length} (100%)";
            StatusText = $"Zakończono skanowanie: {results.Count(x => x.Status == "Online")} dostępnych, {results.Count(x => x.Status != "Online")} niedostępnych lub z błędem.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Inwentaryzacja została anulowana przed rozpoczęciem.";
        }
        catch (Exception ex)
        {
            StatusText = $"Inwentaryzacja nie powiodła się: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var workstation in FilteredWorkstations.Cast<WorkstationTarget>().Where(x => x.Enabled))
            workstation.IsSelected = true;
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var workstation in Workstations)
            workstation.IsSelected = false;
    }

    private string[] ResolveActionHosts()
    {
        var checkedHosts = Workstations.Where(x => x.IsSelected && x.Enabled).Select(x => x.TargetHost).ToArray();
        if (checkedHosts.Length > 0) return checkedHosts;
        return SelectedWorkstation is not null ? [SelectedWorkstation.TargetHost] : [];
    }

    [RelayCommand]
    private Task RestartSelectedAsync() => RunQuickActionOnTargetsAsync("Restart", "Czy zrestartować wybrane stacje (opóźnienie 60s)?", true, 60);

    [RelayCommand]
    private Task ShutdownSelectedAsync() => RunQuickActionOnTargetsAsync("Shutdown", "Czy wyłączyć wybrane stacje (opóźnienie 60s)?", true, 60);

    [RelayCommand]
    private Task GpUpdateSelectedAsync() => RunQuickActionOnTargetsAsync("GpUpdate", "Czy wymusić gpupdate /force na wybranych stacjach?", false);

    [RelayCommand]
    private Task ClearCacheSelectedAsync() => RunQuickActionOnTargetsAsync("ClearTempCache", "Czy wyczyścić Windows\\Temp oraz cache Windows Update na wybranych stacjach?", true);

    [RelayCommand]
    private Task LogoffSelectedAsync() => RunQuickActionOnTargetsAsync("LogoffSession", "Czy wylogować aktywne sesje użytkowników na wybranych stacjach?", true);

    [RelayCommand]
    private Task TestConnectivitySelectedAsync() => RunQuickActionOnTargetsAsync("TestConnectivity", string.Empty, false);

    private async Task RunQuickActionOnTargetsAsync(string action, string confirmMessage, bool requireConfirm, int delaySeconds = 60, string reason = "", string targetId = "")
    {
        if (IsBusy) return;
        var hosts = ResolveActionHosts();
        if (hosts.Length == 0)
        {
            StatusText = "Wybierz lub zaznacz co najmniej jedną stację roboczą.";
            return;
        }

        if (requireConfirm)
        {
            var answer = MessageBox.Show(
                $"{confirmMessage}\n\nDocelowe stacje ({hosts.Length}): {string.Join(", ", hosts.Take(10))}{(hosts.Length > 10 ? "…" : string.Empty)}",
                "Potwierdzenie zdalnej akcji",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
        }

        IsBusy = true;
        try
        {
            var ok = 0;
            var fail = 0;
            var lastMessage = string.Empty;

            await _taskQueue.EnqueueAndWaitAsync(
                $"Akcja stacji: {action}",
                $"{action} ({hosts.Length} stacji)",
                string.Join(", ", hosts),
                async (taskId, ct) =>
                {
                    for (var i = 0; i < hosts.Length; i++)
                    {
                        var host = hosts[i];
                        await _taskQueue.UpdateProgressAsync(taskId, (int)Math.Round((i + 0.2) * 100.0 / hosts.Length), $"Wykonywanie {action} na {host}…");
                        try
                        {
                            var res = await _actionService.ExecuteActionAsync(host, action, delaySeconds, reason, targetId, cancellationToken: ct);
                            ok++;
                            lastMessage = $"{host}: {res.Message}";
                        }
                        catch (Exception ex)
                        {
                            fail++;
                            lastMessage = $"{host}: BŁĄD — {ex.Message}";
                        }
                    }
                    await _taskQueue.UpdateProgressAsync(taskId, 100, $"Zakończono: OK {ok}, błędy {fail}.");
                });

            StatusText = hosts.Length == 1
                ? lastMessage
                : $"Akcja {action} zakończona. Sukces: {ok}, błędy: {fail}. Ostatni wynik: {lastMessage}";
        }
        catch (Exception ex)
        {
            StatusText = $"Błąd wykonywania akcji {action}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LaunchRdpAsync()
    {
        if (SelectedWorkstation is null)
        {
            StatusText = "Wybierz stację do połączenia RDP.";
            return;
        }
        try
        {
            await _actionService.LaunchRemoteDesktopAsync(SelectedWorkstation.TargetHost);
            StatusText = $"Uruchomiono sesję RDP do {SelectedWorkstation.TargetHost}.";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się uruchomić RDP: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SendWakeOnLanAsync()
    {
        if (SelectedWorkstation is null)
        {
            StatusText = "Wybierz stację, aby wysłać pakiet Wake-on-LAN.";
            return;
        }
        try
        {
            var msg = await _actionService.SendWakeOnLanAsync(
                SelectedWorkstation.TargetHost,
                SelectedWorkstation.Inventory?.MacAddresses);
            StatusText = $"{SelectedWorkstation.Name}: {msg}";
        }
        catch (Exception ex)
        {
            StatusText = $"Wake-on-LAN nie powiodło się: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task LoadDiagnosticsAsync()
    {
        if (IsBusy || SelectedWorkstation is null) return;
        IsBusy = true;
        var host = SelectedWorkstation.TargetHost;
        DiagnosticsStatusText = $"Pobieranie procesów, usług, dziennika zdarzeń i aplikacji z {host}…";

        try
        {
            var diag = await _actionService.GetDiagnosticsAsync(host);
            DiagnosticsProcesses.Clear();
            foreach (var p in diag.Processes) DiagnosticsProcesses.Add(p);

            DiagnosticsServices.Clear();
            foreach (var s in diag.Services) DiagnosticsServices.Add(s);

            DiagnosticsEvents.Clear();
            foreach (var ev in diag.Events) DiagnosticsEvents.Add(ev);

            DiagnosticsSoftware.Clear();
            foreach (var sw in diag.InstalledSoftware) DiagnosticsSoftware.Add(sw);

            DiagnosticsShares.Clear();
            foreach (var sh in diag.Shares) DiagnosticsShares.Add(sh);

            DiagnosticsPorts.Clear();
            foreach (var pt in diag.ConnectivityChecks) DiagnosticsPorts.Add(pt);

            DiagnosticsStatusText = diag.Success
                ? $"Diagnostyka {host}: procesy {diag.Processes.Count}, usługi {diag.Services.Count}, zdarzenia (48h) {diag.Events.Count}, programy {diag.InstalledSoftware.Count}."
                : $"Błąd diagnostyki {host}: {diag.ErrorMessage}";
            StatusText = DiagnosticsStatusText;
        }
        catch (Exception ex)
        {
            DiagnosticsStatusText = $"Nie udało się pobrać diagnostyki {host}: {ex.Message}";
            StatusText = DiagnosticsStatusText;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task KillSelectedProcessAsync()
    {
        if (IsBusy || SelectedWorkstation is null || SelectedProcess is null) return;
        var proc = SelectedProcess;
        var host = SelectedWorkstation.TargetHost;

        var confirm = MessageBox.Show(
            $"Czy zakończyć proces {proc.Name} (PID {proc.ProcessId}) na stacji {host}?",
            "Zakończ proces",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;

        IsBusy = true;
        try
        {
            var res = await _actionService.ExecuteActionAsync(host, "KillProcess", targetId: proc.ProcessId.ToString());
            DiagnosticsStatusText = res.Message;
            DiagnosticsProcesses.Remove(proc);
        }
        catch (Exception ex)
        {
            DiagnosticsStatusText = $"Błąd zakończenia procesu: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task StartSelectedServiceAsync() => RunServiceActionAsync("ServiceStart");

    [RelayCommand]
    private Task StopSelectedServiceAsync() => RunServiceActionAsync("ServiceStop");

    [RelayCommand]
    private Task RestartSelectedServiceAsync() => RunServiceActionAsync("ServiceRestart");

    private async Task RunServiceActionAsync(string action)
    {
        if (IsBusy || SelectedWorkstation is null || SelectedService is null) return;
        var svc = SelectedService;
        var host = SelectedWorkstation.TargetHost;

        var confirmation = MessageBox.Show(
            $"Czy wykonać operację {action} na usłudze {svc.DisplayName} ({svc.Name}) komputera {host}?",
            "Potwierdzenie operacji na usłudze",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (confirmation != MessageBoxResult.Yes) return;

        IsBusy = true;
        try
        {
            var res = await _actionService.ExecuteActionAsync(host, action, targetId: svc.Name);
            DiagnosticsStatusText = res.Message;
            StatusText = $"{host}: {res.Message}";
        }
        catch (Exception ex)
        {
            DiagnosticsStatusText = $"Błąd operacji na usłudze {svc.Name}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LaunchMsraAsync()
    {
        if (SelectedWorkstation is null)
        {
            StatusText = "Wybierz stację do uruchomienia Pomocy zdalnej (MSRA).";
            return;
        }
        var host = SelectedWorkstation.TargetHost;
        var confirmation = MessageBox.Show(
            $"Uruchomić ofertę Pomocy zdalnej do komputera {host}? Na stacji docelowej użytkownik może zostać poproszony o zaakceptowanie połączenia.",
            "Uruchomienie Pomocy zdalnej",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);
        if (confirmation != MessageBoxResult.Yes) return;
        try
        {
            await _actionService.LaunchRemoteAssistanceAsync(host);
            StatusText = $"Uruchomiono Pomoc zdalną (msra /offerra) do {host}.";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się uruchomić Pomocy zdalnej: {ex.Message}";
        }
    }

    [RelayCommand]
    private Task SendMessageSelectedAsync()
    {
        if (string.IsNullOrWhiteSpace(RemoteMessageText))
        {
            StatusText = "Wpisz treść komunikatu dla użytkownika przed wysłaniem.";
            return Task.CompletedTask;
        }
        return RunQuickActionOnTargetsAsync(
            "SendMessage",
            $"Czy wysłać następujący komunikat do zalogowanych użytkowników?\n\n„{RemoteMessageText.Trim()}”",
            true,
            60,
            RemoteMessageText.Trim());
    }

    [RelayCommand]
    private Task RestartSpoolerSelectedAsync() => RunQuickActionOnTargetsAsync(
        "RestartPrintSpooler",
        "Czy zrestartować usługę bufora wydruku (Spooler) i wyczyścić kolejkę wydruku na wybranych stacjach?",
        true);

    [RelayCommand]
    private Task FlushDnsSelectedAsync() => RunQuickActionOnTargetsAsync("FlushDns", string.Empty, false);

    [RelayCommand]
    private Task InstallPackageSelectedAsync()
    {
        if (string.IsNullOrWhiteSpace(PackageInstallPath))
        {
            StatusText = "Podaj ścieżkę UNC instalatora (.msi / .exe) lub identyfikator np. winget:7zip.7zip.";
            return Task.CompletedTask;
        }
        var pkg = PackageInstallPath.Trim();
        var args = PackageInstallArgs.Trim();
        return RunQuickActionOnTargetsAsync(
            "InstallPackage",
            $"Czy uruchomić cichą instalację paczki na wybranych stacjach?\n\nPakiet: {pkg}\nParametry: {(string.IsNullOrWhiteSpace(args) ? "(domyślne)" : args)}",
            true,
            60,
            args,
            pkg);
    }

    [RelayCommand]
    private Task CleanOldProfilesSelectedAsync()
    {
        var days = Math.Clamp(OldProfileDays, 7, 3650);
        return RunQuickActionOnTargetsAsync(
            "CleanOldUserProfiles",
            $"Czy usunąć nieaktywne, niezalogowane profile użytkowników starsze niż {days} dni na wybranych stacjach?",
            true,
            days);
    }

    [RelayCommand]
    private async Task LoadGpResultAsync()
    {
        if (IsBusy || SelectedWorkstation is null) return;
        IsBusy = true;
        var host = SelectedWorkstation.TargetHost;
        DiagnosticsStatusText = $"Odczytywanie wyniku gpresult /r z {host}…";
        try
        {
            var res = await _actionService.ExecuteActionAsync(host, "GetGpResult");
            GpResultOutputText = string.IsNullOrWhiteSpace(res.Message) ? "(brak danych z gpresult)" : res.Message;
            DiagnosticsStatusText = $"Odczytano wynik GPO (gpresult /r) ze stacji {host}.";
            StatusText = DiagnosticsStatusText;
        }
        catch (Exception ex)
        {
            GpResultOutputText = $"Błąd odczytu gpresult: {ex.Message}";
            DiagnosticsStatusText = GpResultOutputText;
        }
        finally
        {
            IsBusy = false;
        }
    }

}
