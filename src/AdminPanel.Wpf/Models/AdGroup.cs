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

public sealed class AdGroupMember
{
    public string Name { get; init; } = string.Empty;
    public string SamAccountName { get; init; } = string.Empty;
    public string ObjectClass { get; init; } = string.Empty;
    public string DistinguishedName { get; init; } = string.Empty;
    public string StatusLabel { get; init; } = "—";
    public string EmailAddress { get; init; } = string.Empty;
    public bool Enabled { get; init; }
    public bool LockedOut { get; init; }
    public string LastLogonDate { get; init; } = string.Empty;
    public string LastLogonDateDisplay => DateTime.TryParse(LastLogonDate, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var value) ? value.ToLocalTime().ToString("dd.MM.yyyy") : "Brak danych";
}
    
public sealed class AdGroupMembersResult
{
    public string GroupName { get; init; } = string.Empty;
    public string DistinguishedName { get; init; } = string.Empty;
    public List<AdGroupMember> Members { get; init; } = [];
}

public sealed class CsvUserImportRow
{
    public string Name { get; set; } = string.Empty;
    public string SamAccountName { get; set; } = string.Empty;
    public string UserPrincipalName { get; set; } = string.Empty;
    public string EmailAddress { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ValidationStatus { get; set; } = "Gotowy";
    public bool CanImport { get; set; } = true;
}
