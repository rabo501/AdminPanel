[CmdletBinding()]
param(
    [int]$InactiveDays = 90,
    [string]$DomainController,
    [string]$SearchBase
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $common = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $common.Server = $DomainController }
    $domain = Get-ADDomain @common -ErrorAction Stop
    $now = Get-Date
    $cutoff = $now.AddDays(-[Math]::Max(14, $InactiveDays))
    $findings = New-Object System.Collections.Generic.List[object]

    $userParams = @{ Filter = '*'; Properties = @('Enabled','LastLogonDate','PasswordNeverExpires','PasswordNotRequired','DoesNotRequirePreAuth','adminCount','PasswordLastSet','TrustedForDelegation','TrustedToAuthForDelegation','msDS-AllowedToDelegateTo'); ErrorAction = 'Stop' }
    if ($common.ContainsKey('Server')) { $userParams.Server = $common.Server }
    if (-not [string]::IsNullOrWhiteSpace($SearchBase)) { $userParams.SearchBase = $SearchBase }
    $users = @(Get-ADUser @userParams)

    foreach ($u in $users) {
        if (-not $u.Enabled) { continue }
        if (-not $u.LastLogonDate -or $u.LastLogonDate -lt $cutoff) {
            $last = if ($u.LastLogonDate) { $u.LastLogonDate.ToString('yyyy-MM-dd') } else { 'nigdy/brak danych' }
            $findings.Add([pscustomobject]@{ Severity='Średni'; Category='Nieaktywne konto'; Target=$u.SamAccountName; Description="Aktywne konto nie logowało się od co najmniej $InactiveDays dni (ostatnie logowanie: $last)."; Recommendation='Zweryfikuj z właścicielem konta; wyłącz konto dopiero po potwierdzeniu jego nieużywania.' })
        }
        if ($u.PasswordNeverExpires) {
            $findings.Add([pscustomobject]@{ Severity='Wysoki'; Category='Polityka hasła'; Target=$u.SamAccountName; Description='Konto ma ustawione PasswordNeverExpires.'; Recommendation='Zweryfikuj wyjątek i zastosuj właściwą politykę haseł.' })
        }
        if ($u.PasswordNotRequired) {
            $findings.Add([pscustomobject]@{ Severity='Krytyczny'; Category='Polityka hasła'; Target=$u.SamAccountName; Description='Konto ma ustawione PasswordNotRequired.'; Recommendation='Pilnie zweryfikuj konto i wymuś bezpieczną konfigurację hasła.' })
        }
        if ($u.DoesNotRequirePreAuth) {
            $findings.Add([pscustomobject]@{ Severity='Wysoki'; Category='Kerberos'; Target=$u.SamAccountName; Description='Konto nie wymaga preautoryzacji Kerberos (AS-REP Roasting).'; Recommendation='Usuń wyjątek, jeśli nie jest wymagany przez aplikację.' })
        }
        if ($u.TrustedForDelegation -or $u.TrustedToAuthForDelegation) {
            $findings.Add([pscustomobject]@{ Severity='Krytyczny'; Category='Delegowanie Kerberos'; Target=$u.SamAccountName; Description='Konto użytkownika ma włączone delegowanie Kerberos bez ograniczeń lub delegowanie protokołu.'; Recommendation='Zweryfikuj wymagania aplikacji; preferuj delegowanie ograniczone lub zasoby zarządzane.' })
        }
        if (@($u.'msDS-AllowedToDelegateTo').Count -gt 0) {
            $findings.Add([pscustomobject]@{ Severity='Wysoki'; Category='Delegowanie Kerberos'; Target=$u.SamAccountName; Description='Konto ma skonfigurowane cele delegowania Kerberos.'; Recommendation='Zweryfikuj listę SPN i ogranicz ją do niezbędnych usług.' })
        }
        if ([int]$u.adminCount -eq 1) {
            $findings.Add([pscustomobject]@{ Severity='Informacja'; Category='Uprawnienia uprzywilejowane'; Target=$u.SamAccountName; Description='adminCount=1 wskazuje na bieżące lub historyczne członkostwo w chronionej grupie.'; Recommendation='Zweryfikuj rzeczywiste członkostwo i delegacje; adminCount sam w sobie nie potwierdza aktywnych uprawnień.' })
        }
    }

    $computerParams = @{ Filter = '*'; Properties = @('Enabled','LastLogonDate','OperatingSystem','TrustedForDelegation','TrustedToAuthForDelegation','msDS-AllowedToDelegateTo'); ErrorAction = 'Stop' }
    if ($common.ContainsKey('Server')) { $computerParams.Server = $common.Server }
    if (-not [string]::IsNullOrWhiteSpace($SearchBase)) { $computerParams.SearchBase = $SearchBase }
    foreach ($c in @(Get-ADComputer @computerParams)) {
        if (-not $c.Enabled) { continue }
        if ($c.TrustedForDelegation -or $c.TrustedToAuthForDelegation) {
            $findings.Add([pscustomobject]@{ Severity='Krytyczny'; Category='Delegowanie Kerberos'; Target=$c.Name; Description='Konto komputera ma włączone delegowanie Kerberos bez ograniczeń lub delegowanie protokołu.'; Recommendation='Zweryfikuj usługę i ogranicz delegowanie do wymaganych zasobów.' })
        }
        if (@($c.'msDS-AllowedToDelegateTo').Count -gt 0) {
            $findings.Add([pscustomobject]@{ Severity='Wysoki'; Category='Delegowanie Kerberos'; Target=$c.Name; Description='Konto komputera ma skonfigurowane cele delegowania Kerberos.'; Recommendation='Zweryfikuj listę SPN i usuń niepotrzebne wpisy delegowania.' })
        }
        if (-not $c.LastLogonDate -or $c.LastLogonDate -lt $cutoff) {
            $last = if ($c.LastLogonDate) { $c.LastLogonDate.ToString('yyyy-MM-dd') } else { 'nigdy/brak danych' }
            $findings.Add([pscustomobject]@{ Severity='Średni'; Category='Nieaktywne konto komputera'; Target=$c.Name; Description="Aktywne konto komputera nie logowało się od co najmniej $InactiveDays dni (ostatnie logowanie: $last)."; Recommendation='Zweryfikuj urządzenie przed wyłączeniem lub usunięciem obiektu.' })
        }
    }

    $groupParams = @{
        Filter = '*'
        Properties = @('SID')
        ErrorAction = 'Stop'
    }
    if ($common.ContainsKey('Server')) { $groupParams.Server = $common.Server }
    $groups = @(Get-ADGroup @groupParams)

    $privilegedRids = @('-512','-518','-519','-544')
    foreach ($g in $groups) {
        $sid = [string]$g.SID
        if ([string]::IsNullOrWhiteSpace($sid) -or
            -not ($privilegedRids | Where-Object { $sid.EndsWith($_, [System.StringComparison]::OrdinalIgnoreCase) })) { continue }
        try {
            $memberParams = @{
                Identity = $g.DistinguishedName
                Recursive = $true
                ErrorAction = 'Stop'
            }
            if ($common.ContainsKey('Server')) { $memberParams.Server = $common.Server }
            foreach ($member in @(Get-ADGroupMember @memberParams)) {
                if ($member.objectClass -eq 'user') {
                    $findings.Add([pscustomobject]@{ Severity='Krytyczny'; Category='Członkostwo uprzywilejowane'; Target=[string]$member.SamAccountName; Description="Konto należy do uprzywilejowanej grupy $($g.Name) (członkostwo bezpośrednie lub zagnieżdżone)."; Recommendation='Zweryfikuj zasadność uprawnień i stosuj zasadę najmniejszych uprawnień.' })
                }
            }
        } catch {
            $findings.Add([pscustomobject]@{ Severity='Średni'; Category='Niepełny audyt'; Target=[string]$g.Name; Description="Nie udało się odczytać członkostwa grupy: $($_.Exception.Message)"; Recommendation='Sprawdź uprawnienia odczytu i ponów audyt.' })
        }
    }

    # Budujemy pojedynczy obiekt wynikowy i przekazujemy go jawnie do ConvertTo-Json.
    # Unikamy potokowego rozwijania kolekcji .NET, które może zmieniać typ argumentu.
    $auditResult = [ordered]@{
        Domain = [string]$domain.DNSRoot
        DomainController = [string]$domain.PDCEmulator
        ScannedAt = $now.ToString('o')
        InactiveDays = [int]$InactiveDays
        Findings = [object[]]$findings.ToArray()
    }
    $jsonResult = ConvertTo-Json -InputObject $auditResult -Depth 6 -Compress
    [Console]::Out.WriteLine($jsonResult)
}
catch {
    $message = $_.Exception.Message
    if ($_.InvocationInfo -and $_.InvocationInfo.PositionMessage) {
        $message += [Environment]::NewLine + $_.InvocationInfo.PositionMessage
    }
    if ($_.ScriptStackTrace) {
        $message += [Environment]::NewLine + $_.ScriptStackTrace
    }
    [Console]::Error.WriteLine($message)
    exit 1
}
