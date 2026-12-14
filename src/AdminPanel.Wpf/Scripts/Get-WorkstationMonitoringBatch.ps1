[CmdletBinding()]
param(
    [string[]]$ComputerNames,
    [string]$ComputerNamesCsv,
    [ValidateRange(5, 50)]
    [int]$DiskWarningThresholdPercent = 15,
    [ValidateRange(1, 32)]
    [int]$ThrottleLimit = 5
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$rawNames = @()
if (-not [string]::IsNullOrWhiteSpace($ComputerNamesCsv)) {
    $rawNames += ($ComputerNamesCsv -split '[,;]')
}
if ($ComputerNames) {
    $rawNames += $ComputerNames
}
$targets = @($rawNames | ForEach-Object { $_.Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Sort-Object -Unique)
if ($targets.Count -eq 0) { throw 'Nie przekazano komputerów do monitoringu.' }

$results = @()
try {
    $results = @(Invoke-Command -ComputerName $targets -ThrottleLimit $ThrottleLimit -ErrorAction SilentlyContinue -ScriptBlock {
        param($threshold)
        $ErrorActionPreference = 'Stop'
        try {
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

            $secureChannelStatus = 'Nieznany'
            try {
                $secureChannelStatus = if (Test-ComputerSecureChannel -Quiet -ErrorAction Stop) { 'OK' } else { 'Błąd' }
            } catch { $secureChannelStatus = 'Nieznany' }

            $antivirusStatus = 'Nieznany'
            try {
                $avProducts = @(Get-CimInstance -Namespace 'root/SecurityCenter2' -ClassName AntiVirusProduct -ErrorAction Stop)
                if ($avProducts.Count -gt 0) {
                    $avNames = @($avProducts | ForEach-Object { [string]$_.displayName } | Where-Object { $_ } | Sort-Object -Unique)
                    $antivirusStatus = if ($avNames.Count -gt 0) { $avNames -join ', ' } else { 'Wykryto produkt AV' }
                } else { $antivirusStatus = 'Brak' }
            } catch { $antivirusStatus = 'Nieobsługiwane / brak danych' }

            $wuService = Get-Service -Name wuauserv -ErrorAction SilentlyContinue
            $wuStatus = if ($null -eq $wuService) { 'Nieznany' } elseif ($wuService.Status -eq 'Running') { 'Uruchomiona' } else { 'Zatrzymana' }

            $rebootPending = $false
            foreach ($registryPath in @(
                'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending',
                'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired')) {
                if (Test-Path -LiteralPath $registryPath) { $rebootPending = $true; break }
            }
            if (-not $rebootPending) {
                $sm = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager' -Name PendingFileRenameOperations -ErrorAction SilentlyContinue
                $rebootPending = $null -ne $sm.PendingFileRenameOperations
            }
            [pscustomobject]@{
                ComputerName = [string]$env:COMPUTERNAME
                Success = $true
                Status = 'Online'
                CollectedAt = (Get-Date).ToString('o')
                CpuLoadPercent = $cpuLoad
                MemoryTotalGb = $totalGb
                MemoryFreeGb = $freeGb
                Disks = [object[]]$disks
                Services = [object[]]$services
                CriticalEvents24h = $criticalEvents
                SecureChannelStatus = $secureChannelStatus
                AntivirusStatus = $antivirusStatus
                WindowsUpdateServiceStatus = $wuStatus
                RebootPending = [bool]$rebootPending
                ErrorMessage = ''
            }
        }
        catch {
            [pscustomobject]@{
                ComputerName = [string]$env:COMPUTERNAME
                Success = $false
                Status = 'Błąd'
                CollectedAt = (Get-Date).ToString('o')
                ErrorMessage = $_.Exception.Message
                Disks = @()
                Services = @()
            }
        }
    } -ArgumentList $DiskWarningThresholdPercent)
}
catch {
    $results = @()
}

foreach ($item in $results) {
    if ($item.PSComputerName) { $item.ComputerName = [string]$item.PSComputerName }
}
$known = @{}
foreach ($item in $results) {
    if (-not [string]::IsNullOrWhiteSpace($item.ComputerName)) { $known[$item.ComputerName.ToUpperInvariant()] = $true }
}
foreach ($target in $targets) {
    if (-not $known.ContainsKey($target.ToUpperInvariant())) {
        $results += [pscustomobject]@{
            ComputerName = $target
            Success = $false
            Status = 'Niedostępny'
            CollectedAt = (Get-Date).ToString('o')
            ErrorMessage = 'Nie uzyskano odpowiedzi z komputera. Sprawdź WinRM, DNS i uprawnienia.'
            Disks = @()
            Services = @()
        }
    }
}

ConvertTo-Json -InputObject @($results) -Depth 6 -Compress
