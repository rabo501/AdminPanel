namespace AdminPanel.Models;

public sealed class GpoInventorySnapshot
{
    public string Domain { get; init; } = string.Empty;
    public string DomainController { get; init; } = string.Empty;
    public string GeneratedAt { get; init; } = string.Empty;
    public List<GpoSummary> Gpos { get; init; } = [];
    public List<GpoLinkInfo> Links { get; init; } = [];
    public List<string> Warnings { get; init; } = [];
}

public sealed class GpoSummary
{
    public string DisplayName { get; init; } = string.Empty;
    public string Id { get; init; } = string.Empty;
    public string GpoStatus { get; init; } = string.Empty;
    public string Owner { get; init; } = string.Empty;
    public string CreationTime { get; init; } = string.Empty;
    public string ModificationTime { get; init; } = string.Empty;
    public string WmiFilter { get; init; } = string.Empty;
    public int UserVersion { get; init; }
    public int ComputerVersion { get; init; }
}

public sealed class GpoLinkInfo
{
    public string Target { get; init; } = string.Empty;
    public string GpoName { get; init; } = string.Empty;
    public string GpoId { get; init; } = string.Empty;
    public bool Enabled { get; init; }
    public bool Enforced { get; init; }
    public int Order { get; init; }
}
