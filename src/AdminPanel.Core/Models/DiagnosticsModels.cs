namespace AdminPanel.Models;

public sealed class RemoteEventLogResult
{
    public string ComputerName { get; init; } = string.Empty;
    public string LogName { get; init; } = string.Empty;
    public string TimeCreated { get; init; } = string.Empty;
    public string Level { get; init; } = string.Empty;
    public string Provider { get; init; } = string.Empty;
    public int EventId { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class NetworkDiagnosticResult
{
    public string ComputerName { get; init; } = string.Empty;
    public string ResolvedAddress { get; init; } = string.Empty;
    public bool DnsSucceeded { get; init; }
    public bool PingSucceeded { get; init; }
    public double? RoundTripMs { get; init; }
    public bool WinRmHttp { get; init; }
    public bool WinRmHttps { get; init; }
    public List<NetworkPortResult> Ports { get; init; } = [];
    public string ErrorMessage { get; init; } = string.Empty;
    public string DnsStatus => DnsSucceeded ? "OK" : "Błąd";
    public string PingStatus => PingSucceeded ? "Odpowiada" : "Brak odpowiedzi";
    public string WinRmHttpStatus => WinRmHttp ? "Dostępny" : "Niedostępny";
    public string WinRmHttpsStatus => WinRmHttps ? "Dostępny" : "Niedostępny";
    public string OverallStatus => !DnsSucceeded ? "Problem z DNS" : !PingSucceeded && !Ports.Any(x => x.Open) ? "Brak odpowiedzi hosta (ICMP/TCP)" : "Diagnostyka zakończona";
}

public sealed class NetworkPortResult
{
    public int Port { get; init; }
    public bool Open { get; init; }
    public string Service { get; init; } = string.Empty;
    public string Status => Open ? "Dostępny" : "Zamknięty / filtrowany";
}
