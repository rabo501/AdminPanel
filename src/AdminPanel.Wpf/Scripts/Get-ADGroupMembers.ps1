[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$Identity,

    [switch]$Recursive,
    [string]$DomainController
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $common = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $common.Server = $DomainController }

    $group = Get-ADGroup -Identity $Identity @common -ErrorAction Stop
    $memberParams = @{
        Identity = $group.DistinguishedName
        ErrorAction = 'Stop'
    }
    if ($Recursive) { $memberParams.Recursive = $true }
    if ($common.ContainsKey('Server')) { $memberParams.Server = $common.Server }

    $members = @(
        Get-ADGroupMember @memberParams |
        Sort-Object ObjectClass, Name |
        ForEach-Object {
            $enabled = $false
            $lockedOut = $false
            $lastLogon = ''
            $mail = ''
            $status = '—'
            if ($_.objectClass -eq 'user') {
                try {
                    $adUser = Get-ADUser -Identity $_.DistinguishedName -Properties mail, Enabled, LockedOut, LastLogonDate @common -ErrorAction Stop
                    if ($adUser) {
                        $enabled = [bool]$adUser.Enabled
                        $lockedOut = [bool]$adUser.LockedOut
                        $mail = [string]$adUser.mail
                        $lastLogon = if ($adUser.LastLogonDate) { $adUser.LastLogonDate.ToString('o') } else { '' }
                        $status = if (-not $enabled) { 'Wyłączone' } elseif ($lockedOut) { 'Zablokowane' } else { 'Aktywne' }
                    }
                } catch { $status = 'Nie można odczytać' }
            }
            [pscustomobject]@{
                Name = [string]$_.Name
                SamAccountName = [string]$_.SamAccountName
                ObjectClass = [string]$_.objectClass
                DistinguishedName = [string]$_.DistinguishedName
                StatusLabel = $status
                EmailAddress = $mail
                Enabled = $enabled
                LockedOut = $lockedOut
                LastLogonDate = $lastLogon
            }
        }
    )

    [pscustomobject]@{
        GroupName = [string]$group.Name
        DistinguishedName = [string]$group.DistinguishedName
        Members = $members
    } | ConvertTo-Json -Depth 5 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
