[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('Enable', 'Disable', 'Move', 'ResetAccount', 'Delete', 'GetRecoveryKeys')]
    [string]$Action,

    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$Identity,

    [string]$TargetOu,
    [string]$DomainController
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $common = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) {
        $common['Server'] = $DomainController
    }

    $computer = Get-ADComputer -Identity $Identity -Properties DistinguishedName, Enabled @common -ErrorAction Stop
    $message = ''

    switch ($Action) {
        'Enable' {
            Enable-ADAccount -Identity $computer @common -ErrorAction Stop
            $message = "Włączono konto komputera $($computer.Name)."
        }
        'Disable' {
            Disable-ADAccount -Identity $computer @common -ErrorAction Stop
            $message = "Wyłączono konto komputera $($computer.Name)."
        }
        'Move' {
            if ([string]::IsNullOrWhiteSpace($TargetOu)) { throw 'Nie wskazano docelowej jednostki OU.' }
            $ou = Get-ADOrganizationalUnit -Identity $TargetOu @common -ErrorAction Stop
            Move-ADObject -Identity $computer.DistinguishedName -TargetPath $ou.DistinguishedName @common -ErrorAction Stop
            $message = "Przeniesiono komputer $($computer.Name) do OU: $($ou.Name)."
        }
        'ResetAccount' {
            $resetParams = @{ Identity = $computer.DistinguishedName; ErrorAction = 'Stop' }
            if ($common.ContainsKey('Server')) { $resetParams['Server'] = $common['Server'] }
            Set-ADComputer @resetParams -Description ("Konto oznaczone do ponownego dołączenia: $(Get-Date -Format 'yyyy-MM-dd HH:mm')")
            $message = "Zaktualizowano wpis konta komputera $($computer.Name)."
        }
        'Delete' {
            Remove-ADComputer -Identity $computer -Confirm:$false @common -ErrorAction Stop
            $message = "Usunięto konto komputera $($computer.Name) z Active Directory."
        }
        'GetRecoveryKeys' {
            $searchParams = @{
                Filter = "objectClass -eq 'msFVE-RecoveryInformation'"
                SearchBase = $computer.DistinguishedName
                Properties = @('msFVE-RecoveryPassword', 'msFVE-VolumeGuid', 'whenCreated')
                ErrorAction = 'SilentlyContinue'
            }
            if ($common.ContainsKey('Server')) { $searchParams['Server'] = $common['Server'] }

            $bitlockerKeys = @(
                Get-ADObject @searchParams |
                Sort-Object whenCreated -Descending |
                ForEach-Object {
                    [pscustomobject]@{
                        Created = if ($_.whenCreated) { $_.whenCreated.ToString('yyyy-MM-dd HH:mm') } else { '' }
                        VolumeId = [string]$_.Name
                        RecoveryPassword = [string]$_.'msFVE-RecoveryPassword'
                    }
                }
            )

            $lapsPassword = ''
            $lapsAccount = ''
            $lapsExpiration = ''
            try {
                $lapsComp = Get-ADComputer -Identity $computer.DistinguishedName -Properties 'ms-Mcs-AdmPwd', 'ms-Mcs-AdmPwdExpirationTime', 'msLAPS-Password', 'msLAPS-PasswordExpirationTime' @common -ErrorAction Stop
                if ($lapsComp.'msLAPS-Password') {
                    $lapsJson = [string]$lapsComp.'msLAPS-Password'
                    try {
                        $parsedLaps = $lapsJson | ConvertFrom-Json -ErrorAction Stop
                        $lapsAccount = [string]$parsedLaps.n
                        $lapsPassword = [string]$parsedLaps.p
                    } catch {
                        $lapsPassword = $lapsJson
                    }
                } elseif ($lapsComp.'ms-Mcs-AdmPwd') {
                    $lapsAccount = 'Administrator'
                    $lapsPassword = [string]$lapsComp.'ms-Mcs-AdmPwd'
                }
                if ($lapsComp.'msLAPS-PasswordExpirationTime') {
                    $lapsExpiration = [DateTime]::FromFileTime([int64]$lapsComp.'msLAPS-PasswordExpirationTime').ToString('yyyy-MM-dd HH:mm')
                } elseif ($lapsComp.'ms-Mcs-AdmPwdExpirationTime') {
                    $lapsExpiration = [DateTime]::FromFileTime([int64]$lapsComp.'ms-Mcs-AdmPwdExpirationTime').ToString('yyyy-MM-dd HH:mm')
                }
            } catch { }

            [pscustomobject]@{
                ComputerName = [string]$computer.Name
                BitLockerSummary = if ($bitlockerKeys.Count -gt 0) { "Znaleziono kluczy: $($bitlockerKeys.Count)" } else { 'Brak zapisanych kluczy BitLocker w AD' }
                BitLockerKeys = $bitlockerKeys
                LapsPassword = $lapsPassword
                LapsAccount = $lapsAccount
                LapsExpiration = $lapsExpiration
                Message = 'Odczytano informacje odzyskiwania z Active Directory.'
            } | ConvertTo-Json -Depth 5 -Compress
            exit 0
        }
    }

    [pscustomobject]@{
        Success = $true
        Identity = [string]$computer.Name
        Action = $Action
        Message = $message
    } | ConvertTo-Json -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
