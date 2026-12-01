[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ComputerName
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$cimSession = $null
try {
    $cimSession = New-CimSession -ComputerName $ComputerName -ErrorAction Stop
    $os = Get-CimInstance -CimSession $cimSession -ClassName Win32_OperatingSystem -ErrorAction Stop
    $computer = Get-CimInstance -CimSession $cimSession -ClassName Win32_ComputerSystem -ErrorAction Stop
    $processor = Get-CimInstance -CimSession $cimSession -ClassName Win32_Processor -ErrorAction Stop |
        Select-Object -First 1

    $disks = @(Get-CimInstance -CimSession $cimSession -ClassName Win32_LogicalDisk -Filter "DriveType = 3" -ErrorAction Stop |
        ForEach-Object {
            [pscustomobject]@{
                Drive = $_.DeviceID
                SizeGb = if ($_.Size) { [math]::Round($_.Size / 1GB, 1) } else { 0 }
                FreeGb = if ($_.FreeSpace) { [math]::Round($_.FreeSpace / 1GB, 1) } else { 0 }
            }
        })

    $netConfigs = @(Get-CimInstance -CimSession $cimSession -ClassName Win32_NetworkAdapterConfiguration -Filter "IPEnabled = TRUE" -ErrorAction Stop)
    $ipAddresses = @(
        $netConfigs |
        ForEach-Object { $_.IPAddress } |
        Where-Object { $_ -match '^\d{1,3}(\.\d{1,3}){3}$' } |
        Sort-Object -Unique
    )
    $macAddresses = @(
        $netConfigs |
        ForEach-Object { $_.MACAddress } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        Sort-Object -Unique
    )

    $lastBoot = $os.LastBootUpTime
    $uptime = if ($lastBoot) {
        $elapsed = New-TimeSpan -Start $lastBoot -End (Get-Date)
        "$($elapsed.Days)d $($elapsed.Hours)h $($elapsed.Minutes)min"
    } else { '' }

    $totalMemoryGb = [math]::Round(([double]$computer.TotalPhysicalMemory / 1GB), 1)
    $freeMemoryGb = [math]::Round(([double]$os.FreePhysicalMemory * 1KB / 1GB), 1)

    $domainRole = switch ([int]$computer.DomainRole) {
        0 { 'Samodzielna stacja' }
        1 { 'Stacja domenowa' }
        2 { 'Serwer samodzielny' }
        3 { 'Serwer domenowy' }
        4 { 'Kontroler domeny (BDC)' }
        5 { 'Kontroler domeny (PDC)' }
        default { 'Nieznana' }
    }

    $rebootPending = [bool](Invoke-Command -ComputerName $ComputerName -ErrorAction Stop -ScriptBlock {
        $paths = @(
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending',
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired'
        )
        foreach ($path in $paths) {
            if (Test-Path -LiteralPath $path) { return $true }
        }
        $sessionManager = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager' -Name PendingFileRenameOperations -ErrorAction SilentlyContinue
        return ($null -ne $sessionManager.PendingFileRenameOperations)
    })

    $result = [pscustomobject]@{
        ComputerName = $ComputerName
        Status = 'Online'
        OperatingSystem = [string]$os.Caption
        Version = [string]$os.Version
        BuildNumber = [string]$os.BuildNumber
        LastBootUpTime = if ($lastBoot) { $lastBoot.ToString('yyyy-MM-dd HH:mm:ss') } else { '' }
        Uptime = $uptime
        CurrentUser = [string]$computer.UserName
        RebootPending = $rebootPending
        Manufacturer = [string]$computer.Manufacturer
        Model = [string]$computer.Model
        TotalMemoryGb = $totalMemoryGb
        FreeMemoryGb = $freeMemoryGb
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
    $result = [pscustomobject]@{
        ComputerName = $ComputerName
        Status = 'Niedostępny'
        OperatingSystem = ''
        Version = ''
        BuildNumber = ''
        LastBootUpTime = ''
        Uptime = ''
        CurrentUser = ''
        RebootPending = $false
        Manufacturer = ''
        Model = ''
        TotalMemoryGb = 0
        FreeMemoryGb = 0
        Processor = ''
        LogicalProcessors = 0
        IpAddresses = ''
        MacAddresses = ''
        DomainRole = ''
        DiskSummary = ''
        ErrorMessage = $_.Exception.Message
    }
}
finally {
    if ($null -ne $cimSession) {
        Remove-CimSession -CimSession $cimSession -ErrorAction SilentlyContinue
    }
}

$result | ConvertTo-Json -Depth 5 -Compress
