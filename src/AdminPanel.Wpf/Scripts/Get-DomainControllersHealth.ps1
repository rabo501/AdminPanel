[CmdletBinding()]
param(
    [string]$DomainController
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $dcParams = @{ Filter = '*' }
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) {
        $dcParams.Server = $DomainController
    }

    $dcs = @(Get-ADDomainController @dcParams | Sort-Object Name)
    $results = @()

    foreach ($dc in $dcs) {
        $hostName = [string]$dc.HostName
        if ([string]::IsNullOrWhiteSpace($hostName) -or $hostName -notmatch '^[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}$') {
            $results += [pscustomobject]@{
                Name = [string]$dc.Name
                HostName = $hostName
                Site = [string]$dc.Site
                IpAddress = [string]$dc.IPv4Address
                IsGlobalCatalog = [bool]$dc.IsGlobalCatalog
                ReplicationStatus = 'Błąd walidacji'
                TimeStatus = 'Pominięto'
                CoreServicesStatus = 'Pominięto'
                Details = 'Nieprawidłowa nazwa hosta kontrolera domeny.'
            }
            continue
        }
        $replStatus = 'OK'
        $replDetails = 'Brak błędów replikacji'
        try {
            $failures = @(Get-ADReplicationFailure -Target $hostName -ErrorAction Stop)
            if ($failures.Count -gt 0) {
                $totalFails = ($failures | Measure-Object -Property FailureCount -Sum).Sum
                $replStatus = "Błędy ($totalFails)"
                $replDetails = ($failures | Select-Object -First 3 | ForEach-Object {
                    "$($_.Partner): błąd $($_.LastError) (licznik: $($_.FailureCount))"
                }) -join '; '
            }
        }
        catch {
            $replStatus = 'Nieznany'
            $replDetails = $_.Exception.Message
        }

        $svcIssues = @()
        foreach ($svcName in @('NTDS', 'DNS', 'Netlogon', 'W32Time', 'DFSR')) {
            try {
                $s = Get-Service -ComputerName $hostName -Name $svcName -ErrorAction Stop
                if ($s.Status -ne 'Running') {
                    $svcIssues += "$svcName=$($s.Status)"
                }
            }
            catch {
                $svcIssues += "$svcName=Błąd"
            }
        }
        $svcStatus = if ($svcIssues.Count -eq 0) { 'Wszystkie działają' } else { $svcIssues -join ', ' }

        $dnsStatus = 'Nieznany'
        try { Resolve-DnsName -Name $hostName -Type A -ErrorAction Stop | Out-Null; $dnsStatus = 'OK' }
        catch { $dnsStatus = 'Błąd DNS' }

        $winRmStatus = 'Nieznany'
        try { Test-WSMan -ComputerName $hostName -ErrorAction Stop | Out-Null; $winRmStatus = 'Dostępny' }
        catch { $winRmStatus = 'Niedostępny' }

        $timeStatus = 'Nieznany'
        try {
            $w32 = (& w32tm.exe /stripchart /computer:$hostName /samples:1 /dataonly 2>&1 | Out-String)
            if ($w32 -match '([+-]?\d+[.,]\d+s)') {
                $timeStatus = "Odchyłka $($Matches[1])"
            }
            elseif ($LASTEXITCODE -eq 0) {
                $timeStatus = 'OK'
            }
            else {
                $timeStatus = 'Brak odpowiedzi NTP'
            }
        }
        catch {
            $timeStatus = 'Błąd sprawdzania czasu'
        }

        $results += [pscustomobject]@{
            Name = [string]$dc.Name
            HostName = $hostName
            Site = [string]$dc.Site
            IpAddress = [string]$dc.IPv4Address
            IsGlobalCatalog = [bool]$dc.IsGlobalCatalog
            ReplicationStatus = $replStatus
            TimeStatus = $timeStatus
            CoreServicesStatus = $svcStatus
            DnsStatus = $dnsStatus
            WinRmStatus = $winRmStatus
            Details = $replDetails
        }
    }

    $dhcpStatus = 'Moduł DHCP nie jest dostępny'
    $dhcpServers = @()
    try {
        if (Get-Module -ListAvailable -Name DhcpServer) {
            Import-Module DhcpServer -ErrorAction Stop
            $dhcpServers = @(Get-DhcpServerInDC -ErrorAction Stop | ForEach-Object {
                [pscustomobject]@{ DnsName = [string]$_.DnsName; IpAddress = [string]$_.IPAddress }
            })
            $dhcpStatus = if ($dhcpServers.Count -gt 0) { "Autoryzowane serwery: $($dhcpServers.Count)" } else { 'Brak autoryzowanych serwerów DHCP' }
        }
    } catch { $dhcpStatus = "Błąd odczytu DHCP: $($_.Exception.Message)" }

    [pscustomobject]@{
        DomainControllers = $results
        DhcpStatus = $dhcpStatus
        DhcpServers = $dhcpServers
    } | ConvertTo-Json -Depth 5 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
