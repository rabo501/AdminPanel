namespace AdminPanel.Models;

public sealed class AdUser
{
    public string Name { get; init; } = string.Empty;
    public string AdDisplayName { get; init; } = string.Empty;
    public string SamAccountName { get; init; } = string.Empty;
    public string UserPrincipalName { get; init; } = string.Empty;
    public string DistinguishedName { get; init; } = string.Empty;
    public string DisplayName => $"{Name} — {DistinguishedName}";
    public string EmailAddress { get; init; } = string.Empty;
    public string Department { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Office { get; init; } = string.Empty;
    public string OfficePhone { get; init; } = string.Empty;
    public string Company { get; init; } = string.Empty;
    public string StreetAddress { get; init; } = string.Empty;
    public string City { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public string PostalCode { get; init; } = string.Empty;
    public string Country { get; init; } = string.Empty;
    public bool Enabled { get; init; }
    public bool LockedOut { get; init; }
    public bool PasswordExpired { get; init; }
    public bool PasswordNeverExpires { get; init; }
    public string PasswordLastSet { get; init; } = string.Empty;
    public string LastLogonDate { get; init; } = string.Empty;
    public string AccountExpirationDate { get; init; } = string.Empty;
    public string WhenCreated { get; init; } = string.Empty;
    public List<string> Groups { get; init; } = [];

    public string AccountStatus => !Enabled
        ? (LockedOut ? "Wyłączone / zablokowane" : "Wyłączone")
        : LockedOut ? "Zablokowane" : "Aktywne";
    public string PasswordLastSetDisplay => FormatDate(PasswordLastSet, "Nieustawione");
    public string LastLogonDateDisplay => FormatDate(LastLogonDate, "Brak danych");
    public string AccountExpirationDateDisplay => FormatDate(AccountExpirationDate, "Bezterminowo");
    public string WhenCreatedDisplay => FormatDate(WhenCreated, "Brak danych");

    private static string FormatDate(string value, string emptyText)
    {
        if (string.IsNullOrWhiteSpace(value))
            return emptyText;

        return DateTimeOffset.TryParse(
            value,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeLocal,
            out var parsed)
            ? parsed.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
            : value;
    }
    public string OrganizationalUnit
    {
        get
        {
            var parts = DistinguishedName.Split(',');
            return string.Join(",", parts.Where(x => x.StartsWith("OU=", StringComparison.OrdinalIgnoreCase)));
        }
    }
}

public sealed class AdOrganizationalUnit
{
    public string Name { get; init; } = string.Empty;
    public string DistinguishedName { get; init; } = string.Empty;
    public string DisplayName => $"{Name} — {DistinguishedName}";
    public override string ToString() => DisplayName;
}

public sealed class AdUserDirectorySnapshot
{
    public string Domain { get; init; } = string.Empty;
    public string DomainController { get; init; } = string.Empty;
    public List<AdUser> Users { get; init; } = [];
    public List<AdOrganizationalUnit> OrganizationalUnits { get; init; } = [];
}
