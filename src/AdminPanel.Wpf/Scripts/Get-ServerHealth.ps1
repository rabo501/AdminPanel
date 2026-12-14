[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ComputerNames,
    [int]$DiskWarningPercent = 15,
    [int]$CertExpiryDays = 30,
    [ValidateRange(1, 32)]
    [int]$ThrottleLimit = 5
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$targets = @($ComputerNames -split '[,;]' | ForEach-Object { $_.Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique)
if ($targets.Count -eq 0) { throw 'Nie wskazano serwerów do diagnostyki.' }

$resultsByName = @{}
$sessionOption = New-PSSessionOption -OpenTimeout 15000 -OperationTimeout 180000 -CancelTimeout 15000
try {
    $remoteResults = @(
        Invoke-Command -ComputerName $targets -ThrottleLimit $ThrottleLimit -SessionOption $sessionOption -ErrorAction SilentlyContinue -ScriptBlock {
            $remoteDiskWarningPercent = $using:DiskWarningPercent
            $remoteCertExpiryDays = $using:CertExpiryDays
            $ErrorActionPreference = 'Stop'
            try {
                $os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop
                $computer = Get-CimInstance -ClassName Win32_ComputerSystem -ErrorAction Stop
                $disks = @(
                    Get-CimInstance -ClassName Win32_LogicalDisk -Filter "DriveType = 3" -ErrorAction Stop |
                    ForEach-Object {
                        $sizeGb = if ($_.Size) { [math]::Round($_.Size / 1GB, 1) } else { 0 }
                        $freeGb = if ($_.FreeSpace) { [math]::Round($_.FreeSpace / 1GB, 1) } else { 0 }
                        $freePct = if ($_.Size -and $_.Size -gt 0) { [math]::Round(($_.FreeSpace / $_.Size) * 100.0, 1) } else { 0 }
                        [pscustomobject]@{
                            Drive = [string]$_.DeviceID; VolumeName = [string]$_.VolumeName
                            SizeGb = $sizeGb; FreeGb = $freeGb; FreePercent = $freePct
                            IsLow = ($freePct -lt $remoteDiskWarningPercent)
                        }
                    }
                )
                $allServices = @(
                    Get-CimInstance -ClassName Win32_Service -ErrorAction Stop |
                    Sort-Object Name |
                    ForEach-Object {
                        [pscustomobject]@{
                            Name = [string]$_.Name; DisplayName = [string]$_.DisplayName
                            State = [string]$_.State; StartMode = [string]$_.StartMode
                            StartName = [string]$_.StartName
                        }
                    }
                )
                $stoppedAuto = @($allServices | Where-Object { $_.StartMode -eq 'Auto' -and $_.State -ne 'Running' })
                $netConfigs = @(Get-CimInstance -ClassName Win32_NetworkAdapterConfiguration -Filter "IPEnabled = TRUE" -ErrorAction Stop)
                $ipAddresses = @($netConfigs | ForEach-Object { $_.IPAddress } | Where-Object { $_ -match '^\d{1,3}(\.\d{1,3}){3}$' } | Sort-Object -Unique)
                $macAddresses = @($netConfigs | ForEach-Object { $_.MACAddress } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Sort-Object -Unique)
                $lastBoot = $os.LastBootUpTime
                $uptime = if ($lastBoot) {
                    $elapsed = New-TimeSpan -Start $lastBoot -End (Get-Date)
                    "$($elapsed.Days)d $($elapsed.Hours)h $($elapsed.Minutes)min"
                } else { '' }

                $paths = @(
                    'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending',
                    'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired'
                )
                $reboot = $false
                foreach ($p in $paths) { if (Test-Path -LiteralPath $p) { $reboot = $true } }
                if (-not $reboot) {
                    $sm = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager' -Name PendingFileRenameOperations -ErrorAction SilentlyContinue
                    if ($null -ne $sm.PendingFileRenameOperations) { $reboot = $true }
                }

                $now = Get-Date
                $threshold = $now.AddDays($remoteCertExpiryDays)
                $certs = @(
                    Get-ChildItem -Path 'Cert:\LocalMachine\My' -ErrorAction SilentlyContinue |
                    Where-Object { $_.NotAfter -le $threshold } | Sort-Object NotAfter |
                    ForEach-Object {
                        [pscustomobject]@{
                            Subject = [string]$_.Subject; Issuer = [string]$_.Issuer
                            Thumbprint = [string]$_.Thumbprint
                            NotAfter = $_.NotAfter.ToString('yyyy-MM-dd HH:mm')
                            DaysRemaining = [int][math]::Floor(($_.NotAfter - $now).TotalDays)
                        }
                    }
                )

                $failedTasks = @()
                try {
                    $failedTasks = @(
                        Get-ScheduledTask -ErrorAction SilentlyContinue |
                        Where-Object { $_.State -ne 'Disabled' } |
                        ForEach-Object {
                            $info = Get-ScheduledTaskInfo -InputObject $_ -ErrorAction SilentlyContinue
                            if ($info -and $info.LastTaskResult -ne 0 -and $info.LastTaskResult -ne 267009 -and $info.LastTaskResult -ne 267011) {
                                [pscustomobject]@{
                                    TaskName = [string]$_.TaskName; TaskPath = [string]$_.TaskPath
                                    State = [string]$_.State
                                    LastRunTime = if ($info.LastRunTime) { $info.LastRunTime.ToString('yyyy-MM-dd HH:mm') } else { '' }
                                    LastTaskResult = [int64]$info.LastTaskResult
                                }
                            }
                        } | Select-Object -First 30
                    )
                } catch { }

                $rdpSessions = @()
                try {
                    $quserLines = & quser.exe 2>$null
                    foreach ($line in ($quserLines | Select-Object -Skip 1)) {
                        $trimmed = ($line -replace '^>', ' ').Trim()
                        if ($trimmed -match '^(\S+)\s+(\S+)?\s*(\d+)\s+(\S+)\s+(\S+)\s+(.+)$') {
                            $rdpSessions += [pscustomobject]@{
                                UserName = $Matches[1]; SessionName = [string]$Matches[2]
                                Id = [int]$Matches[3]; State = $Matches[4]
                                IdleTime = $Matches[5]; LogonTime = $Matches[6].Trim()
                            }
                        }
                    }
                } catch { }

                $smbCount = 0
                $smbOpenFiles = @()
                try {
                    $smbCount = @(Get-SmbSession -ErrorAction SilentlyContinue).Count
                    $smbOpenFiles = @(
                        Get-SmbOpenFile -ErrorAction SilentlyContinue | Select-Object -First 100 |
                        ForEach-Object {
                            [pscustomobject]@{
                                FileId = [uint64]$_.FileId; Path = [string]$_.Path
                                ClientUserName = [string]$_.ClientUserName
                                ClientComputerName = [string]$_.ClientComputerName
                            }
                        }
                    )
                } catch { }

                $recentEvents = @()
                try {
                    $since = (Get-Date).AddHours(-48)
                    $recentEvents = @(
                        Get-WinEvent -FilterHashtable @{ LogName = @('System', 'Application'); Level = @(1, 2); StartTime = $since } -MaxEvents 40 -ErrorAction SilentlyContinue |
                        ForEach-Object {
                            $msgText = ([string]$_.Message -replace '\s+', ' ').Trim()
                            if ($msgText.Length -gt 240) { $msgText = $msgText.Substring(0, 240) + '...' }
                            [pscustomobject]@{
                                LogName = [string]$_.LogName
                                TimeCreated = if ($_.TimeCreated) { $_.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss') } else { '' }
                                Level = [string]$_.LevelDisplayName; Source = [string]$_.ProviderName
                                EventId = [int]$_.Id; Message = $msgText
                            }
                        }
                    )
                } catch { }

                $roles = ''
                try {
                    if (Get-Command Get-WindowsFeature -ErrorAction SilentlyContinue) {
                        $installed = @(Get-WindowsFeature -ErrorAction SilentlyContinue | Where-Object { $_.Installed -and $_.FeatureType -eq 'Role' } | Select-Object -ExpandProperty DisplayName)
                        $roles = $installed -join ', '
                    }
                } catch { }

                [pscustomobject]@{
                    ComputerName = $env:COMPUTERNAME; Status = 'Online'
                    OperatingSystem = [string]$os.Caption; Uptime = $uptime
                    LastBootUpTime = if ($lastBoot) { $lastBoot.ToString('yyyy-MM-dd HH:mm:ss') } else { '' }
                    RebootPending = [bool]$reboot
                    TotalMemoryGb = [math]::Round(([double]$computer.TotalPhysicalMemory / 1GB), 1)
                    FreeMemoryGb = [math]::Round(([double]$os.FreePhysicalMemory * 1KB / 1GB), 1)
                    IpAddresses = ($ipAddresses -join ', '); MacAddresses = ($macAddresses -join ', ')
                    SmbSessionsCount = [int]$smbCount; RolesSummary = [string]$roles
                    Disks = $disks; AllServices = $allServices; StoppedAutoServices = $stoppedAuto
                    ExpiringCertificates = @($certs); FailedScheduledTasks = @($failedTasks)
                    ActiveRdpSessions = @($rdpSessions); SmbOpenFiles = @($smbOpenFiles)
                    RecentEvents = @($recentEvents); ErrorMessage = ''
                }
            }
            catch {
                [pscustomobject]@{
                    ComputerName = $env:COMPUTERNAME; Status = 'Niedostępny'
                    OperatingSystem = ''; Uptime = ''; LastBootUpTime = ''; RebootPending = $false
                    TotalMemoryGb = 0; FreeMemoryGb = 0; IpAddresses = ''; MacAddresses = ''
                    SmbSessionsCount = 0; RolesSummary = ''; Disks = @(); AllServices = @()
                    StoppedAutoServices = @(); ExpiringCertificates = @(); FailedScheduledTasks = @()
                    ActiveRdpSessions = @(); SmbOpenFiles = @(); RecentEvents = @()
                    ErrorMessage = $_.Exception.Message
                }
            }
        }
    )

    foreach ($item in $remoteResults) {
        if (-not [string]::IsNullOrWhiteSpace([string]$item.PSComputerName)) { $resultsByName[[string]$item.PSComputerName] = $item }
        if (-not [string]::IsNullOrWhiteSpace([string]$item.ComputerName)) { $resultsByName[[string]$item.ComputerName] = $item }
    }
}
catch {
    $batchError = $_.Exception.Message
}

$results = @(
    foreach ($target in $targets) {
        $item = $resultsByName[$target]
        if ($null -eq $item) { $item = $resultsByName[($target -split '\.')[0]] }
        if ($null -eq $item) {
            [pscustomobject]@{
                ComputerName = $target; Status = 'Niedostępny'; OperatingSystem = ''
                Uptime = ''; LastBootUpTime = ''; RebootPending = $false
                TotalMemoryGb = 0; FreeMemoryGb = 0; IpAddresses = ''; MacAddresses = ''
                SmbSessionsCount = 0; RolesSummary = ''; Disks = @(); AllServices = @()
                StoppedAutoServices = @(); ExpiringCertificates = @(); FailedScheduledTasks = @()
                ActiveRdpSessions = @(); SmbOpenFiles = @(); RecentEvents = @()
                ErrorMessage = if ($batchError) { $batchError } else { 'Serwer nie zwrócił wyniku diagnostyki.' }
            }
            continue
        }

        $item.ComputerName = $target
        $item
    }
)
ConvertTo-Json -InputObject @($results) -Depth 7 -Compress
