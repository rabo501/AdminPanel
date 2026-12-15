using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class WindowsUpdatesViewModel : ObservableObject
{
    private readonly ActiveDirectoryService _activeDirectory;
    private readonly WindowsUpdateService _updateService;
    private readonly TaskQueueService _taskQueue;
    private readonly ServerManagementService _serverService;
    private readonly WorkstationActionService _actionService;
    private readonly IDialogService _dialogs;
    private CancellationTokenSource? _installQueueCancellation;
    private CancellationTokenSource? _scanCancellation;

    public RangeObservableCollection<WindowsUpdateTarget> Computers { get; } = [];
    public RangeObservableCollection<WindowsUpdateInfo> Updates { get; } = [];

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Wczytaj komputery z Active Directory i zaznacz stacje do sprawdzenia.";
    [ObservableProperty] private int computerCount;
    [ObservableProperty] private int scannedComputerCount;
    [ObservableProperty] private int computersWithUpdates;
    [ObservableProperty] private int unavailableCount;
    [ObservableProperty] private int updatesFound;
    [ObservableProperty] private int scanProgress;
    [ObservableProperty] private string scanProgressText = "Oczekiwanie na skanowanie";
    [ObservableProperty] private string installResultText = string.Empty;
    [ObservableProperty] private bool isInstallQueueRunning;
    [ObservableProperty] private bool isScanRunning;
    [ObservableProperty] private bool runPrePostServiceCheck;
    [ObservableProperty] private bool restartServersAfterInstall;

    public WindowsUpdatesViewModel(
        ActiveDirectoryService activeDirectory,
        WindowsUpdateService updateService,
        TaskQueueService taskQueue,
        ServerManagementService serverService,
        WorkstationActionService actionService,
        IDialogService dialogs)
    {
        _activeDirectory = activeDirectory;
        _updateService = updateService;
        _taskQueue = taskQueue;
        _serverService = serverService;
        _actionService = actionService;
        _dialogs = dialogs;
    }

    [RelayCommand]
    private async Task LoadFromAdAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Pobieranie listy komputerów z Active Directory…";

        try
        {
            var snapshot = await _activeDirectory.GetComputersAsync();
            Computers.ReplaceAll(snapshot.Computers
                .OrderBy(x => x.Name)
                .Select(computer => new WindowsUpdateTarget
                {
                    Name = computer.Name,
                    DnsHostName = computer.DnsHostName,
                    OperatingSystem = computer.OperatingSystem,
                    Enabled = computer.Enabled
                }));

            ComputerCount = Computers.Count;
            ScannedComputerCount = 0;
            ComputersWithUpdates = 0;
            UnavailableCount = 0;
            UpdatesFound = 0;
            Updates.Clear();
            ScanProgress = 0;
            ScanProgressText = "Lista komputerów wczytana";
            StatusText = $"Wczytano {ComputerCount} komputerów z domeny {snapshot.Domain}. Zaznacz stacje do sprawdzenia.";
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

        var selected = Computers
            .Where(x => x.IsSelected && x.Enabled)
            .ToArray();

        if (selected.Length == 0)
        {
            StatusText = "Zaznacz co najmniej jedno aktywne konto komputera.";
            return;
        }

        IsBusy = true;
        IsScanRunning = true;
        _scanCancellation?.Dispose();
        _scanCancellation = new CancellationTokenSource();
        ScannedComputerCount = 0;
        ComputersWithUpdates = 0;
        UnavailableCount = 0;
        UpdatesFound = 0;
        ScanProgress = 0;
        Updates.Clear();

        foreach (var computer in selected)
        {
            computer.ScanStatus = "Oczekuje";
            computer.UpdateCount = 0;
            computer.ErrorMessage = string.Empty;
        }

        ScanProgressText = $"0 / {selected.Length}";
        StatusText = $"Rozpoczynanie sprawdzania Windows Update na {selected.Length} stacjach…";

        try
        {
            IReadOnlyList<WindowsUpdateScanResult> results = [];
            long queueTaskId = 0;
            var progress = new Progress<WindowsUpdateScanProgress>(update =>
            {
                ScanProgress = update.Total == 0
                    ? 0
                    : (int)Math.Round(update.Completed * 100.0 / update.Total);
                ScanProgressText = $"{update.Completed} / {update.Total} ({ScanProgress}%)";

                if (update.Result is not null)
                {
                    var target = selected.FirstOrDefault(x =>
                        string.Equals(x.DnsHostName, update.Result.ComputerName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(x.Name, update.Result.ComputerName, StringComparison.OrdinalIgnoreCase));

                    if (target is not null)
                    {
                        target.ScanStatus = update.Result.Status;
                        target.UpdateCount = update.Result.UpdateCount;
                        target.ErrorMessage = string.IsNullOrWhiteSpace(update.Result.ErrorMessage)
                            ? update.Result.WarningMessage
                            : update.Result.ErrorMessage;
                    }

                    Updates.AddRange(update.Result.Updates);

                    ScannedComputerCount = update.Completed;
                    UpdatesFound = Updates.Count;
                    ComputersWithUpdates = selected.Count(x => x.UpdateCount > 0);
                    UnavailableCount = selected.Count(x =>
                        x.ScanStatus == "Niedostępny" || x.ScanStatus == "Błąd");
                    StatusText = $"Zakończono: {update.Result.ComputerName}. Znaleziono {update.Result.UpdateCount} aktualizacji. Postęp {update.Completed}/{update.Total}.";
                }
                else
                {
                    StatusText = $"Sprawdzanie Windows Update: {update.ComputerName}. Aktywne zadania: {update.ActiveCount}; limit równoległości: {update.MaxConcurrency}; wykonano {update.Completed} z {update.Total}.";
                }

                if (queueTaskId > 0)
                    _taskQueue.ReportProgress(queueTaskId,
                        update.Total == 0 ? 0 : (int)Math.Round(update.Completed * 100.0 / update.Total),
                        $"{update.ComputerName}: {update.Phase}; wykonano {update.Completed}/{update.Total}.");
            });

            var scanTargets = selected.Select(x => string.IsNullOrWhiteSpace(x.DnsHostName) ? x.Name : x.DnsHostName).ToArray();
            await _taskQueue.EnqueueAndWaitAsync(
                "Skanowanie Windows Update",
                $"Skanowanie {scanTargets.Length} stacji",
                string.Join(", ", scanTargets),
                async (taskId, cancellationToken) =>
                {
                    queueTaskId = taskId;
                    using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken, _scanCancellation?.Token ?? CancellationToken.None);
                    results = await _updateService.ScanAsync(scanTargets, progress, linkedCancellation.Token);
                });

            ScannedComputerCount = results.Count;
            UpdatesFound = results.Sum(x => x.UpdateCount);
            ComputersWithUpdates = results.Count(x => x.Status == "Online" && x.UpdateCount > 0);
            UnavailableCount = results.Count(x => x.Status != "Online");
            ScanProgress = 100;
            ScanProgressText = $"{results.Count} / {results.Count} (100%)";
            StatusText = $"Zakończono skanowanie Windows Update: {results.Count(x => x.Status == "Online")} poprawnych, {UnavailableCount} z błędem/niedostępnych; znaleziono {UpdatesFound} aktualizacji na {ComputersWithUpdates} stacjach.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Skanowanie Windows Update zostało anulowane. Trwające wywołanie PowerShell/WinRM przerwano.";
        }
        catch (Exception ex)
        {
            StatusText = $"Skanowanie Windows Update nie powiodło się: {ex.Message}";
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
    private async Task InstallSelectedAsync()
    {
        if (IsBusy) return;

        // Instalacja jest sterowana zaznaczeniem konkretnych aktualizacji w dolnej tabeli.
        // Zaznaczenie komputera w górnej tabeli służy wyłącznie do skanowania.
        var selectedUpdates = Updates.Where(x => x.IsSelected).ToArray();
        if (selectedUpdates.Length == 0)
        {
            StatusText = "Zaznacz co najmniej jedną aktualizację w tabeli „Dostępne aktualizacje”.";
            return;
        }

        var groupedSelections = new Dictionary<string, (WindowsUpdateTarget Target, List<WindowsUpdateInfo> Updates)>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var update in selectedUpdates)
        {
            var target = Computers.FirstOrDefault(x =>
                string.Equals(x.DnsHostName, update.ComputerName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(x.Name, update.ComputerName, StringComparison.OrdinalIgnoreCase));

            if (target is null)
            {
                StatusText = $"Nie można powiązać aktualizacji „{update.Title}” z komputerem {update.ComputerName}. Wczytaj ponownie listę komputerów i wykonaj skanowanie.";
                return;
            }

            var host = string.IsNullOrWhiteSpace(target.DnsHostName) ? target.Name : target.DnsHostName;
            if (!target.Enabled)
            {
                StatusText = $"Konto komputera {host} jest wyłączone. Aktualizacja nie może zostać zainstalowana.";
                return;
            }

            if (!string.Equals(target.ScanStatus, "Online", StringComparison.OrdinalIgnoreCase))
            {
                StatusText = $"Komputer {host} nie ma poprawnego wyniku skanowania. Wykonaj ponowne skanowanie tej stacji.";
                return;
            }

            if (!groupedSelections.TryGetValue(host, out var selection))
            {
                selection = (target, []);
                groupedSelections.Add(host, selection);
            }

            selection.Updates.Add(update);
        }

        var installTargets = groupedSelections.Values.Select(x => x.Target).ToArray();
        var requests = groupedSelections.Select(pair =>
            new WindowsUpdateInstallRequest(
                pair.Key,
                pair.Value.Updates.Select(x => new WindowsUpdateSelection
                {
                    UpdateId = x.UpdateId,
                    RevisionNumber = x.RevisionNumber,
                    Title = x.Title,
                    KbArticles = x.KbArticles
                }).ToArray()))
            .ToList();

        var updateDescription = string.Join(
            Environment.NewLine + Environment.NewLine,
            requests.Select(request =>
                $"{request.ComputerName} – {request.Updates.Count} aktualizacji" +
                Environment.NewLine +
                string.Join(Environment.NewLine, request.Updates.Select(x =>
                    string.IsNullOrWhiteSpace(x.KbArticles) ? x.Title : $"{x.Title} ({x.KbArticles})"))));

        if (!_dialogs.Confirm(
                $"Czy rozpocząć pobieranie i instalację na {requests.Count} komputerach?\n\n" +
                $"{updateDescription}\n\n" +
                (RunPrePostServiceCheck ? "Tryb Pre/Post-Check: przed instalacją zostanie zapisany stan bazowy usług automatycznych.\n" : string.Empty) +
                (RestartServersAfterInstall ? "UWAGA: włączono automatyczny restart (60 s) po instalacji dla komputerów wymagających ponownego uruchomienia.\n\n" : "Komputery NIE zostaną automatycznie uruchomione ponownie.\n\n") +
                "Instalacje będą wykonywane z ograniczeniem równoległości. W razie poważnego błędu kolejne oczekujące stacje zostaną pominięte; instalacje już rozpoczęte zostaną dokończone.",
                "Potwierdzenie instalacji Windows Update",
                isWarning: true))
        {
            StatusText = "Instalacja została anulowana przez użytkownika.";
            return;
        }

        IsBusy = true;
        IsInstallQueueRunning = true;
        _installQueueCancellation = new CancellationTokenSource();
        InstallResultText = string.Empty;
        ScanProgress = 0;
        ScanProgressText = $"0 / {requests.Count}";
        StatusText = $"Przygotowywanie kolejki instalacji dla {requests.Count} komputerów…";

        foreach (var update in Updates.Where(x => x.IsSelected))
            update.IsSelected = false;

        try
        {
            var baselines = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (RunPrePostServiceCheck)
            {
                foreach (var req in requests)
                {
                    try
                    {
                        StatusText = $"Pre-Check usług automatycznych na {req.ComputerName}…";
                        baselines[req.ComputerName] = await _serverService.CapturePreCheckAsync(req.ComputerName);
                    }
                    catch (Exception ex)
                    {
                        baselines[req.ComputerName] = string.Empty;
                        InstallResultText += $"{req.ComputerName}: Błąd Pre-Check ({ex.Message}){Environment.NewLine}";
                    }
                }
            }

            IReadOnlyList<WindowsUpdateInstallResult> results = [];
            long queueTaskId = 0;
            var progress = new Progress<WindowsUpdateInstallProgress>(item =>
            {
                ScanProgress = item.Total <= 0
                    ? 0
                    : (int)Math.Round(item.Completed * 100.0 / item.Total);
                ScanProgressText = $"Wykonano {item.Completed} z {item.Total} · aktywne {item.ActiveCount} · limit {item.MaxConcurrency}";
                StatusText = $"{item.ComputerName}: {item.Message}";
                if (queueTaskId > 0)
                    _taskQueue.ReportProgress(queueTaskId,
                        item.Total <= 0 ? 0 : (int)Math.Round(item.Completed * 100.0 / item.Total),
                        $"{item.ComputerName}: {item.Message}");
            });

            await _taskQueue.EnqueueAndWaitAsync(
                "Instalacja Windows Update",
                $"Instalacja na {requests.Count} stacjach",
                string.Join(", ", requests.Select(x => x.ComputerName)),
                async (taskId, _) =>
                {
                    queueTaskId = taskId;
                    results = await _updateService.InstallSelectedBatchAsync(
                        requests, progress, _installQueueCancellation.Token);
                });

            foreach (var result in results)
            {
                var target = installTargets.FirstOrDefault(x =>
                    string.Equals(x.DnsHostName, result.ComputerName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(x.Name, result.ComputerName, StringComparison.OrdinalIgnoreCase));

                if (target is not null)
                {
                    target.ScanStatus = result.Status;
                    target.ErrorMessage = result.Message;
                }
            }

            var lines = results.Select(result =>
            {
                var installed = result.Items.Count(x => x.ResultCode is 2 or 3);
                var failed = result.Items.Count(x => x.ResultCode >= 4);
                var reboot = result.RebootRequired ? "WYMAGANY RESTART" : "restart niewymagany";
                return $"{result.ComputerName}: {result.Status}; pobieranie: {result.DownloadStatus}; instalacja: {result.InstallStatus}; zainstalowano: {installed}; błędy: {failed}; {reboot}. {result.Message}";
            });
            var extraNotes = new List<string>();
            foreach (var res in results)
            {
                var restarted = false;
                if (RestartServersAfterInstall && res.RebootRequired && res.Status is "Zakonczono" or "Czesciowy blad")
                {
                    try
                    {
                        var rebootRes = await _actionService.ExecuteActionAsync(res.ComputerName, "Restart", 60, "Restart po instalacji Windows Update (AdminPanel)");
                        restarted = true;
                        extraNotes.Add($"{res.ComputerName}: {rebootRes.Message}");
                    }
                    catch (Exception ex)
                    {
                        extraNotes.Add($"{res.ComputerName}: Błąd inicjowania restartu ({ex.Message})");
                    }
                }

                if (RunPrePostServiceCheck && baselines.TryGetValue(res.ComputerName, out var baseCsv) && !string.IsNullOrWhiteSpace(baseCsv))
                {
                    if (restarted)
                    {
                        extraNotes.Add($"{res.ComputerName}: Pre-Check zapisany; po restarcie uruchom Post-Check w module Serwery.");
                    }
                    else
                    {
                        try
                        {
                            var (_, postMsg) = await _serverService.VerifyPostCheckAsync(res.ComputerName, baseCsv);
                            extraNotes.Add($"{res.ComputerName} Post-Check: {postMsg}");
                        }
                        catch (Exception ex)
                        {
                            extraNotes.Add($"{res.ComputerName} Post-Check błąd: {ex.Message}");
                        }
                    }
                }
            }
            InstallResultText = string.Join(Environment.NewLine, lines.Concat(extraNotes));

            var completed = results.Count(x => x.Status != "Anulowano");
            var canceled = results.Count(x => x.Status == "Anulowano");
            ScanProgress = 100;
            ScanProgressText = $"Wykonano {results.Count} z {requests.Count}";
            StatusText = $"Kolejka instalacji zakończona. Zakończone: {completed}; anulowane przed rozpoczęciem: {canceled}. Restart nie jest wykonywany automatycznie.";

            var refreshTargets = results
                .Where(x => x.Status is "Zakonczono" or "Czesciowy blad")
                .Select(x => x.ComputerName)
                .ToArray();

            if (refreshTargets.Length > 0)
            {
                IReadOnlyList<WindowsUpdateScanResult> refreshed = [];
                await _taskQueue.EnqueueAndWaitAsync(
                    "Skan kontrolny Windows Update",
                    $"Weryfikacja po instalacji na {refreshTargets.Length} stacjach",
                    string.Join(", ", refreshTargets),
                    async (taskId, cancellationToken) =>
                    {
                        await _taskQueue.UpdateProgressAsync(taskId, 5, "Ponowne sprawdzanie stacji po instalacji.");
                        refreshed = await _updateService.ScanAsync(refreshTargets, cancellationToken: cancellationToken);
                        await _taskQueue.UpdateProgressAsync(taskId, 100, "Zakończono weryfikację po instalacji.");
                    });
                foreach (var scan in refreshed)
                {
                    var target = installTargets.FirstOrDefault(x =>
                        string.Equals(x.DnsHostName, scan.ComputerName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(x.Name, scan.ComputerName, StringComparison.OrdinalIgnoreCase));
                    if (target is not null)
                    {
                        target.ScanStatus = scan.Status;
                        target.UpdateCount = scan.UpdateCount;
                        target.ErrorMessage = string.IsNullOrWhiteSpace(scan.ErrorMessage)
                            ? scan.WarningMessage
                            : scan.ErrorMessage;
                    }
                }

                Updates.Clear();
                foreach (var scan in refreshed)
                    foreach (var update in scan.Updates)
                        Updates.Add(update);

                UpdatesFound = Updates.Count;
                ComputersWithUpdates = refreshed.Count(x => x.UpdateCount > 0);
                StatusText += $" Ponowne sprawdzenie: pozostało {UpdatesFound} aktualizacji na {ComputersWithUpdates} stacjach.";
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "Zadanie instalacji anulowano przed rozpoczęciem.";
        }
        catch (Exception ex)
        {
            StatusText = $"Kolejka instalacji Windows Update nie powiodła się: {ex.Message}";
        }
        finally
        {
            _installQueueCancellation?.Dispose();
            _installQueueCancellation = null;
            IsInstallQueueRunning = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelPendingInstallQueue()
    {
        if (!IsInstallQueueRunning || _installQueueCancellation is null)
            return;

        _installQueueCancellation.Cancel();
        StatusText = "Wysłano żądanie anulowania kolejki. Instalacje już rozpoczęte zostaną dokończone; oczekujące zadania zostaną pominięte.";
    }

    [RelayCommand]
    private void CancelScan()
    {
        if (!IsScanRunning || _scanCancellation is null)
            return;

        _scanCancellation.Cancel();
        StatusText = "Wysłano żądanie anulowania skanowania Windows Update…";
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var computer in Computers.Where(x => x.Enabled))
            computer.IsSelected = true;
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var computer in Computers)
            computer.IsSelected = false;
    }
}
