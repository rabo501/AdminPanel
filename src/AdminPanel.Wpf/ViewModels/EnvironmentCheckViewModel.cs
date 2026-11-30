using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AdminPanel.Services;

namespace AdminPanel.ViewModels;

public partial class EnvironmentCheckViewModel : ObservableObject
{
    private readonly EnvironmentCheckService _service;
    private readonly AuditLogService _audit;
    public ObservableCollection<EnvironmentCheckItem> Checks { get; } = [];

    [ObservableProperty] private string statusText = "Kontrola lokalnego środowiska nie została jeszcze wykonana.";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private int problemCount;

    public EnvironmentCheckViewModel(EnvironmentCheckService service, AuditLogService audit)
    {
        _service = service;
        _audit = audit;
    }

    [RelayCommand]
    public async Task RunAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Sprawdzanie składników lokalnego środowiska…";
        try
        {
            var results = await _service.CheckAsync();
            Checks.Clear();
            foreach (var item in results) Checks.Add(item);
            ProblemCount = results.Count(x => x.Required && x.Status is not "OK");
            StatusText = ProblemCount == 0
                ? "Kontrola zakończona. Wymagane składniki lokalne są dostępne."
                : $"Kontrola zakończona. Wykryto {ProblemCount} brakujących lub wymagających uwagi składników.";
            await _audit.WriteAsync("Kontrola środowiska lokalnego", Environment.MachineName,
                ProblemCount == 0 ? "Sukces" : "Ostrzeżenie",
                string.Join("; ", Checks.Select(x => $"{x.Component}: {x.Status} – {x.Details}")),
                CancellationToken.None);
        }
        catch (Exception ex) { StatusText = "Nie udało się wykonać kontroli: " + ex.Message; }
        finally { IsBusy = false; }
    }
}
