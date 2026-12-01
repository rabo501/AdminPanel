[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ComputerName,

    [Parameter(Mandatory = $true)]
    [ValidateSet('PreCheck', 'PostCheck')]
    [string]$Mode,

    [string]$BaselineServicesCsv = ''
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    $runningAuto = @(
        Invoke-Command -ComputerName $ComputerName -ErrorAction Stop -ScriptBlock {
            Get-CimInstance -ClassName Win32_Service -Filter "StartMode = 'Auto'" -ErrorAction Stop |
            Select-Object Name, State
        }
    )

    if ($Mode -eq 'PreCheck') {
        $runningNames = @($runningAuto | Where-Object { $_.State -eq 'Running' } | ForEach-Object { [string]$_.Name })
        [pscustomobject]@{
            Success = $true
            ComputerName = $ComputerName
            Mode = 'PreCheck'
            RunningAutoServicesCsv = ($runningNames -join ',')
            Message = "Zapisano stan bazowy: $($runningNames.Count) uruchomionych usług automatycznych."
        } | ConvertTo-Json -Compress
        exit 0
    }

    $expected = @($BaselineServicesCsv.Split(',', [StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { $_.Trim() })
    $currentMap = @{}
    foreach ($svc in $runningAuto) { $currentMap[[string]$svc.Name] = [string]$svc.State }

    $missing = @()
    foreach ($name in $expected) {
        if (-not $currentMap.ContainsKey($name) -or $currentMap[$name] -ne 'Running') {
            $missing += $name
        }
    }

    [pscustomobject]@{
        Success = ($missing.Count -eq 0)
        ComputerName = $ComputerName
        Mode = 'PostCheck'
        MissingServices = $missing
        Message = if ($missing.Count -eq 0) {
            'Wszystkie usługi automatyczne z punktu bazowego działają poprawnie.'
        } else {
            "Uwaga: po pracach serwisowych nie działają usługi: $($missing -join ', ')."
        }
    } | ConvertTo-Json -Depth 4 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
