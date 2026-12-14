using System.DirectoryServices;
using System.DirectoryServices.ActiveDirectory;
using System.Runtime.Versioning;
using System.Text;
using AdminPanel.Models;

namespace AdminPanel.Services;

/// <summary>
/// Natywny odczyt Active Directory w C# przez System.DirectoryServices (DirectorySearcher)
/// bez uruchamiania procesu powershell.exe i modułu ActiveDirectory.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class LdapDirectoryReader
{
    private const int UfAccountDisable = 0x0002;
    private const int UfLockout = 0x0010;
    private const int UfDontExpirePassword = 0x10000;
    private const int UfPasswordExpired = 0x800000;

    public static Task<AdDirectorySnapshot> GetComputersAsync(
        string domainController,
        string searchBase,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (domainDns, dcHost, defaultNamingContext) = ResolveDomainContext(domainController);
            var rootPath = BuildLdapPath(domainController, string.IsNullOrWhiteSpace(searchBase) ? defaultNamingContext : searchBase);

            using var root = new DirectoryEntry(rootPath);
            using var searcher = new DirectorySearcher(root)
            {
                Filter = "(objectCategory=computer)",
                PageSize = 500,
                SearchScope = SearchScope.Subtree
            };
            searcher.PropertiesToLoad.AddRange(
            [
                "name", "dNSHostName", "operatingSystem", "operatingSystemVersion",
                "distinguishedName", "userAccountControl", "lastLogonTimestamp"
            ]);

            var computers = new List<AdComputer>();
            using var results = searcher.FindAll();
            foreach (SearchResult entry in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var uac = GetInt(entry, "userAccountControl");
                computers.Add(new AdComputer
                {
                    Name = GetString(entry, "name"),
                    DnsHostName = GetString(entry, "dNSHostName"),
                    OperatingSystem = GetString(entry, "operatingSystem"),
                    OperatingSystemVersion = GetString(entry, "operatingSystemVersion"),
                    DistinguishedName = GetString(entry, "distinguishedName"),
                    Enabled = (uac & UfAccountDisable) == 0,
                    LastLogonDate = FormatFileTime(GetLong(entry, "lastLogonTimestamp"))
                });
            }

            computers.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return new AdDirectorySnapshot
            {
                Domain = domainDns,
                DomainController = dcHost,
                Computers = computers
            };
        }, cancellationToken);
    }

    public static Task<AdUserDirectorySnapshot> GetUsersAsync(
        string domainController,
        string searchBase,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (domainDns, dcHost, defaultNamingContext) = ResolveDomainContext(domainController);
            var rootPath = BuildLdapPath(domainController, string.IsNullOrWhiteSpace(searchBase) ? defaultNamingContext : searchBase);

            using var root = new DirectoryEntry(rootPath);
            using var userSearcher = new DirectorySearcher(root)
            {
                Filter = "(&(objectCategory=person)(objectClass=user))",
                PageSize = 500,
                SearchScope = SearchScope.Subtree
            };
            userSearcher.PropertiesToLoad.AddRange(
            [
                "name", "displayName", "sAMAccountName", "userPrincipalName", "distinguishedName",
                "mail", "department", "title", "description", "physicalDeliveryOfficeName",
                "telephoneNumber", "company", "streetAddress", "l", "st", "postalCode", "co",
                "userAccountControl", "msDS-User-Account-Control-Computed", "lockoutTime",
                "pwdLastSet", "lastLogonTimestamp", "accountExpires", "whenCreated", "memberOf"
            ]);

            var users = new List<AdUser>();
            using (var userResults = userSearcher.FindAll())
            {
                foreach (SearchResult entry in userResults)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var uac = GetInt(entry, "userAccountControl");
                    var computedUac = GetInt(entry, "msDS-User-Account-Control-Computed");
                    var lockoutTime = GetLong(entry, "lockoutTime");
                    var pwdLastSet = GetLong(entry, "pwdLastSet");
                    var neverExpires = (uac & UfDontExpirePassword) != 0;

                    var groups = new List<string>();
                    if (entry.Properties.Contains("memberOf"))
                    {
                        foreach (var raw in entry.Properties["memberOf"])
                        {
                            if (raw is string dn)
                                groups.Add(ExtractCnFromDn(dn));
                        }
                    }

                    users.Add(new AdUser
                    {
                        Name = GetString(entry, "name"),
                        AdDisplayName = GetString(entry, "displayName"),
                        SamAccountName = GetString(entry, "sAMAccountName"),
                        UserPrincipalName = GetString(entry, "userPrincipalName"),
                        DistinguishedName = GetString(entry, "distinguishedName"),
                        EmailAddress = GetString(entry, "mail"),
                        Department = GetString(entry, "department"),
                        Title = GetString(entry, "title"),
                        Description = GetString(entry, "description"),
                        Office = GetString(entry, "physicalDeliveryOfficeName"),
                        OfficePhone = GetString(entry, "telephoneNumber"),
                        Company = GetString(entry, "company"),
                        StreetAddress = GetString(entry, "streetAddress"),
                        City = GetString(entry, "l"),
                        State = GetString(entry, "st"),
                        PostalCode = GetString(entry, "postalCode"),
                        Country = GetString(entry, "co"),
                        Enabled = (uac & UfAccountDisable) == 0,
                        LockedOut = (computedUac & UfLockout) != 0 || lockoutTime > 0,
                        PasswordExpired = (computedUac & UfPasswordExpired) != 0 || (!neverExpires && pwdLastSet == 0),
                        PasswordNeverExpires = neverExpires,
                        PasswordLastSet = FormatFileTime(pwdLastSet),
                        LastLogonDate = FormatFileTime(GetLong(entry, "lastLogonTimestamp")),
                        AccountExpirationDate = FormatAccountExpires(GetLong(entry, "accountExpires")),
                        WhenCreated = FormatDateTime(entry, "whenCreated"),
                        Groups = groups
                    });
                }
            }
            users.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

            using var ouSearcher = new DirectorySearcher(root)
            {
                Filter = "(objectCategory=organizationalUnit)",
                PageSize = 500,
                SearchScope = SearchScope.Subtree
            };
            ouSearcher.PropertiesToLoad.AddRange(["name", "ou", "distinguishedName"]);

            var ous = new List<AdOrganizationalUnit>();
            using (var ouResults = ouSearcher.FindAll())
            {
                foreach (SearchResult entry in ouResults)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var name = GetString(entry, "name");
                    if (string.IsNullOrWhiteSpace(name))
                        name = GetString(entry, "ou");
                    ous.Add(new AdOrganizationalUnit
                    {
                        Name = name,
                        DistinguishedName = GetString(entry, "distinguishedName")
                    });
                }
            }
            ous.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

            return new AdUserDirectorySnapshot
            {
                Domain = domainDns,
                DomainController = dcHost,
                Users = users,
                OrganizationalUnits = ous
            };
        }, cancellationToken);
    }

    public static Task<IReadOnlyList<AdGroup>> SearchGroupsAsync(
        string searchText,
        string domainController,
        string searchBase,
        CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<AdGroup>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (_, _, defaultNamingContext) = ResolveDomainContext(domainController);
            var rootPath = BuildLdapPath(domainController, string.IsNullOrWhiteSpace(searchBase) ? defaultNamingContext : searchBase);
            var escaped = EscapeLdapFilterValue(searchText.Trim());

            using var root = new DirectoryEntry(rootPath);
            using var searcher = new DirectorySearcher(root)
            {
                Filter = $"(&(objectCategory=group)(|(cn=*{escaped}*)(sAMAccountName=*{escaped}*)(description=*{escaped}*)))",
                PageSize = 200,
                SizeLimit = 200,
                SearchScope = SearchScope.Subtree
            };
            searcher.PropertiesToLoad.AddRange(["name", "sAMAccountName", "distinguishedName", "groupType", "description", "member"]);

            var groups = new List<AdGroup>();
            using var results = searcher.FindAll();
            foreach (SearchResult entry in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var groupType = GetInt(entry, "groupType");
                var isSecurity = (groupType & unchecked((int)0x80000000)) != 0;
                var scope = (groupType & 0x02) != 0 ? "Global"
                    : (groupType & 0x04) != 0 ? "DomainLocal"
                    : (groupType & 0x08) != 0 ? "Universal"
                    : string.Empty;
                var memberCount = entry.Properties.Contains("member") ? entry.Properties["member"].Count : 0;

                groups.Add(new AdGroup
                {
                    Name = GetString(entry, "name"),
                    SamAccountName = GetString(entry, "sAMAccountName"),
                    DistinguishedName = GetString(entry, "distinguishedName"),
                    GroupCategory = isSecurity ? "Security" : "Distribution",
                    GroupScope = scope,
                    Description = GetString(entry, "description"),
                    MemberCount = memberCount
                });
            }

            groups.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return groups;
        }, cancellationToken);
    }

    public static Task<string> ExecuteComputerActionAsync(
        string action, string computerName, string targetOu,
        string domainController, string searchBase, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (_, _, defaultNamingContext) = ResolveDomainContext(domainController);
            var baseDn = string.IsNullOrWhiteSpace(searchBase) ? defaultNamingContext : searchBase;
            using var root = new DirectoryEntry(BuildLdapPath(domainController, baseDn));
            var escaped = EscapeLdapFilterValue(computerName.Trim());
            using var searcher = new DirectorySearcher(root)
            {
                Filter = $"(&(objectCategory=computer)(|(name={escaped})(sAMAccountName={escaped}$)))",
                SearchScope = SearchScope.Subtree,
                SizeLimit = 2
            };
            searcher.PropertiesToLoad.Add("distinguishedName");
            using var results = searcher.FindAll();
            if (results.Count == 0)
                throw new InvalidOperationException($"Nie znaleziono konta komputera {computerName} w Active Directory.");

            var dn = GetString(results[0], "distinguishedName");
            using var computer = new DirectoryEntry(BuildLdapPath(domainController, dn));
            computer.RefreshCache(["userAccountControl"]);

            switch (action)
            {
                case "Enable":
                case "Disable":
                    var uac = Convert.ToInt32(computer.Properties["userAccountControl"].Value,
                        System.Globalization.CultureInfo.InvariantCulture);
                    uac = action == "Enable" ? uac & ~UfAccountDisable : uac | UfAccountDisable;
                    computer.Properties["userAccountControl"].Value = uac;
                    computer.CommitChanges();
                    return action == "Enable"
                        ? $"Włączono konto komputera {computerName} w Active Directory."
                        : $"Wyłączono konto komputera {computerName} w Active Directory.";

                case "Move":
                    if (string.IsNullOrWhiteSpace(targetOu))
                        throw new ArgumentException("Nie wskazano docelowej jednostki OU.", nameof(targetOu));
                    using (var destination = new DirectoryEntry(BuildLdapPath(domainController, targetOu)))
                    {
                        computer.MoveTo(destination);
                        computer.CommitChanges();
                    }
                    return $"Przeniesiono komputer {computerName} do OU: {targetOu}.";

                case "Delete":
                    using (var parent = computer.Parent)
                    {
                        parent.Children.Remove(computer);
                        parent.CommitChanges();
                    }
                    return $"Usunięto obiekt komputera {computerName} z Active Directory.";

                default:
                    throw new ArgumentOutOfRangeException(nameof(action), "Niedozwolona operacja na komputerze AD.");
            }
        }, cancellationToken);
    }

    public static Task<ComputerRecoveryInfo> GetBitLockerRecoveryInfoAsync(
        string computerName, string domainController, string searchBase, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (_, _, defaultNamingContext) = ResolveDomainContext(domainController);
            var baseDn = string.IsNullOrWhiteSpace(searchBase) ? defaultNamingContext : searchBase;
            using var domainRoot = new DirectoryEntry(BuildLdapPath(domainController, baseDn));
            var escaped = EscapeLdapFilterValue(computerName.Trim());
            using var computerSearcher = new DirectorySearcher(domainRoot)
            {
                Filter = $"(&(objectCategory=computer)(|(name={escaped})(sAMAccountName={escaped}$)))",
                SearchScope = SearchScope.Subtree,
                SizeLimit = 2
            };
            computerSearcher.PropertiesToLoad.Add("distinguishedName");
            computerSearcher.PropertiesToLoad.Add("name");
            using var computerResults = computerSearcher.FindAll();
            if (computerResults.Count == 0)
                throw new InvalidOperationException($"Nie znaleziono konta komputera {computerName} w Active Directory.");

            var computerDn = GetString(computerResults[0], "distinguishedName");
            var resolvedName = GetString(computerResults[0], "name");
            using var computerEntry = new DirectoryEntry(BuildLdapPath(domainController, computerDn));
            using var recoverySearcher = new DirectorySearcher(computerEntry)
            {
                Filter = "(objectClass=msFVE-RecoveryInformation)",
                SearchScope = SearchScope.Subtree,
                PageSize = 100
            };
            recoverySearcher.PropertiesToLoad.AddRange([
                "msFVE-RecoveryPassword", "msFVE-VolumeGuid", "whenCreated"
            ]);

            var keys = new List<BitLockerRecoveryKey>();
            using var recoveryResults = recoverySearcher.FindAll();
            foreach (SearchResult entry in recoveryResults)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var recoveryPassword = GetString(entry, "msFVE-RecoveryPassword");
                if (string.IsNullOrWhiteSpace(recoveryPassword))
                    continue;

                keys.Add(new BitLockerRecoveryKey
                {
                    Created = FormatDateTime(entry, "whenCreated"),
                    VolumeId = GetString(entry, "msFVE-VolumeGuid"),
                    RecoveryPassword = recoveryPassword
                });
            }

            keys.Sort((a, b) => string.Compare(b.Created, a.Created, StringComparison.OrdinalIgnoreCase));
            var summary = keys.Count == 0
                ? $"Nie znaleziono kluczy odzyskiwania BitLocker dla {resolvedName}."
                : $"Odczytano {keys.Count} kluczy odzyskiwania BitLocker dla {resolvedName}.";
            return new ComputerRecoveryInfo
            {
                ComputerName = resolvedName,
                BitLockerSummary = summary,
                BitLockerKeys = keys
            };
        }, cancellationToken);
    }

    public static Task<IReadOnlyList<LapsComputerStatus>> GetLapsStatusesAsync(
        string domainController, string searchBase, CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<LapsComputerStatus>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (_, _, defaultNamingContext) = ResolveDomainContext(domainController);
            var baseDn = string.IsNullOrWhiteSpace(searchBase) ? defaultNamingContext : searchBase;
            using var root = new DirectoryEntry(BuildLdapPath(domainController, baseDn));
            using var searcher = new DirectorySearcher(root)
            {
                Filter = "(&(objectCategory=computer)(!(userAccountControl:1.2.840.113556.1.4.803:=2)))",
                PageSize = 500,
                SearchScope = SearchScope.Subtree
            };
            searcher.PropertiesToLoad.AddRange([
                "name", "distinguishedName", "msLAPS-PasswordExpirationTime",
                "ms-Mcs-AdmPwdExpirationTime"
            ]);

            var now = DateTime.Now;
            var rows = new List<LapsComputerStatus>();
            using var results = searcher.FindAll();
            foreach (SearchResult entry in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var modern = GetLong(entry, "msLAPS-PasswordExpirationTime");
                var legacy = GetLong(entry, "ms-Mcs-AdmPwdExpirationTime");
                var ticks = modern > 0 ? modern : legacy;
                DateTime? expiration = null;
                if (ticks > 0 && ticks < DateTime.MaxValue.ToFileTimeUtc())
                {
                    try { expiration = DateTime.FromFileTimeUtc(ticks).ToLocalTime(); }
                    catch (ArgumentOutOfRangeException) { }
                }

                var type = modern > 0 ? "Windows LAPS" : legacy > 0 ? "Legacy LAPS" : "Brak danych LAPS";
                var status = expiration is null ? "Brak danych"
                    : expiration <= now ? "Wygasło"
                    : expiration <= now.AddDays(7) ? "Wkrótce wygasa" : "Aktualne";
                rows.Add(new LapsComputerStatus
                {
                    ComputerName = GetString(entry, "name"),
                    DistinguishedName = GetString(entry, "distinguishedName"),
                    LapsType = type,
                    ExpirationDate = expiration?.ToString("o") ?? string.Empty,
                    Status = status
                });
            }

            rows.Sort((a, b) => string.Compare(a.ComputerName, b.ComputerName, StringComparison.OrdinalIgnoreCase));
            return rows;
        }, cancellationToken);
    }

    public static Task<LapsPasswordResult> RevealLapsPasswordAsync(
        string computerName, string domainController, string searchBase, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (_, _, defaultNamingContext) = ResolveDomainContext(domainController);
            var baseDn = string.IsNullOrWhiteSpace(searchBase) ? defaultNamingContext : searchBase;
            using var root = new DirectoryEntry(BuildLdapPath(domainController, baseDn));
            var escaped = EscapeLdapFilterValue(computerName.Trim());
            using var searcher = new DirectorySearcher(root)
            {
                Filter = $"(&(objectCategory=computer)(|(name={escaped})(sAMAccountName={escaped}$)))",
                SearchScope = SearchScope.Subtree,
                SizeLimit = 2
            };
            searcher.PropertiesToLoad.AddRange([
                "name", "msLAPS-Password", "ms-Mcs-AdmPwd",
                "msLAPS-PasswordExpirationTime", "ms-Mcs-AdmPwdExpirationTime"
            ]);
            using var results = searcher.FindAll();
            if (results.Count == 0)
                throw new InvalidOperationException($"Nie znaleziono konta komputera {computerName} w Active Directory.");
            var entry = results[0];
            var account = "Administrator";
            var password = string.Empty;
            var expirationTicks = GetLong(entry, "msLAPS-PasswordExpirationTime");
            if (entry.Properties.Contains("msLAPS-Password") && entry.Properties["msLAPS-Password"].Count > 0)
            {
                var json = entry.Properties["msLAPS-Password"][0]?.ToString();
                if (!string.IsNullOrWhiteSpace(json))
                {
                    using var document = System.Text.Json.JsonDocument.Parse(json);
                    var payload = document.RootElement;
                    if (payload.TryGetProperty("p", out var passwordNode))
                        password = passwordNode.GetString() ?? string.Empty;
                    if (payload.TryGetProperty("n", out var accountNode))
                        account = accountNode.GetString() ?? account;
                    if (payload.TryGetProperty("t", out var timeNode) && timeNode.ValueKind == System.Text.Json.JsonValueKind.String &&
                        long.TryParse(timeNode.GetString(), out var payloadTicks))
                        expirationTicks = payloadTicks;
                }
            }

            if (string.IsNullOrWhiteSpace(password) && entry.Properties.Contains("ms-Mcs-AdmPwd") && entry.Properties["ms-Mcs-AdmPwd"].Count > 0)
            {
                password = entry.Properties["ms-Mcs-AdmPwd"][0]?.ToString() ?? string.Empty;
                var legacyTicks = GetLong(entry, "ms-Mcs-AdmPwdExpirationTime");
                if (legacyTicks > 0) expirationTicks = legacyTicks;
            }

            if (string.IsNullOrWhiteSpace(password))
                throw new InvalidOperationException(
                    "LDAP nie zwrócił jawnego hasła LAPS. Sprawdź uprawnienia odczytu atrybutu msLAPS-Password / ms-Mcs-AdmPwd. " +
                    "Hasła Windows LAPS przechowywane wyłącznie w postaci zaszyfrowanej wymagają obsługi odszyfrowania przez moduł LAPS.");

            var expiration = expirationTicks > 0 && expirationTicks < DateTime.MaxValue.ToFileTimeUtc()
                ? DateTime.FromFileTimeUtc(expirationTicks).ToLocalTime().ToString("o")
                : string.Empty;
            return new LapsPasswordResult
            {
                ComputerName = GetString(entry, "name"),
                Account = account,
                Password = password,
                ExpirationDate = expiration
            };
        }, cancellationToken);
    }

    internal static string EscapeLdapFilterValue(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\5c"); break;
                case '*': sb.Append("\\2a"); break;
                case '(': sb.Append("\\28"); break;
                case ')': sb.Append("\\29"); break;
                case '\0': sb.Append("\\00"); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

    private static (string DomainDns, string DcHost, string DefaultNamingContext) ResolveDomainContext(string domainController)
    {
        var rootDsePath = string.IsNullOrWhiteSpace(domainController)
            ? "LDAP://RootDSE"
            : $"LDAP://{domainController}/RootDSE";
        using var rootDse = new DirectoryEntry(rootDsePath);
        var defaultNc = rootDse.Properties["defaultNamingContext"].Value?.ToString() ?? string.Empty;
        var dcHost = rootDse.Properties["dnsHostName"].Value?.ToString() ?? domainController;

        string domainDns;
        try
        {
            domainDns = Domain.GetCurrentDomain().Name;
        }
        catch
        {
            domainDns = string.Join(".",
                InputValidation.SplitDistinguishedName(defaultNc)
                    .Where(p => p.StartsWith("DC=", StringComparison.OrdinalIgnoreCase))
                    .Select(p => p[3..]));
        }

        return (domainDns, dcHost, defaultNc);
    }

    private static string BuildLdapPath(string domainController, string namingContext) =>
        string.IsNullOrWhiteSpace(domainController)
            ? $"LDAP://{namingContext}"
            : $"LDAP://{domainController}/{namingContext}";

    private static string GetString(SearchResult result, string property)
    {
        if (!result.Properties.Contains(property) || result.Properties[property].Count == 0)
            return string.Empty;
        return result.Properties[property][0]?.ToString() ?? string.Empty;
    }

    private static int GetInt(SearchResult result, string property)
    {
        if (!result.Properties.Contains(property) || result.Properties[property].Count == 0)
            return 0;
        return result.Properties[property][0] switch
        {
            int i => i,
            long l => unchecked((int)l),
            _ => int.TryParse(result.Properties[property][0]?.ToString(), out var parsed) ? parsed : 0
        };
    }

    private static long GetLong(SearchResult result, string property)
    {
        if (!result.Properties.Contains(property) || result.Properties[property].Count == 0)
            return 0;

        var raw = result.Properties[property][0];
        if (raw is long longValue) return longValue;
        if (raw is int intValue) return intValue;

        // Atrybuty AD typu LargeInteger bywają zwracane jako COM IADsLargeInteger,
        // a nie Int64. Odczyt HighPart/LowPart zapobiega zerowym datom LAPS/FILETIME.
        if (raw is not null)
        {
            try
            {
                var type = raw.GetType();
                var high = type.GetProperty("HighPart")?.GetValue(raw);
                var low = type.GetProperty("LowPart")?.GetValue(raw);
                if (high is not null && low is not null)
                {
                    var highPart = Convert.ToInt32(high, System.Globalization.CultureInfo.InvariantCulture);
                    var lowPart = Convert.ToInt32(low, System.Globalization.CultureInfo.InvariantCulture);
                    return ((long)highPart << 32) | (uint)lowPart;
                }
            }
            catch (Exception ex) when (ex is System.Reflection.TargetInvocationException or InvalidCastException or FormatException or OverflowException)
            {
                // Próbujemy jeszcze standardowej konwersji tekstowej poniżej.
            }
        }

        return long.TryParse(raw?.ToString(), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
    }

    private static string FormatFileTime(long fileTime)
    {
        if (fileTime <= 0 || fileTime >= DateTime.MaxValue.ToFileTimeUtc())
            return string.Empty;
        try
        {
            return DateTime.FromFileTimeUtc(fileTime).ToLocalTime().ToString("o");
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string FormatAccountExpires(long fileTime)
    {
        if (fileTime <= 0 || fileTime == long.MaxValue || fileTime >= DateTime.MaxValue.ToFileTimeUtc())
            return string.Empty;
        return FormatFileTime(fileTime);
    }

    private static string FormatDateTime(SearchResult result, string property)
    {
        if (!result.Properties.Contains(property) || result.Properties[property].Count == 0)
            return string.Empty;
        return result.Properties[property][0] is DateTime dt
            ? dt.ToLocalTime().ToString("o")
            : string.Empty;
    }

    private static string ExtractCnFromDn(string dn)
    {
        var parts = InputValidation.SplitDistinguishedName(dn);
        if (parts.Count > 0 && parts[0].StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
            return parts[0][3..].Replace("\\,", ",");
        return dn;
    }
}
