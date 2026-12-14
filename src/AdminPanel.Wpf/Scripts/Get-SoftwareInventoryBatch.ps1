[CmdletBinding()]
param(
    [string]$ComputerNamesCsv,
    [ValidateRange(1, 32)]
    [int]$ThrottleLimit = 5
)
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$targets = @($ComputerNamesCsv -split '[,;]' | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Sort-Object -Unique)
if ($targets.Count -eq 0) { throw 'Nie przekazano komputerów do inwentaryzacji oprogramowania.' }
$items = @()
$remote = @(Invoke-Command -ComputerName $targets -ThrottleLimit $ThrottleLimit -ErrorAction SilentlyContinue -ScriptBlock {
    $paths = @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
               'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*')
    Get-ItemProperty -Path $paths -ErrorAction SilentlyContinue |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_.DisplayName) -and $_.SystemComponent -ne 1 } |
        Sort-Object DisplayName, DisplayVersion -Unique |
        ForEach-Object {
            [pscustomobject]@{
                ComputerName = [string]$env:COMPUTERNAME
                Name = [string]$_.DisplayName
                Version = [string]$_.DisplayVersion
                Publisher = [string]$_.Publisher
                InstallDate = [string]$_.InstallDate
            }
        }
})
foreach ($item in $remote) {
    if ($item.PSComputerName) { $item.ComputerName = [string]$item.PSComputerName }
    $items += $item
}
ConvertTo-Json -InputObject @($items) -Depth 4 -Compress
