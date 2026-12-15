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

    public bool HasWarning => ReplicationStatus != "OK" ||
        TimeStatus.Contains("Brak", StringComparison.OrdinalIgnoreCase) ||
        TimeStatus.Contains("Błąd", StringComparison.OrdinalIgnoreCase) ||
        CoreServicesStatus != "Wszystkie działają" || DnsStatus != "OK" || WinRmStatus != "Dostępny";
}

public partial class InfrastructureHealthViewModel : ObservableObject
{
    private readonly PowerShellRunner _powerShell;
    private readonly TaskQueueService _taskQueue;
    private CancellationTokenSource? _scanCts;
    public RangeObservableCollection<DomainControllerHealthItem> Controllers { get; } = [];
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Kontrola kontrolerów domeny, replikacji, czasu i usług krytycznych.";
    [ObservableProperty] private int warningCount;
    [ObservableProperty] private string dhcpStatus = "DHCP: nie sprawdzono";
    public RangeObservableCollection<DhcpServerHealthItem> DhcpServers { get; } = [];
    public IRelayCommand CancelRefreshCommand { get; }

    public InfrastructureHealthViewModel(PowerShellRunner powerShell, TaskQueueService taskQueue)
    {
        _powerShell = powerShell;
        _taskQueue = taskQueue;
        CancelRefreshCommand = new RelayCommand(() => _scanCts?.Cancel(), () => IsBusy);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        _scanCts = new CancellationTokenSource();
        IsBusy = true;
        CancelRefreshCommand.NotifyCanExecuteChanged();
        StatusText = "Sprawdzanie kontrolerów domeny…";
        try
        {
            await _taskQueue.EnqueueAndWaitAsync("Kondycja infrastruktury", "Kontrola kontrolerów domeny", "Kontrolery domeny",
                async (taskId, queueToken) =>
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(queueToken, _scanCts.Token);
                    timeout.CancelAfter(TimeSpan.FromMinutes(5));
                    await _taskQueue.UpdateProgressAsync(taskId, 10, "Kontrola DC, DNS, WinRM, usług i NTP.");
                    var path = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-DomainControllersHealth.ps1");
                    if (!File.Exists(path))
                        throw new FileNotFoundException("Nie znaleziono skryptu kontroli kontrolerów domeny.", path);
                    var result = await _powerShell.RunScriptFileAsync(path, Array.Empty<string>(), timeout.Token);
                    if (!result.Success)
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StandardError)
                            ? $"PowerShell zakończył działanie kodem {result.ExitCode}." : result.StandardError.Trim());
                    using var doc = JsonDocument.Parse(result.StandardOutput);
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("DomainControllers", out var dcs))
                        throw new InvalidDataException("Skrypt nie zwrócił wymaganej sekcji DomainControllers.");
                    var list = DeserializeArrayOrSingle<DomainControllerHealthItem>(dcs);
                    Controllers.ReplaceAll(list);
                    DhcpStatus = root.TryGetProperty("DhcpStatus", out var dhcp) && dhcp.ValueKind == JsonValueKind.String
                        ? "DHCP: " + dhcp.GetString() : "DHCP: brak danych";
                    DhcpServers.ReplaceAll(root.TryGetProperty("DhcpServers", out var servers)
                        ? DeserializeArrayOrSingle<DhcpServerHealthItem>(servers) : []);
                    WarningCount = list.Count(x => x.HasWarning);
                    StatusText = list.Count == 0
                        ? "Skrypt wykonał się poprawnie, ale nie zwrócił żadnego kontrolera domeny. Sprawdź moduł RSAT Active Directory i dostęp do domeny."
                        : $"Kontrola zakończona: {list.Count} kontrolerów domeny; {WarningCount} wymaga uwagi. Jest to odczyt na żądanie.";
                    await _taskQueue.UpdateProgressAsync(taskId, 100, "Kontrola zakończona.");
                });
        }
        catch (OperationCanceledException) { StatusText = "Kontrola kondycji domeny została anulowana lub przekroczyła limit 5 minut."; }
        catch (Exception ex)
        {
            Controllers.Clear();
            DhcpServers.Clear();
            WarningCount = 0;
            StatusText = "Kontrola kondycji domeny nie powiodła się: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
            _scanCts.Dispose();
            _scanCts = null;
            CancelRefreshCommand.NotifyCanExecuteChanged();
        }
    }

    private static List<T> DeserializeArrayOrSingle<T>(JsonElement element)
    {
        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return [];
        if (element.ValueKind == JsonValueKind.Array)
            return JsonSerializer.Deserialize<List<T>>(element.GetRawText(), AdminPanelJson.Options) ?? [];
        if (element.ValueKind == JsonValueKind.Object)
        {
            var item = JsonSerializer.Deserialize<T>(element.GetRawText(), AdminPanelJson.Options);
            return item is null ? [] : [item];
        }
        throw new InvalidDataException($"Nieoczekiwany format danych JSON: {element.ValueKind}.");
    }
}
