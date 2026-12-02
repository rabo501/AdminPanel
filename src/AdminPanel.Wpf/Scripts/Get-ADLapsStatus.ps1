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
    $baseParams = @{ Filter = '*'; Properties = @('Enabled','DistinguishedName'); ErrorAction = 'Stop' }
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $baseParams.Server = $DomainController }
    if (-not [string]::IsNullOrWhiteSpace($SearchBase)) { $baseParams.SearchBase = $SearchBase }
    $baseComputers = @(Get-ADComputer @baseParams | Where-Object Enabled)

    # Atrybuty Windows LAPS i legacy LAPS mogą nie istnieć równocześnie w schemacie.
    # Odczytujemy je oddzielnie, aby brak jednego rozszerzenia schematu nie blokował całego raportu.
    $windowsExpiration = @{}
    $legacyExpiration = @{}
    $modernReadOk = $false
    $legacyReadOk = $false
    $modernParams = @{ Filter = '*'; Properties = @('msLAPS-PasswordExpirationTime'); ErrorAction = 'Stop' }
    $legacyParams = @{ Filter = '*'; Properties = @('ms-Mcs-AdmPwdExpirationTime'); ErrorAction = 'Stop' }
    if ($baseParams.ContainsKey('Server')) {
        $modernParams.Server = $baseParams.Server
        $legacyParams.Server = $baseParams.Server
    }
    if ($baseParams.ContainsKey('SearchBase')) {
        $modernParams.SearchBase = $baseParams.SearchBase
        $legacyParams.SearchBase = $baseParams.SearchBase
    }
    try {
        $modernItems = @(Get-ADComputer @modernParams)
        $modernReadOk = $true
        foreach ($item in $modernItems) {
            if ($item.'msLAPS-PasswordExpirationTime') {
                $windowsExpiration[$item.DistinguishedName] = [int64]$item.'msLAPS-PasswordExpirationTime'
            }
        }
    } catch { }
    try {
        $legacyItems = @(Get-ADComputer @legacyParams)
        $legacyReadOk = $true
        foreach ($item in $legacyItems) {
            if ($item.'ms-Mcs-AdmPwdExpirationTime') {
                $legacyExpiration[$item.DistinguishedName] = [int64]$item.'ms-Mcs-AdmPwdExpirationTime'
            }
        }
    } catch { }

    $now = Get-Date
    $items = @($baseComputers | ForEach-Object {
        $type = if (-not $modernReadOk -and -not $legacyReadOk) { 'Błąd odczytu schematu/uprawnień' } else { 'Brak danych LAPS' }
        $expiration = $null
        $dn = [string]$_.DistinguishedName
        if ($windowsExpiration.ContainsKey($dn)) {
            $type = 'Windows LAPS'
            $expiration = [DateTime]::FromFileTime($windowsExpiration[$dn])
        } elseif ($legacyExpiration.ContainsKey($dn)) {
            $type = 'Legacy LAPS'
            $expiration = [DateTime]::FromFileTime($legacyExpiration[$dn])
        }
        $status = if (-not $modernReadOk -and -not $legacyReadOk) { 'Nie można odczytać' } elseif (-not $expiration) { 'Brak danych' } elseif ($expiration -le $now) { 'Wygasło' } elseif ($expiration -le $now.AddDays(7)) { 'Wkrótce wygasa' } else { 'Aktualne' }
        [pscustomobject]@{
            ComputerName = [string]$_.Name
            DistinguishedName = $dn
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
