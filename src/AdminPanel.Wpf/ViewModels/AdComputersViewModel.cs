using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class AdComputersViewModel : ObservableObject
{
    private readonly ActiveDirectoryService _activeDirectory;
    private readonly ApplicationSettingsService _settings;
    private readonly IDialogService _dialogs;
    private CancellationTokenSource? _searchDebounceCts;
    private CancellationTokenSource? _recoverySecretTimeout;
    private bool _hasLoaded;

    public RangeObservableCollection<AdComputer> Computers { get; } = [];
    public RangeObservableCollection<string> KnownOus { get; } = [];
    public ICollectionView FilteredComputers { get; }

    public IReadOnlyList<string> CategoryFilters { get; } =
        ["Wszystkie", "Stacje robocze", "Serwery", "Nieaktywne", "Wyłączone"];

    [ObservableProperty] private AdComputer? selectedComputer;
    [ObservableProperty] private string selectedCategoryFilter = "Wszystkie";
    [ObservableProperty] private string targetOu = string.Empty;
    [ObservableProperty] private string domainName = "Niepołączono";
    [ObservableProperty] private string domainController = string.Empty;
    [ObservableProperty] private string statusText = "Wybierz „Odśwież listę”, aby pobrać komputery z domeny.";
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private int computerCount;
    [ObservableProperty] private int enabledCount;
    [ObservableProperty] private int disabledCount;
    [ObservableProperty] private int serverCount;
    [ObservableProperty] private int staleCount;
    [ObservableProperty] private ComputerRecoveryInfo? recoveryInfo;
    [ObservableProperty] private string recoverySummaryText = "Wybierz komputer i pobierz klucze odzyskiwania BitLocker. Hasła LAPS są dostępne w osobnym module.";

    public AdComputersViewModel(ActiveDirectoryService activeDirectory, ApplicationSettingsService settings, IDialogService dialogs)
    {
        _activeDirectory = activeDirectory;
        _settings = settings;
        _dialogs = dialogs;
        FilteredComputers = CollectionViewSource.GetDefaultView(Computers);
        FilteredComputers.Filter = FilterComputer;
    }

    partial void OnSearchTextChanged(string value)
    {
        _searchDebounceCts?.Cancel();
        _searchDebounceCts?.Dispose();
        var cts = new CancellationTokenSource();
        _searchDebounceCts = cts;
        _ = DebounceFilterAsync(cts.Token);
    }

    private async Task DebounceFilterAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(200, cancellationToken);
            FilteredComputers.Refresh();
        }
        catch (OperationCanceledException)
        {
        }
    }

    partial void OnSelectedCategoryFilterChanged(string value) => FilteredComputers.Refresh();
    partial void OnSelectedComputerChanged(AdComputer? value)
    {
        ClearRecoverySecret();
    }

    private bool FilterComputer(object item)
    {
        if (item is not AdComputer computer)
            return false;

        var inactiveDays = _settings.InactiveAccountDays;
        var passesCategory = SelectedCategoryFilter switch
        {
            "Stacje robocze" => !computer.IsServer,
            "Serwery" => computer.IsServer,
            "Nieaktywne" => computer.IsStale(inactiveDays),
            "Wyłączone" => !computer.Enabled,
            _ => true
        };
        if (!passesCategory)
            return false;

        if (string.IsNullOrWhiteSpace(SearchText))
            return true;

        var term = SearchText.Trim();
        return computer.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || computer.DnsHostName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || computer.OperatingSystem.Contains(term, StringComparison.OrdinalIgnoreCase)
            || computer.DistinguishedName.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        StatusText = "Łączenie z Active Directory i pobieranie listy komputerów…";
        var selectedName = SelectedComputer?.Name;

        try
        {
            var snapshot = await _activeDirectory.GetComputersAsync();
            Computers.ReplaceAll(snapshot.Computers);
            KnownOus.ReplaceAll(snapshot.Computers
                .Select(x => x.OrganizationalUnit)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x));

            DomainName = snapshot.Domain;
            DomainController = snapshot.DomainController;
            ComputerCount = Computers.Count;
            EnabledCount = Computers.Count(x => x.Enabled);
            DisabledCount = ComputerCount - EnabledCount;
            ServerCount = Computers.Count(x => x.IsServer);
            StaleCount = Computers.Count(x => x.IsStale(_settings.InactiveAccountDays));

            FilteredComputers.Refresh();
            SelectedComputer = string.IsNullOrWhiteSpace(selectedName)
                ? Computers.FirstOrDefault()
                : Computers.FirstOrDefault(x => x.Name.Equals(selectedName, StringComparison.OrdinalIgnoreCase))
                  ?? Computers.FirstOrDefault();

            _hasLoaded = true;
            StatusText = $"Pobrano {ComputerCount} obiektów komputerów (serwery: {ServerCount}, nieaktywne >{_settings.InactiveAccountDays}d: {StaleCount}).";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się pobrać danych: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LoadIfNeededAsync()
    {
        if (!_hasLoaded)
            await RefreshAsync();
    }

    public Task RefreshDataAsync() => RefreshAsync();

    [RelayCommand]
    private Task EnableComputerAsync() => RunComputerActionAsync("Enable", "Czy włączyć konto wybranego komputera w AD?");

    [RelayCommand]
    private Task DisableComputerAsync() => RunComputerActionAsync("Disable", "Czy wyłączyć konto wybranego komputera w AD?");

    [RelayCommand]
    private Task MoveComputerAsync()
    {
        if (string.IsNullOrWhiteSpace(TargetOu))
        {
            StatusText = "Wpisz lub wybierz docelowe OU (DN) przed przeniesieniem komputera.";
            return Task.CompletedTask;
        }
        return RunComputerActionAsync("Move", $"Czy przenieść komputer do OU:\n{TargetOu}?", TargetOu);
    }

    [RelayCommand]
    private Task DeleteComputerAsync() => RunComputerActionAsync(
        "Delete",
        "UWAGA: Czy na pewno TRWALE usunąć obiekt komputera z Active Directory? Operacja jest nieodwracalna.");

    private async Task RunComputerActionAsync(string action, string confirmText, string? ou = null)
    {
        if (IsBusy || SelectedComputer is null)
            return;

        if (!_dialogs.Confirm(
                $"{confirmText}\n\nKomputer: {SelectedComputer.Name}",
                "Active Directory – komputery",
                isWarning: action == "Delete"))
            return;

        IsBusy = true;
        try
        {
            var msg = await _activeDirectory.ExecuteComputerActionAsync(action, SelectedComputer.Name, ou);
            StatusText = msg;
            await RefreshCoreAfterActionAsync();
        }
        catch (Exception ex)
        {
            StatusText = $"Błąd operacji AD ({action}): {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshCoreAfterActionAsync()
    {
        var selectedName = SelectedComputer?.Name;
        var snapshot = await _activeDirectory.GetComputersAsync();
        Computers.ReplaceAll(snapshot.Computers);
        ComputerCount = Computers.Count;
        EnabledCount = Computers.Count(x => x.Enabled);
        DisabledCount = ComputerCount - EnabledCount;
        ServerCount = Computers.Count(x => x.IsServer);
        StaleCount = Computers.Count(x => x.IsStale(_settings.InactiveAccountDays));
        FilteredComputers.Refresh();
        SelectedComputer = Computers.FirstOrDefault(x => x.Name.Equals(selectedName, StringComparison.OrdinalIgnoreCase))
            ?? Computers.FirstOrDefault();
    }

    [RelayCommand]
    private async Task LoadRecoveryKeysAsync()
    {
        if (IsBusy || SelectedComputer is null)
            return;

        IsBusy = true;
        StatusText = $"Pobieranie kluczy BitLocker / LAPS dla {SelectedComputer.Name}…";
        try
        {
            var info = await _activeDirectory.GetRecoveryKeysAsync(SelectedComputer.Name);
            RecoveryInfo = info;
            var lines = new List<string> { info.BitLockerSummary };
            foreach (var k in info.BitLockerKeys)
                lines.Add($"• [{k.Created}] {k.VolumeId}: {k.RecoveryPassword}");
            if (!string.IsNullOrWhiteSpace(info.LapsPassword))
                lines.Add($"LAPS ({info.LapsAccount}, wygasa: {info.LapsExpiration}): {info.LapsPassword}");
            else
                lines.Add("LAPS: brak hasła w atrybutach AD lub brak uprawnień odczytu.");
            RecoverySummaryText = string.Join(Environment.NewLine, lines);
            _recoverySecretTimeout?.Cancel();
            _recoverySecretTimeout?.Dispose();
            _recoverySecretTimeout = new CancellationTokenSource();
            _ = ClearRecoverySecretAfterDelayAsync(_recoverySecretTimeout.Token);
            StatusText = $"Odczytano informacje odzyskiwania dla {SelectedComputer.Name} (wpis zapisano w audycie). Dane zostaną ukryte po 60 sekundach.";
        }
        catch (Exception ex)
        {
            RecoverySummaryText = $"Błąd odczytu kluczy: {ex.Message}";
            StatusText = $"Nie udało się pobrać kluczy BitLocker/LAPS: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void ClearRecoverySecret()
    {
        _recoverySecretTimeout?.Cancel();
        _recoverySecretTimeout?.Dispose();
        _recoverySecretTimeout = null;
        RecoveryInfo = null;
        RecoverySummaryText = SelectedComputer is null
            ? "Wybierz komputer z listy."
            : $"Wybrano: {SelectedComputer.Name} ({SelectedComputer.RoleLabel}). Kliknij „Pobierz klucze BitLocker”, aby odczytać dane z AD.";
    }

    private async Task ClearRecoverySecretAfterDelayAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(60), cancellationToken);
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is not null)
            {
                await dispatcher.InvokeAsync(() =>
                {
                    ClearRecoverySecret();
                    StatusText = "Klucze odzyskiwania BitLocker/LAPS zostały automatycznie ukryte.";
                });
            }
            else
            {
                ClearRecoverySecret();
                StatusText = "Klucze odzyskiwania BitLocker/LAPS zostały automatycznie ukryte.";
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
