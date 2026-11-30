namespace AdminPanel.Models;

public sealed class AdGroup
{
    public string Name { get; init; } = string.Empty;
    public string SamAccountName { get; init; } = string.Empty;
    public string DistinguishedName { get; init; } = string.Empty;
    public string GroupCategory { get; init; } = string.Empty;
    public string GroupScope { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public int MemberCount { get; init; }
    public string DisplayName => $"{Name} ({GroupScope}; członków: {MemberCount})";
}

public sealed class AdGroupSearchResult
{
    public List<AdGroup> Groups { get; init; } = [];
}
