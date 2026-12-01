using System.Collections.ObjectModel;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class GpoViewModel : ObservableObject
{
    private readonly GpoInventoryService _service;
    public ObservableCollection<GpoSummary> Gpos { get; } = [];
    public ObservableCollection<GpoLinkInfo> Links { get; } = [];
    public ObservableCollection<string> Warnings { get; } = [];

    [ObservableProperty] private GpoSummary? selectedGpo;
    [ObservableProperty] private string domainText = "Domena: nieodczytana";
    [ObservableProperty] private string statusText = "Odczyt GPO jest tylko do odczytu. Edycja zasad nie jest wykonywana przez ten moduł.";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private int gpoCount;
    [ObservableProperty] private int linkCount;

    public GpoViewModel(GpoInventoryService service) => _service = service;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Odczytywanie zasad GPO i powiązań z domeną oraz OU…";
        try
        {
            var snapshot = await _service.GetInventoryAsync();
            Gpos.Clear();
            foreach (var gpo in snapshot.Gpos.OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase))
                Gpos.Add(gpo);
            Links.Clear();
            foreach (var link in snapshot.Links.OrderBy(x => x.Target).ThenBy(x => x.Order))
                Links.Add(link);
            Warnings.Clear();
            foreach (var warning in snapshot.Warnings) Warnings.Add(warning);
            GpoCount = Gpos.Count;
            LinkCount = Links.Count;
            DomainText = $"Domena: {snapshot.Domain} • kontroler: {snapshot.DomainController} • odczyt: {DateTime.TryParse(snapshot.GeneratedAt, out var dt) ? dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : snapshot.GeneratedAt}";
            StatusText = $"Odczytano {GpoCount} zasad i {LinkCount} powiązań. {Warnings.Count} ostrzeżeń.";
        }
        catch (Exception ex) { StatusText = "Nie udało się odczytać GPO: " + ex.Message; }
        finally { IsBusy = false; }
    }
}
