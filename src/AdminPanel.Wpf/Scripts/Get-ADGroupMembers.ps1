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
            $enabledText = '—'
            $mail = ''
            if ($_.objectClass -eq 'user') {
                try {
                    $adUser = Get-ADUser -Identity $_.DistinguishedName -Properties mail @common -ErrorAction SilentlyContinue
                    if ($adUser) {
                        $enabledText = if ($adUser.Enabled) { 'Aktywne' } else { 'Wyłączone' }
                        $mail = [string]$adUser.mail
                    }
                } catch { }
            }
            [pscustomobject]@{
                Name = [string]$_.Name
                SamAccountName = [string]$_.SamAccountName
                ObjectClass = [string]$_.objectClass
                DistinguishedName = [string]$_.DistinguishedName
                StatusLabel = $enabledText
                EmailAddress = $mail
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
