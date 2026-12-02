using System.Collections.ObjectModel;
using System.IO;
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
    [ObservableProperty] private int unlinkedGpoCount;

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
            SelectedGpo = null;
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
            var linkedIds = Links.Select(x => Guid.TryParse(x.GpoId, out var linkId) ? linkId.ToString("D") : x.GpoId.Trim('{', '}'))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            UnlinkedGpoCount = Gpos.Count(x =>
            {
                var id = Guid.TryParse(x.Id, out var gpoId) ? gpoId.ToString("D") : x.Id.Trim('{', '}');
                return !linkedIds.Contains(id);
            });
            var generatedAt = DateTime.TryParse(snapshot.GeneratedAt, out var dt)
                ? dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
                : snapshot.GeneratedAt;
            DomainText = $"Domena: {snapshot.Domain} • kontroler: {snapshot.DomainController} • odczyt: {generatedAt}";
            StatusText = $"Odczytano {GpoCount} zasad i {LinkCount} powiązań. {Warnings.Count} ostrzeżeń.";
        }
        catch (Exception ex) { StatusText = "Nie udało się odczytać GPO: " + ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ExportSelectedReportAsync()
    {
        if (SelectedGpo is null) { StatusText = "Wybierz zasadę GPO z listy."; return; }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Zapisz raport ustawień GPO",
            Filter = "Raport HTML (*.html)|*.html",
            FileName = $"GPO_{string.Concat(SelectedGpo.DisplayName.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'))}.html",
            DefaultExt = ".html",
            AddExtension = true
        };
        if (dialog.ShowDialog() != true) return;
        IsBusy = true;
        try
        {
            var html = await _service.GetHtmlReportAsync(SelectedGpo.Id);
            await File.WriteAllTextAsync(dialog.FileName, html, new System.Text.UTF8Encoding(true));
            StatusText = $"Zapisano szczegółowy raport GPO: {dialog.FileName}";
        }
        catch (Exception ex) { StatusText = "Nie udało się wygenerować raportu GPO: " + ex.Message; }
        finally { IsBusy = false; }
    }
}
