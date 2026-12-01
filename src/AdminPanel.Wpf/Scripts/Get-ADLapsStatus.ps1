[CmdletBinding()]
param(
    [string]$DomainController,
    [string]$SearchBase
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $params = @{
        Filter = '*'
        Properties = @('Enabled','DNSHostName','msLAPS-PasswordExpirationTime','ms-Mcs-AdmPwdExpirationTime')
        ErrorAction = 'Stop'
    }
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $params.Server = $DomainController }
    if (-not [string]::IsNullOrWhiteSpace($SearchBase)) { $params.SearchBase = $SearchBase }

    $now = Get-Date
    $items = @(Get-ADComputer @params | Where-Object Enabled | ForEach-Object {
        $type = 'Brak danych LAPS'
        $expiration = $null
        if ($_.'msLAPS-PasswordExpirationTime') {
            $type = 'Windows LAPS'
            $expiration = [DateTime]::FromFileTime([int64]$_.'msLAPS-PasswordExpirationTime')
        } elseif ($_.'ms-Mcs-AdmPwdExpirationTime') {
            $type = 'Legacy LAPS'
            $expiration = [DateTime]::FromFileTime([int64]$_.'ms-Mcs-AdmPwdExpirationTime')
        }
        $status = if (-not $expiration) { 'Brak danych' } elseif ($expiration -le $now) { 'Wygasło' } elseif ($expiration -le $now.AddDays(7)) { 'Wkrótce wygasa' } else { 'Aktualne' }
        [pscustomobject]@{
            ComputerName = [string]$_.Name
            DistinguishedName = [string]$_.DistinguishedName
            LapsType = $type
            ExpirationDate = if ($expiration) { $expiration.ToString('o') } else { '' }
            Status = $status
            Account = ''
        }
    } | Sort-Object ComputerName)

    [pscustomobject]@{ Computers = $items; ScannedAt = $now.ToString('o') } | ConvertTo-Json -Depth 5 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
