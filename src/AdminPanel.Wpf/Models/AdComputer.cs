using System.Globalization;

namespace AdminPanel.Models;

public sealed class AdComputer
{
    public string Name { get; init; } = string.Empty;
    public string DnsHostName { get; init; } = string.Empty;
    public string OperatingSystem { get; init; } = string.Empty;
    public string OperatingSystemVersion { get; init; } = string.Empty;
    public string DistinguishedName { get; init; } = string.Empty;
    public bool Enabled { get; init; }
    public string LastLogonDate { get; init; } = string.Empty;

    public bool IsServer => OperatingSystem.Contains("Server", StringComparison.OrdinalIgnoreCase);

    public string RoleLabel => IsServer ? "Serwer" : "Stacja robocza";

    public string OrganizationalUnit
    {
        get
        {
            if (string.IsNullOrWhiteSpace(DistinguishedName))
                return string.Empty;
            var parts = DistinguishedName.Split(',');
            return string.Join(",", parts.Where(x => x.StartsWith("OU=", StringComparison.OrdinalIgnoreCase)));
        }
    }

    public DateTimeOffset? LastLogonParsed =>
        DateTimeOffset.TryParse(LastLogonDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed)
            ? parsed
            : null;

    public string LastLogonDateDisplay => LastLogonParsed is { } dt
        ? dt.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
        : "Brak danych";

    public bool IsStale(int inactiveDays)
    {
        if (LastLogonParsed is not { } dt)
            return true;
        return (DateTimeOffset.Now - dt).TotalDays >= Math.Max(1, inactiveDays);
    }
}

public sealed class AdDirectorySnapshot
{
    public string Domain { get; init; } = string.Empty;
    public string DomainController { get; init; } = string.Empty;
    public List<AdComputer> Computers { get; init; } = [];
}

public sealed class ComputerRecoveryInfo
{
    public string ComputerName { get; init; } = string.Empty;
    public string BitLockerSummary { get; init; } = string.Empty;
    public List<BitLockerRecoveryKey> BitLockerKeys { get; init; } = [];
    public string LapsPassword { get; init; } = string.Empty;
    public string LapsAccount { get; init; } = string.Empty;
    public string LapsExpiration { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}

public sealed class BitLockerRecoveryKey
{
    public string Created { get; init; } = string.Empty;
    public string VolumeId { get; init; } = string.Empty;
    public string RecoveryPassword { get; init; } = string.Empty;
}
