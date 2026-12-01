using System.Collections.ObjectModel;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class DirectorySecurityViewModel : ObservableObject
{
    private readonly DirectorySecurityService _service;
    public ObservableCollection<SecurityFinding> Findings { get; } = [];

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Uruchom audyt, aby sprawdzić konfigurację bezpieczeństwa Active Directory.";
    [ObservableProperty] private string domainName = string.Empty;
    [ObservableProperty] private string domainController = string.Empty;
    [ObservableProperty] private DateTime? scannedAt;
    [ObservableProperty] private int criticalCount;
    [ObservableProperty] private int highCount;
    [ObservableProperty] private int mediumCount;

    public DirectorySecurityViewModel(DirectorySecurityService service) => _service = service;

    [RelayCommand]
    private async Task RunAuditAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Analiza kont, grup uprzywilejowanych i konfiguracji haseł…";
        try
        {
            var result = await _service.RunAuditAsync();
            Findings.Clear();
            foreach (var finding in result.Findings.OrderByDescending(x => x.Severity == "Krytyczny")
                         .ThenByDescending(x => x.Severity == "Wysoki").ThenBy(x => x.Target))
                Findings.Add(finding);
            DomainName = result.Domain;
            DomainController = result.DomainController;
            ScannedAt = result.ScannedAt;
            CriticalCount = result.CriticalCount;
            HighCount = result.HighCount;
            MediumCount = result.MediumCount;
            StatusText = $"Audyt zakończony: {Findings.Count} ustaleń. To raport do weryfikacji, nie automatyczna decyzja o wyłączeniu kont.";
        }
        catch (Exception ex) { StatusText = "Audyt nie powiódł się: " + ex.Message; }
        finally { IsBusy = false; }
    }
}
