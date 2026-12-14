[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}$')][string]$ComputerName,
    [string]$PortsCsv = '5985,5986,445,3389'
)
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$ports = @($PortsCsv -split ',' | ForEach-Object { [int]$_.Trim() } | Where-Object { $_ -ge 1 -and $_ -le 65535 } | Select-Object -Unique)
$names = @{ 5985='WinRM HTTP'; 5986='WinRM HTTPS'; 445='SMB'; 3389='RDP'; 53='DNS'; 135='RPC' }
$dnsOk = $false
$address = ''
$dnsError = ''
try {
    $parsedIp = $null
    if ([System.Net.IPAddress]::TryParse($ComputerName, [ref]$parsedIp)) {
        $address = $parsedIp.IPAddressToString
        $dnsOk = $true
    }
    else {
        $resolved = @(Resolve-DnsName -Name $ComputerName -ErrorAction Stop | Where-Object { $_.Type -in @('A','AAAA') })
        if ($resolved.Count -gt 0) { $address = ($resolved | ForEach-Object { $_.IPAddress }) -join ', '; $dnsOk = $true }
    }
} catch { $dnsError = $_.Exception.Message }
$pingOk = $false
$roundTrip = $null
try {
    $reply = Test-Connection -ComputerName $ComputerName -Count 2 -ErrorAction Stop | Select-Object -First 1
    if ($null -ne $reply) { $pingOk = $true; $roundTrip = [double]$reply.ResponseTime }
} catch { }
$checks = @(
    foreach ($port in $ports) {
        $test = Test-NetConnection -ComputerName $ComputerName -Port $port -WarningAction SilentlyContinue -InformationLevel Quiet -ErrorAction SilentlyContinue
        [pscustomobject]@{ Port=[int]$port; Open=[bool]$test; Service=if ($names.ContainsKey($port)) {$names[$port]} else {'TCP'} }
    }
)
$winrmHttp = [bool]($checks | Where-Object { $_.Port -eq 5985 -and $_.Open })
$winrmHttps = [bool]($checks | Where-Object { $_.Port -eq 5986 -and $_.Open })
[pscustomobject]@{
    ComputerName=$ComputerName; ResolvedAddress=$address; DnsSucceeded=$dnsOk
    PingSucceeded=$pingOk; RoundTripMs=$roundTrip
    WinRmHttp=$winrmHttp; WinRmHttps=$winrmHttps; Ports=@($checks)
    ErrorMessage=$dnsError
} | ConvertTo-Json -Depth 4 -Compress
