[CmdletBinding()]
param(
    [string[]]$ComputerNames,
    [string]$ComputerNamesCsv,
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
if ($targets.Count -eq 0) { throw 'Nie przekazano komputerów do inwentaryzacji.' }
$results = @()
try {
    $results = @(Invoke-Command -ComputerName $targets -ThrottleLimit $ThrottleLimit -ErrorAction SilentlyContinue -ScriptBlock {
        $ErrorActionPreference = 'Stop'
        try {
            $os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop
            $computer = Get-CimInstance -ClassName Win32_ComputerSystem -ErrorAction Stop
            $processor = Get-CimInstance -ClassName Win32_Processor -ErrorAction Stop | Select-Object -First 1
            $disks = @(Get-CimInstance -ClassName Win32_LogicalDisk -Filter 'DriveType = 3' -ErrorAction Stop | ForEach-Object {
                [pscustomobject]@{
                    Drive = $_.DeviceID
                    SizeGb = if ($_.Size) { [math]::Round($_.Size / 1GB, 1) } else { 0 }
                    FreeGb = if ($_.FreeSpace) { [math]::Round($_.FreeSpace / 1GB, 1) } else { 0 }
                }
            })
            $netConfigs = @(Get-CimInstance -ClassName Win32_NetworkAdapterConfiguration -Filter 'IPEnabled = TRUE' -ErrorAction Stop)
            $ipAddresses = @($netConfigs | ForEach-Object { $_.IPAddress } | Where-Object { $_ -match '^\d{1,3}(\.\d{1,3}){3}$' } | Sort-Object -Unique)
            $macAddresses = @($netConfigs | ForEach-Object { $_.MACAddress } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Sort-Object -Unique)
            $lastBoot = $os.LastBootUpTime
            $uptime = if ($lastBoot) { $elapsed = New-TimeSpan -Start $lastBoot -End (Get-Date); "$($elapsed.Days)d $($elapsed.Hours)h $($elapsed.Minutes)min" } else { '' }
            $domainRole = switch ([int]$computer.DomainRole) {
                0 { 'Samodzielna stacja' } 1 { 'Stacja domenowa' } 2 { 'Serwer samodzielny' }
                3 { 'Serwer domenowy' } 4 { 'Kontroler domeny (BDC)' } 5 { 'Kontroler domeny (PDC)' }
                default { 'Nieznana' }
            }
            $rebootPending = $false
            $rebootPaths = @(
                'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending',
                'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired'
            )
            foreach ($registryPath in $rebootPaths) {
                if (Test-Path -LiteralPath $registryPath) { $rebootPending = $true; break }
            }
            if (-not $rebootPending) {
                $sessionManager = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager' -Name PendingFileRenameOperations -ErrorAction SilentlyContinue
                $rebootPending = $null -ne $sessionManager.PendingFileRenameOperations
            }
            [pscustomobject]@{
                ComputerName = [string]$env:COMPUTERNAME
                Status = 'Online'
                OperatingSystem = [string]$os.Caption
                Version = [string]$os.Version
                BuildNumber = [string]$os.BuildNumber
                LastBootUpTime = if ($lastBoot) { $lastBoot.ToString('yyyy-MM-dd HH:mm:ss') } else { '' }
                Uptime = $uptime
                CurrentUser = [string]$computer.UserName
                RebootPending = [bool]$rebootPending
                Manufacturer = [string]$computer.Manufacturer
                Model = [string]$computer.Model
                TotalMemoryGb = [math]::Round(([double]$computer.TotalPhysicalMemory / 1GB), 1)
                FreeMemoryGb = [math]::Round(([double]$os.FreePhysicalMemory * 1KB / 1GB), 1)
                Processor = [string]$processor.Name
                LogicalProcessors = [int]$computer.NumberOfLogicalProcessors
                IpAddresses = ($ipAddresses -join ', ')
                MacAddresses = ($macAddresses -join ', ')
                DomainRole = $domainRole
                DiskSummary = (($disks | ForEach-Object { "$($_.Drive) $($_.FreeGb)/$($_.SizeGb) GB wolne" }) -join '; ')
                ErrorMessage = ''
            }
        }
        catch {
            [pscustomobject]@{
                ComputerName = [string]$env:COMPUTERNAME
                Status = 'Niedostępny'
                OperatingSystem = '' ; Version = '' ; BuildNumber = '' ; LastBootUpTime = '' ; Uptime = ''
                CurrentUser = '' ; RebootPending = $false ; Manufacturer = '' ; Model = ''
                TotalMemoryGb = 0 ; FreeMemoryGb = 0 ; Processor = '' ; LogicalProcessors = 0
                IpAddresses = '' ; MacAddresses = '' ; DomainRole = '' ; DiskSummary = ''
                ErrorMessage = $_.Exception.Message
            }
        }
    })
}
catch { $results = @() }
# Invoke-Command dodaje PSComputerName z nazwą hosta używaną do połączenia
# (często FQDN), dlatego używamy jej jako klucza zgodnego z listą wejściową.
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
            ComputerName = $target ; Status = 'Niedostępny' ; OperatingSystem = '' ; Version = '' ; BuildNumber = ''
            LastBootUpTime = '' ; Uptime = '' ; CurrentUser = '' ; RebootPending = $false ; Manufacturer = '' ; Model = ''
            TotalMemoryGb = 0 ; FreeMemoryGb = 0 ; Processor = '' ; LogicalProcessors = 0 ; IpAddresses = ''
            MacAddresses = '' ; DomainRole = '' ; DiskSummary = ''
            ErrorMessage = 'Nie uzyskano odpowiedzi z komputera. Sprawdź WinRM, DNS i uprawnienia.'
        }
    }
}
ConvertTo-Json -InputObject @($results) -Depth 5 -Compress
