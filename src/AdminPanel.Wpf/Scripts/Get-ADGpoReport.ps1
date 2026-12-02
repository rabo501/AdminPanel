[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-fA-F-]{36}$')]
    [string]$Guid
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
try {
    Import-Module GroupPolicy -ErrorAction Stop
    $parsedGuid = [Guid]::Parse($Guid)
    $html = Get-GPOReport -Guid $parsedGuid -ReportType Html -ErrorAction Stop
    if ([string]::IsNullOrWhiteSpace([string]$html)) { throw 'GPO nie zwróciło raportu HTML.' }
    [Console]::Out.Write([string]$html)
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
