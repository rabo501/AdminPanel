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
    $ports = @(
        @{ Service = 'WinRM (HTTP)'; Port = 5985 },
        @{ Service = 'RDP'; Port = 3389 },
        @{ Service = 'SMB'; Port = 445 }
    )
    $connectivity = @(
        foreach ($p in $ports) {
            $t = Test-NetConnection -ComputerName $ComputerName -Port $p.Port -WarningAction SilentlyContinue -ErrorAction SilentlyContinue
            [pscustomobject]@{
                Service = $p.Service
                Port = [int]$p.Port
                Reachable = [bool]$t.TcpTestSucceeded
            }
        }
    )

    $cimSession = New-CimSession -ComputerName $ComputerName -ErrorAction Stop

    $services = @(
        Get-CimInstance -CimSession $cimSession -ClassName Win32_Service -ErrorAction Stop |
        Sort-Object Name |
        ForEach-Object {
            [pscustomobject]@{
                Name = [string]$_.Name
                DisplayName = [string]$_.DisplayName
                State = [string]$_.State
                StartMode = [string]$_.StartMode
                StartName = [string]$_.StartName
            }
        }
    )

    $shares = @(
        Get-CimInstance -CimSession $cimSession -ClassName Win32_Share -ErrorAction Stop |
        Sort-Object Name |
        ForEach-Object {
            [pscustomobject]@{
                Name = [string]$_.Name
                Path = [string]$_.Path
                Description = [string]$_.Description
            }
        }
    )

    $remoteData = Invoke-Command -ComputerName $ComputerName -ErrorAction Stop -ScriptBlock {
        $procs = @(
            Get-Process -ErrorAction SilentlyContinue |
            Sort-Object WorkingSet64 -Descending |
            Select-Object -First 40 |
            ForEach-Object {
                [pscustomobject]@{
                    ProcessId = [int]$_.Id
                    Name = [string]$_.ProcessName
                    WorkingSetMb = [math]::Round($_.WorkingSet64 / 1MB, 1)
                    CpuSeconds = if ($_.CPU) { [math]::Round([double]$_.CPU, 1) } else { 0 }
                    CommandLine = ''
                }
            }
        )

        $since = (Get-Date).AddHours(-48)
        $events = @(
            Get-WinEvent -FilterHashtable @{ LogName = @('System', 'Application'); Level = @(1, 2, 3); StartTime = $since } -MaxEvents 35 -ErrorAction SilentlyContinue |
            ForEach-Object {
                $msg = if ($_.Message) { ($_.Message -replace '\s+', ' ').Trim() } else { '' }
                if ($msg.Length -gt 240) { $msg = $msg.Substring(0, 240) + '...' }
                [pscustomobject]@{
                    LogName = [string]$_.LogName
                    TimeCreated = $_.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss')
                    Level = switch ($_.Level) { 1 { 'Krytyczny' } 2 { 'Błąd' } 3 { 'Ostrzeżenie' } default { [string]$_.LevelDisplayName } }
                    Source = [string]$_.ProviderName
                    EventId = [int]$_.Id
                    Message = $msg
                }
            }
        )

        $regPaths = @(
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
            'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*'
        )
        $software = @(
            Get-ItemProperty -Path $regPaths -ErrorAction SilentlyContinue |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_.DisplayName) } |
            Sort-Object DisplayName -Unique |
            Select-Object -First 150 |
            ForEach-Object {
                [pscustomobject]@{
                    Name = [string]$_.DisplayName
                    Version = [string]$_.DisplayVersion
                    Publisher = [string]$_.Publisher
                    InstallDate = [string]$_.InstallDate
                }
            }
        )

        [pscustomobject]@{
            Processes = $procs
            Events = $events
            InstalledSoftware = $software
        }
    }

    [pscustomobject]@{
        ComputerName = $ComputerName
        Success = $true
        ErrorMessage = ''
        Processes = @($remoteData.Processes)
        Services = $services
        Events = @($remoteData.Events)
        InstalledSoftware = @($remoteData.InstalledSoftware)
        Shares = $shares
        ConnectivityChecks = $connectivity
    } | ConvertTo-Json -Depth 6 -Compress
}
catch {
    [pscustomobject]@{
        ComputerName = $ComputerName
        Success = $false
        ErrorMessage = $_.Exception.Message
        Processes = @()
        Services = @()
        Events = @()
        InstalledSoftware = @()
        Shares = @()
        ConnectivityChecks = @()
    } | ConvertTo-Json -Depth 5 -Compress
}
finally {
    if ($null -ne $cimSession) {
        Remove-CimSession -CimSession $cimSession -ErrorAction SilentlyContinue
    }
}
