namespace AdminPanel.Models;

public sealed class SecurityAuditSnapshot
{
    private readonly List<SecurityFinding> _findings = [];
    public string Domain { get; init; } = string.Empty;
    public string DomainController { get; init; } = string.Empty;
    public DateTime ScannedAt { get; init; }
    public int InactiveDays { get; init; }
    public List<SecurityFinding> Findings { get => _findings; init => _findings = value ?? []; }
    public int CriticalCount => Findings.Count(x => x.Severity == "Krytyczny");
    public int HighCount => Findings.Count(x => x.Severity == "Wysoki");
    public int MediumCount => Findings.Count(x => x.Severity == "Średni");
}

public sealed class SecurityFinding
{
    public string Severity { get; init; } = "Informacja";
    public string Category { get; init; } = string.Empty;
    public string Target { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Recommendation { get; init; } = string.Empty;
}

public sealed class LapsStatusSnapshot
{
    private readonly List<LapsComputerStatus> _computers = [];
    public List<LapsComputerStatus> Computers { get => _computers; init => _computers = value ?? []; }
    public DateTime ScannedAt { get; init; }
}

public sealed class LapsComputerStatus
{
    public string ComputerName { get; init; } = string.Empty;
    public string DistinguishedName { get; init; } = string.Empty;
    public string LapsType { get; init; } = string.Empty;
    public string ExpirationDate { get; init; } = string.Empty;
    public DateTime? ExpirationParsed => DateTime.TryParse(ExpirationDate,
        System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.AssumeLocal, out var value) ? value : null;
    public string ExpirationDateDisplay => ExpirationParsed?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "Brak danych";
    public string Status { get; init; } = string.Empty;
    public string Account { get; init; } = string.Empty;
}

public sealed class LapsPasswordResult
{
    public string ComputerName { get; init; } = string.Empty;
    public string Account { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string ExpirationDate { get; init; } = string.Empty;
    public string ExpirationDateDisplay => DateTime.TryParse(ExpirationDate, System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.AssumeLocal, out var value) ? value.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : "Brak danych";
}
