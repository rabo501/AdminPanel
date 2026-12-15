using System.Globalization;
using System.Text.Json.Serialization;
using AdminPanel.Services;

namespace AdminPanel.Models;

public sealed class AdUser
{
    private DateTimeOffset? _lastLogonParsed;
    private bool _lastLogonParsedReady;
    private DateTimeOffset? _accountExpirationParsed;
    private bool _accountExpirationParsedReady;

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

    [JsonIgnore]
    public DateTimeOffset? LastLogonParsed
    {
        get
        {
            if (!_lastLogonParsedReady)
            {
                _lastLogonParsed = ParseDate(LastLogonDate);
                _lastLogonParsedReady = true;
            }
            return _lastLogonParsed;
        }
    }

    [JsonIgnore]
    public DateTimeOffset? AccountExpirationParsed
    {
        get
        {
            if (!_accountExpirationParsedReady)
            {
                _accountExpirationParsed = ParseDate(AccountExpirationDate);
                _accountExpirationParsedReady = true;
            }
            return _accountExpirationParsed;
        }
    }

    public string AccountStatus => !Enabled
        ? (LockedOut ? "Wyłączone / zablokowane" : "Wyłączone")
        : LockedOut ? "Zablokowane" : "Aktywne";

    public string PasswordLastSetDisplay => FormatDate(PasswordLastSet, "Nieustawione");
    public string LastLogonDateDisplay => LastLogonParsed is { } parsed
        ? parsed.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
        : string.IsNullOrWhiteSpace(LastLogonDate) ? "Brak danych" : LastLogonDate;
    public string AccountExpirationDateDisplay => AccountExpirationParsed is { } parsed
        ? parsed.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
        : string.IsNullOrWhiteSpace(AccountExpirationDate) ? "Bezterminowo" : AccountExpirationDate;
    public string WhenCreatedDisplay => FormatDate(WhenCreated, "Brak danych");

    private static DateTimeOffset? ParseDate(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal,
            out var parsed)
            ? parsed
            : null;
    }

    private static string FormatDate(string value, string emptyText)
    {
        if (string.IsNullOrWhiteSpace(value))
            return emptyText;

        return ParseDate(value) is { } parsed
            ? parsed.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
            : value;
    }

    public string OrganizationalUnit => InputValidation.ExtractOuPathDisplay(DistinguishedName);
    public string ParentDistinguishedName => InputValidation.GetParentDistinguishedName(DistinguishedName);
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
