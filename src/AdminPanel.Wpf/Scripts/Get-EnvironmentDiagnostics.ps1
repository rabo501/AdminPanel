[CmdletBinding()]
param(
    [string]$DomainController,
    [string]$ScriptDirectory
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$ad = 'BRAK'
try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $ad = 'OK'
}
catch {
    $ad = 'BRAK: ' + $_.Exception.Message
}

$lapsModule = 'BRAK'
try {
    Import-Module LAPS -ErrorAction Stop
    $lapsModule = 'OK'
}
catch {
    $lapsModule = 'BRAK: ' + $_.Exception.Message
}

$gpModule = 'BRAK'
try {
    Import-Module GroupPolicy -ErrorAction Stop
    $gpModule = 'OK'
}
catch {
    $gpModule = 'BRAK: ' + $_.Exception.Message
}

$winrm = 'BRAK'
try {
    $svc = Get-Service WinRM -ErrorAction Stop
    $winrm = 'OK: ' + $svc.Status.ToString()
}
catch {
    $winrm = 'BRAK: ' + $_.Exception.Message
}

$domain = 'NIE'
try {
    $cs = Get-CimInstance Win32_ComputerSystem -ErrorAction Stop
    $domain = if ($cs.PartOfDomain) { 'TAK: ' + $cs.Domain } else { 'NIE (grupa robocza)' }
}
catch {
    $domain = 'BŁĄD: ' + $_.Exception.Message
}

$cim = 'BRAK'
try {
    $null = Get-CimInstance Win32_OperatingSystem -ErrorAction Stop
    $cim = 'OK'
}
catch {
    $cim = 'BŁĄD: ' + $_.Exception.Message
}

$remoteWinrm = 'NIE SPRAWDZONO'
try {
    $dcName = $DomainController
    if ([string]::IsNullOrWhiteSpace($dcName)) {
        $dc = Get-ADDomainController -Discover -Service PrimaryDC -ErrorAction Stop
        $hostValue = $dc.HostName
        if ($hostValue -is [System.Collections.IEnumerable] -and $hostValue -isnot [string]) {
            $hostValue = @($hostValue)[0]
        }
        $dcName = [string]$hostValue
    }
    $dcName = [string]$dcName
    if ([string]::IsNullOrWhiteSpace($dcName)) {
        throw 'Nie udało się ustalić nazwy kontrolera domeny.'
    }
    Test-WSMan -ComputerName $dcName -ErrorAction Stop | Out-Null
    $remoteWinrm = 'OK: ' + $dcName
}
catch {
    $remoteWinrm = 'BRAK: ' + $_.Exception.Message
}

$executionPolicy = (Get-ExecutionPolicy).ToString()
$motwFiles = @()
try {
    if (-not [string]::IsNullOrWhiteSpace($ScriptDirectory) -and (Test-Path -LiteralPath $ScriptDirectory)) {
        $motwFiles = @(
            Get-ChildItem -LiteralPath $ScriptDirectory -Filter '*.ps1' -File -ErrorAction Stop |
            Where-Object { Get-Item -LiteralPath $_.FullName -Stream Zone.Identifier -ErrorAction SilentlyContinue } |
            Select-Object -ExpandProperty Name
        )
    }
}
catch { }
$motwText = if ($motwFiles.Count -gt 0) { $motwFiles -join '; ' } else { 'BRAK' }

[pscustomobject]@{
    PowerShellVersion = $PSVersionTable.PSVersion.ToString()
    ADModule = $ad
    LapsModule = $lapsModule
    GroupPolicyModule = $gpModule
    WinRM = $winrm
    Domain = $domain
    Cim = $cim
    RemoteWinRM = $remoteWinrm
    ExecutionPolicy = $executionPolicy
    MarkOfTheWeb = $motwText
} | ConvertTo-Json -Compress
