using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows.Data;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace AdminPanel.ViewModels;

public partial class AuditLogViewModel : ObservableObject
{
    private readonly AuditLogService _auditLogService;

    public ObservableCollection<AuditEntry> Entries { get; } = [];
    public ICollectionView FilteredEntries { get; }

    public IReadOnlyList<string> StatusFilters { get; } = ["Wszystkie", "Sukces", "Błąd", "Ostrzeżenie", "Zakończono", "Informacja"];

    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string selectedStatusFilter = "Wszystkie";
    [ObservableProperty] private string statusMessage = "Historia operacji.";
    [ObservableProperty] private bool isBusy;

    public AuditLogViewModel(AuditLogService auditLogService)
    {
        _auditLogService = auditLogService;
        FilteredEntries = CollectionViewSource.GetDefaultView(Entries);
        FilteredEntries.Filter = FilterEntry;
    }

    partial void OnSearchTextChanged(string value) => FilteredEntries.Refresh();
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
            Entries.Clear();
            foreach (var entry in entries)
                Entries.Add(entry);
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

        var dialog = new SaveFileDialog
        {
            Title = "Eksportuj historię audytu",
            Filter = "Plik CSV (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            FileName = $"AdminPanel_Audyt_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            var csv = AuditLogService.BuildCsv(rows);
            await File.WriteAllTextAsync(dialog.FileName, csv, new UTF8Encoding(true));
            StatusMessage = $"Wyeksportowano {rows.Length} wpisów do {dialog.FileName}.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Błąd eksportu CSV: {ex.Message}";
        }
    }
}
