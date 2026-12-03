[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}$')]
    [string]$ComputerName,
    [ValidateRange(5,50)]
    [int]$DiskWarningThresholdPercent = 15
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    $data = Invoke-Command -ComputerName $ComputerName -ErrorAction Stop -ScriptBlock {
        param($threshold, $targetComputer)
        $os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop
        $cpu = @(Get-CimInstance -ClassName Win32_Processor -ErrorAction Stop | Where-Object { $null -ne $_.LoadPercentage })
        $cpuLoad = if ($cpu.Count -gt 0) { [math]::Round(($cpu | Measure-Object LoadPercentage -Average).Average, 1) } else { 0 }
        $totalGb = [math]::Round([double]$os.TotalVisibleMemorySize / 1MB, 2)
        $freeGb = [math]::Round([double]$os.FreePhysicalMemory / 1MB, 2)
        $disks = @(Get-CimInstance -ClassName Win32_LogicalDisk -Filter 'DriveType=3' -ErrorAction Stop | ForEach-Object {
            $hasSize = $null -ne $_.Size -and [double]$_.Size -gt 0 -and $null -ne $_.FreeSpace
            $pct = if ($hasSize) { [math]::Round(([double]$_.FreeSpace / [double]$_.Size) * 100, 1) } else { 0 }
            [pscustomobject]@{
                DeviceId = [string]$_.DeviceID
                SizeGb = if ($null -ne $_.Size) { [math]::Round([double]$_.Size / 1GB, 1) } else { 0 }
                FreeGb = if ($null -ne $_.FreeSpace) { [math]::Round([double]$_.FreeSpace / 1GB, 1) } else { 0 }
                FreePercent = $pct
                IsWarning = ($pct -lt $threshold)
            }
        })
        $serviceNames = @('WinRM','LanmanServer','EventLog','BITS','wuauserv','Spooler')
        $serviceFilter = "Name='WinRM' OR Name='LanmanServer' OR Name='EventLog' OR Name='BITS' OR Name='wuauserv' OR Name='Spooler'"
        $services = @(Get-CimInstance -ClassName Win32_Service -Filter $serviceFilter -ErrorAction Stop | ForEach-Object {
            $warn = ($_.StartMode -eq 'Auto' -and $_.State -ne 'Running' -and $_.Name -notin @('wuauserv','BITS','Spooler'))
            [pscustomobject]@{
                Name = [string]$_.Name
                DisplayName = [string]$_.DisplayName
                State = [string]$_.State
                StartMode = [string]$_.StartMode
                IsWarning = [bool]$warn
            }
        })
        $criticalEvents = 0
        try {
            $criticalEvents = @(Get-WinEvent -FilterHashtable @{ LogName='System'; Level=1,2; StartTime=(Get-Date).AddHours(-24) } -MaxEvents 500 -ErrorAction SilentlyContinue).Count
        } catch { }
        [pscustomobject]@{
            ComputerName = $targetComputer
            Success = $true
            Status = 'Online'
            CollectedAt = (Get-Date).ToString('o')
            CpuLoadPercent = $cpuLoad
            MemoryTotalGb = $totalGb
            MemoryFreeGb = $freeGb
            Disks = [object[]]$disks
            Services = [object[]]$services
            CriticalEvents24h = $criticalEvents
            ErrorMessage = ''
        }
    } -ArgumentList $DiskWarningThresholdPercent, $ComputerName

    ConvertTo-Json -InputObject $data -Depth 6 -Compress
}
catch {
    [pscustomobject]@{
        ComputerName = $ComputerName
        Success = $false
        Status = 'Błąd'
        CollectedAt = (Get-Date).ToString('o')
        ErrorMessage = $_.Exception.Message
        Disks = @()
        Services = @()
    } | ConvertTo-Json -Depth 5 -Compress
    exit 1
}
