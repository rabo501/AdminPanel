[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][ValidateNotNullOrEmpty()][string]$Identity,
    [string]$DomainController
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $common = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $common.Server = $DomainController }
    $computer = Get-ADComputer -Identity $Identity -Properties 'ms-Mcs-AdmPwd','ms-Mcs-AdmPwdExpirationTime' @common -ErrorAction Stop
    $password = ''
    $account = 'Administrator'
    $expiration = ''

    if (Get-Command Get-LapsADPassword -ErrorAction SilentlyContinue) {
        try {
            $lapsParams = @{ Identity = $computer.Name; AsPlainText = $true; ErrorAction = 'Stop' }
            if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $lapsParams.DomainController = $DomainController }
            $laps = Get-LapsADPassword @lapsParams
            if ($laps -and $laps.Password) {
                $password = [string]$laps.Password
                if ($laps.Account) { $account = [string]$laps.Account }
                if ($laps.ExpirationTimestamp) { $expiration = ([DateTime]$laps.ExpirationTimestamp).ToString('o') }
            }
        } catch {
            # Legacy LAPS fallback is allowed only when the legacy attribute is populated.
            if (-not $computer.'ms-Mcs-AdmPwd') { throw }
        }
    }

    if ([string]::IsNullOrWhiteSpace($password) -and $computer.'ms-Mcs-AdmPwd') {
        $password = [string]$computer.'ms-Mcs-AdmPwd'
        if ($computer.'ms-Mcs-AdmPwdExpirationTime') {
            $expiration = [DateTime]::FromFileTime([int64]$computer.'ms-Mcs-AdmPwdExpirationTime').ToString('o')
        }
    }

    if ([string]::IsNullOrWhiteSpace($password)) {
        throw 'Nie znaleziono hasła LAPS lub bieżące konto nie ma uprawnień do jego odczytu.'
    }

    [pscustomobject]@{
        ComputerName = [string]$computer.Name
        Account = $account
        Password = $password
        ExpirationDate = $expiration
    } | ConvertTo-Json -Depth 3 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
