using System.IO;
using System.Text.Json;
using AdminPanel.Collections;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;


namespace AdminPanel.ViewModels;

public sealed class DhcpServerHealthItem
{
    public string DnsName { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
}

public sealed class DomainControllerHealthItem
{
    public string Name { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public string Site { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public bool IsGlobalCatalog { get; set; }
    public string ReplicationStatus { get; set; } = string.Empty;
    public string TimeStatus { get; set; } = string.Empty;
    public string CoreServicesStatus { get; set; } = string.Empty;
    public string DnsStatus { get; set; } = string.Empty;
    public string WinRmStatus { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public bool HasWarning => ReplicationStatus != "OK" || TimeStatus.Contains("Brak", StringComparison.OrdinalIgnoreCase) ||
        TimeStatus.Contains("Błąd", StringComparison.OrdinalIgnoreCase) || CoreServicesStatus != "Wszystkie działają" || DnsStatus != "OK" || WinRmStatus != "Dostępny";
}

public partial class InfrastructureHealthViewModel : ObservableObject
{
    private readonly PowerShellRunner _powerShell;
    public RangeObservableCollection<DomainControllerHealthItem> Controllers { get; } = [];
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Kontrola kontrolerów domeny, replikacji, czasu i usług krytycznych.";
    [ObservableProperty] private int warningCount;
    [ObservableProperty] private string dhcpStatus = "DHCP: nie sprawdzono";
    public RangeObservableCollection<DhcpServerHealthItem> DhcpServers { get; } = [];

    public InfrastructureHealthViewModel(PowerShellRunner powerShell) => _powerShell = powerShell;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Sprawdzanie kontrolerów domeny…";
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-DomainControllersHealth.ps1");
            var result = await _powerShell.RunScriptFileAsync(path, Array.Empty<string>());
            if (!result.Success) throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StandardError) ? $"PowerShell zakończył działanie kodem {result.ExitCode}." : result.StandardError.Trim());
            using var doc = JsonDocument.Parse(result.StandardOutput);
            var list = doc.RootElement.TryGetProperty("DomainControllers", out var dcs)
                ? JsonSerializer.Deserialize<List<DomainControllerHealthItem>>(dcs.GetRawText(), AdminPanelJson.Options) ?? []
                : [];
            Controllers.ReplaceAll(list);
            DhcpStatus = doc.RootElement.TryGetProperty("DhcpStatus", out var dhcp) ? "DHCP: " + dhcp.GetString() : "DHCP: brak danych";
            DhcpServers.ReplaceAll(doc.RootElement.TryGetProperty("DhcpServers", out var servers)
                ? JsonSerializer.Deserialize<List<DhcpServerHealthItem>>(servers.GetRawText(), AdminPanelJson.Options) ?? []
                : []);
            WarningCount = list.Count(x => x.HasWarning);
            StatusText = $"Kontrola zakończona: {list.Count} kontrolerów domeny; {WarningCount} wymaga uwagi. Jest to odczyt na żądanie.";
        }
        catch (Exception ex) { StatusText = "Kontrola kondycji domeny nie powiodła się: " + ex.Message; }
        finally { IsBusy = false; }
    }
}
