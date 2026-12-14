using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows.Data;
using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class AuditLogViewModel : ObservableObject
{
    private readonly AuditLogService _auditLogService;
    private readonly IDialogService _dialogs;
    private CancellationTokenSource? _searchDebounceCts;

    public RangeObservableCollection<AuditEntry> Entries { get; } = [];
    public ICollectionView FilteredEntries { get; }

    public IReadOnlyList<string> StatusFilters { get; } = ["Wszystkie", "Sukces", "Błąd", "Ostrzeżenie", "Zakończono", "Informacja"];

    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string selectedStatusFilter = "Wszystkie";
    [ObservableProperty] private string statusMessage = "Historia operacji.";
    [ObservableProperty] private bool isBusy;

    public AuditLogViewModel(AuditLogService auditLogService, IDialogService dialogs)
    {
        _auditLogService = auditLogService;
        _dialogs = dialogs;
        FilteredEntries = CollectionViewSource.GetDefaultView(Entries);
        FilteredEntries.Filter = FilterEntry;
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
            FilteredEntries.Refresh();
        }
        catch (OperationCanceledException)
        {
        }
    }
    partial void OnSelectedStatusFilterChanged(string value) => FilteredEntries.Refresh();

    private bool FilterEntry(object item)
    {
        if (item is not AuditEntry entry) return false;

        if (!string.IsNullOrWhiteSpace(SelectedStatusFilter) &&
            SelectedStatusFilter != "Wszystkie" &&
            !entry.Status.Equals(SelectedStatusFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(SearchText))
            return true;

        var term = SearchText.Trim();
        return entry.Action.Contains(term, StringComparison.OrdinalIgnoreCase)
            || entry.Target.Contains(term, StringComparison.OrdinalIgnoreCase)
            || entry.UserName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || entry.Status.Contains(term, StringComparison.OrdinalIgnoreCase)
            || entry.Details.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        try
        {
            var entries = await _auditLogService.GetRecentAsync(cancellationToken: cancellationToken);
            Entries.ReplaceAll(entries);
            FilteredEntries.Refresh();
            StatusMessage = $"Liczba wpisów w rejestrze: {Entries.Count}. Czasy prezentowane są w UTC.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Nie udało się odczytać historii: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        var rows = FilteredEntries.Cast<AuditEntry>().ToArray();
        if (rows.Length == 0)
        {
            StatusMessage = "Brak wpisów spełniających bieżący filtr do wyeksportowania.";
            return;
        }

        var filePath = _dialogs.ShowSaveFileDialog(
            "Eksportuj historię audytu",
            "Plik CSV (*.csv)|*.csv",
            ".csv",
            $"AdminPanel_Audyt_{DateTime.Now:yyyyMMdd_HHmm}.csv");

        if (string.IsNullOrWhiteSpace(filePath))
            return;

        try
        {
            var csv = AuditLogService.BuildCsv(rows);
            await File.WriteAllTextAsync(filePath, csv, new UTF8Encoding(true));
            StatusMessage = $"Wyeksportowano {rows.Length} wpisów do {filePath}.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Błąd eksportu CSV: {ex.Message}";
        }
    }
}
