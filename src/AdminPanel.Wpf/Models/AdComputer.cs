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
}

public sealed class AdDirectorySnapshot
{
    public string Domain { get; init; } = string.Empty;
    public string DomainController { get; init; } = string.Empty;
    public List<AdComputer> Computers { get; init; } = [];
}
