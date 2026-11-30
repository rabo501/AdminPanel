using System.Collections.ObjectModel;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class AuditLogViewModel : ObservableObject
{
    private readonly AuditLogService _auditLogService;

    public ObservableCollection<AuditEntry> Entries { get; } = [];

    [ObservableProperty]
    private string statusMessage = "Historia operacji.";

    [ObservableProperty]
    private bool isBusy;

    public AuditLogViewModel(AuditLogService auditLogService)
    {
        _auditLogService = auditLogService;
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

            StatusMessage = $"Liczba wyświetlonych wpisów: {Entries.Count}. Czasy prezentowane są w UTC.";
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
}