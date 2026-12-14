using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class NetworkDiagnosticsViewModel : ObservableObject
{
    private readonly NetworkDiagnosticsService _diagnostics;
    private readonly TaskQueueService _queue;

    [ObservableProperty] private string computerName = string.Empty;
    [ObservableProperty] private string portsCsv = "5985,5986,445,3389";
    [ObservableProperty] private NetworkDiagnosticResult? result;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "Wprowadź nazwę DNS lub adres IP komputera.";

    public NetworkDiagnosticsViewModel(NetworkDiagnosticsService diagnostics, TaskQueueService queue)
    {
        _diagnostics = diagnostics;
        _queue = queue;
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var ports = PortsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            NetworkDiagnosticResult? result = null;
            await _queue.EnqueueAndWaitAsync("Diagnostyka sieci",
                $"DNS, ICMP i TCP: {ComputerName}", ComputerName,
                async (id, ct) =>
                {
                    await _queue.UpdateProgressAsync(id, 5, "Test DNS, ping i portów TCP.");
                    result = await _diagnostics.TestAsync(ComputerName, ports, ct);
                    await _queue.UpdateProgressAsync(id, 100, "Diagnostyka zakończona.");
                });
            Result = result;
            StatusText = result is null ? "Brak wyniku." :
                $"{result.OverallStatus}. DNS: {(result.DnsSucceeded ? "OK" : "BŁĄD")}; ping: {(result.PingSucceeded ? "OK" : "brak odpowiedzi")}; WinRM HTTP: {(result.WinRmHttp ? "dostępny" : "niedostępny")}; WinRM HTTPS: {(result.WinRmHttps ? "dostępny" : "niedostępny")}.";
        }
        catch (OperationCanceledException) { StatusText = "Diagnostykę anulowano."; }
        catch (Exception ex) { Result = null; StatusText = "Diagnostyka nie powiodła się: " + ex.Message; }
        finally { IsBusy = false; }
    }
}
