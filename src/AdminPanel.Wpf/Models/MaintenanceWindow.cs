using CommunityToolkit.Mvvm.ComponentModel;

namespace AdminPanel.Models;

public sealed partial class MaintenanceWindow : ObservableObject
{
    public long Id { get; set; }
    [ObservableProperty] private string name = string.Empty;
    [ObservableProperty] private DateTime startLocal = DateTime.Now.AddDays(1);
    [ObservableProperty] private int durationMinutes = 120;
    [ObservableProperty] private string recurrence = "Jednorazowo";
    [ObservableProperty] private string scope = "Wszystkie aktywne stacje";
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private bool isEnabled = true;
    [ObservableProperty] private bool enableScheduledUpdateScan;

    partial void OnStartLocalChanged(DateTime value) => OnPropertyChanged(nameof(NextOccurrence));
    partial void OnRecurrenceChanged(string value) => OnPropertyChanged(nameof(NextOccurrence));
    partial void OnIsEnabledChanged(bool value) => OnPropertyChanged(nameof(NextOccurrence));

    public DateTime? NextOccurrence
    {
        get
        {
            if (!IsEnabled) return null;
            var now = DateTime.Now;
            if (Recurrence == "Jednorazowo")
                return StartLocal >= now ? StartLocal : null;
            if (Recurrence == "Codziennie")
            {
                var candidate = StartLocal;
                while (candidate < now) candidate = candidate.AddDays(1);
                return candidate;
            }
            if (Recurrence == "Co tydzień")
            {
                var candidate = StartLocal;
                while (candidate < now) candidate = candidate.AddDays(7);
                return candidate;
            }
            return null;
        }
    }
}
