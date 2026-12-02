[CmdletBinding()]
param(
    [string]$DomainController,
    [string]$SearchBase
)

# PowerShell 5.1: jawne UTF-8 dla przekierowanych strumieni aplikacji.
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop

    $common = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) {
        $common.Server = $DomainController
    }

    $domain = Get-ADDomain @common -ErrorAction Stop

    $userParameters = @{
        Filter = '*'
        Properties = @(
            'UserPrincipalName', 'DisplayName', 'mail', 'Department', 'Title', 'Description',
            'LockedOut', 'PasswordExpired', 'PasswordNeverExpires', 'PasswordLastSet', 'LastLogonDate',
            'AccountExpirationDate', 'WhenCreated', 'MemberOf', 'physicalDeliveryOfficeName', 'telephoneNumber', 'company', 'StreetAddress', 'City', 'State', 'PostalCode', 'Country'
        )
        ResultPageSize = 500
        ResultSetSize = $null
        ErrorAction = 'Stop'
    }
    if ($common.ContainsKey('Server')) { $userParameters.Server = $common.Server }
    if (-not [string]::IsNullOrWhiteSpace($SearchBase)) { $userParameters.SearchBase = $SearchBase }

    $users = @(
        Get-ADUser @userParameters |
            Sort-Object Name |
            ForEach-Object {
                [PSCustomObject]@{
                    Name = [string]$_.Name
                    AdDisplayName = [string]$_.DisplayName
                    SamAccountName = [string]$_.SamAccountName
                    UserPrincipalName = [string]$_.UserPrincipalName
                    DistinguishedName = [string]$_.DistinguishedName
                    EmailAddress = [string]$_.mail
                    Department = [string]$_.Department
                    Title = [string]$_.Title
                    Description = [string]$_.Description
                    Office = [string]$_.physicalDeliveryOfficeName
                    OfficePhone = [string]$_.telephoneNumber
                    Company = [string]$_.Company
                    StreetAddress = [string]$_.StreetAddress
                    City = [string]$_.City
                    State = [string]$_.State
                    PostalCode = [string]$_.PostalCode
                    Country = [string]$_.Country
                    Enabled = [bool]$_.Enabled
                    LockedOut = [bool]$_.LockedOut
                    PasswordExpired = [bool]$_.PasswordExpired
                    PasswordNeverExpires = [bool]$_.PasswordNeverExpires
                    PasswordLastSet = if ($_.PasswordLastSet) { $_.PasswordLastSet.ToString('o') } else { '' }
                    LastLogonDate = if ($_.LastLogonDate) { $_.LastLogonDate.ToString('o') } else { '' }
                    AccountExpirationDate = if ($_.AccountExpirationDate) { $_.AccountExpirationDate.ToString('o') } else { '' }
                    WhenCreated = if ($_.WhenCreated) { $_.WhenCreated.ToString('o') } else { '' }
                    Groups = @($_.MemberOf | ForEach-Object {
                        if ($_ -match '^CN=((?:\\,|[^,])*)') { $Matches[1].Replace('\,', ',') } else { $_ }
                    })
                }
            }
    )

    $ouParameters = @{ Filter = '*'; ErrorAction = 'Stop' }
    if ($common.ContainsKey('Server')) { $ouParameters.Server = $common.Server }
    if (-not [string]::IsNullOrWhiteSpace($SearchBase)) { $ouParameters.SearchBase = $SearchBase }
    $ous = @(
        Get-ADOrganizationalUnit @ouParameters |
            Sort-Object Name |
            ForEach-Object {
                [PSCustomObject]@{
                    Name = [string]$_.Name
                    DistinguishedName = [string]$_.DistinguishedName
                }
            }
    )

    [PSCustomObject]@{
        Domain = [string]$domain.DNSRoot
        DomainController = [string]$domain.PDCEmulator
        Users = $users
        OrganizationalUnits = $ous
    } | ConvertTo-Json -Depth 7 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
