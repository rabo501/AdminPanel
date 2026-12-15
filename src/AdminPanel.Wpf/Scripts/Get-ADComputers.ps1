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

    $domainParameters = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) {
        $domainParameters.Server = $DomainController
    }

    $domain = Get-ADDomain @domainParameters -ErrorAction Stop

    $computerParameters = @{
        Filter = '*'
        Properties = @(
            'DNSHostName',
            'OperatingSystem',
            'OperatingSystemVersion',
            'DistinguishedName',
            'Enabled',
            'LastLogonDate'
        )
        ErrorAction = 'Stop'
    }

    if (-not [string]::IsNullOrWhiteSpace($DomainController)) {
        $computerParameters.Server = $DomainController
    }
    if (-not [string]::IsNullOrWhiteSpace($SearchBase)) {
        $computerParameters.SearchBase = $SearchBase
    }

    $computers = @(
        Get-ADComputer @computerParameters |
            Sort-Object Name |
            ForEach-Object {
                [PSCustomObject]@{
                    Name = [string]$_.Name
                    DnsHostName = [string]$_.DNSHostName
                    OperatingSystem = [string]$_.OperatingSystem
                    OperatingSystemVersion = [string]$_.OperatingSystemVersion
                    DistinguishedName = [string]$_.DistinguishedName
                    Enabled = [bool]$_.Enabled
                    LastLogonDate = if ($_.LastLogonDate) {
                        $_.LastLogonDate.ToString('o')
                    } else {
                        ''
                    }
                }
            }
    )

    [PSCustomObject]@{
        Domain = [string]$domain.DNSRoot
        DomainController = [string]$domain.PDCEmulator
        Computers = $computers
    } | ConvertTo-Json -Depth 5 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
