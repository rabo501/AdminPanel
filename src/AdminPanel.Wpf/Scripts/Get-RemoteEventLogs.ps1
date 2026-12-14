[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}$')][string]$ComputerName,
    [ValidateSet('System','Application')][string]$LogName = 'System',
    [ValidateRange(1,720)][int]$Hours = 24,
    [ValidateRange(10,1000)][int]$MaxEvents = 100
)
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
try {
    $items = @(Invoke-Command -ComputerName $ComputerName -ErrorAction Stop -ArgumentList $LogName,$Hours,$MaxEvents -ScriptBlock {
        param($name,$range,$limit)
        $since = (Get-Date).AddHours(-$range)
        Get-WinEvent -FilterHashtable @{ LogName=$name; Level=1,2,3; StartTime=$since } -MaxEvents $limit -ErrorAction SilentlyContinue |
            ForEach-Object {
                $message = if ($_.Message) { ($_.Message -replace '\s+',' ').Trim() } else { '' }
                if ($message.Length -gt 1200) { $message = $message.Substring(0,1200) + '...' }
                [pscustomobject]@{
                    ComputerName = $env:COMPUTERNAME
                    LogName = [string]$_.LogName
                    TimeCreated = if ($_.TimeCreated) { $_.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss') } else { '' }
                    Level = switch ($_.Level) { 1 {'Krytyczny'} 2 {'Błąd'} 3 {'Ostrzeżenie'} default {'Inny'} }
                    Provider = [string]$_.ProviderName
                    EventId = [int]$_.Id
                    Message = $message
                }
            }
    })
    ConvertTo-Json -InputObject @($items) -Depth 4 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
