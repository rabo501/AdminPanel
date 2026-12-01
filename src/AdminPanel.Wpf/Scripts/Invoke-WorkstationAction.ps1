[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ComputerName,

    [Parameter(Mandatory = $true)]
    [ValidateSet('Restart', 'Shutdown', 'GpUpdate', 'ClearTempCache', 'LogoffSession', 'KillProcess', 'ServiceStart', 'ServiceStop', 'ServiceRestart', 'TestConnectivity')]
    [string]$Action,

    [int]$DelaySeconds = 60,
    [string]$Reason = 'Zaplanowana operacja administracyjna AdminPanel',
    [string]$TargetId = ''
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    if ($Action -eq 'TestConnectivity') {
        $pingOk = Test-Connection -ComputerName $ComputerName -Count 1 -Quiet -ErrorAction SilentlyContinue
        $ports = @(5985, 3389, 445)
        $results = @()
        foreach ($p in $ports) {
            $tcp = Test-NetConnection -ComputerName $ComputerName -Port $p -WarningAction SilentlyContinue -ErrorAction SilentlyContinue
            $results += "$p=$(if ($tcp.TcpTestSucceeded) { 'OK' } else { 'BRAK' })"
        }
        [pscustomobject]@{
            Success = $true
            ComputerName = $ComputerName
            Action = $Action
            Message = "Ping: $(if ($pingOk) { 'OK' } else { 'Brak odpowiedzi' }); Porty: $($results -join ', ')."
        } | ConvertTo-Json -Compress
        exit 0
    }

    $msg = Invoke-Command -ComputerName $ComputerName -ErrorAction Stop -ScriptBlock {
        param($act, $delay, $reasonText, $target)

        switch ($act) {
            'Restart' {
                $safeDelay = [Math]::Max(5, [Math]::Min(3600, [int]$delay))
                $safeReason = if ([string]::IsNullOrWhiteSpace($reasonText)) { 'Restart zainicjowany przez administratora' } else { $reasonText.Replace('"', '') }
                $null = & shutdown.exe /r /t $safeDelay /c $safeReason 2>&1
                if ($LASTEXITCODE -ne 0) { throw "shutdown.exe zakończył się kodem $LASTEXITCODE" }
                return "Zaplanowano restart za $safeDelay s."
            }
            'Shutdown' {
                $safeDelay = [Math]::Max(5, [Math]::Min(3600, [int]$delay))
                $safeReason = if ([string]::IsNullOrWhiteSpace($reasonText)) { 'Wyłączenie zainicjowane przez administratora' } else { $reasonText.Replace('"', '') }
                $null = & shutdown.exe /s /t $safeDelay /c $safeReason 2>&1
                if ($LASTEXITCODE -ne 0) { throw "shutdown.exe zakończył się kodem $LASTEXITCODE" }
                return "Zaplanowano wyłączenie systemu za $safeDelay s."
            }
            'GpUpdate' {
                $output = (& gpupdate.exe /force /wait:30 2>&1 | Out-String).Trim()
                return "Wykonano gpupdate /force. $output"
            }
            'ClearTempCache' {
                $cleanedMb = 0.0
                $paths = @("$env:SystemRoot\Temp", "$env:SystemRoot\SoftwareDistribution\Download")
                foreach ($p in $paths) {
                    if (Test-Path -LiteralPath $p) {
                        Get-ChildItem -LiteralPath $p -Force -ErrorAction SilentlyContinue | ForEach-Object {
                            try {
                                if (-not $_.PSIsContainer) { $cleanedMb += ($_.Length / 1MB) }
                                Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue
                            } catch { }
                        }
                    }
                }
                return "Wyczyszczono katalogi tymczasowe (zwolniono ok. $([math]::Round($cleanedMb, 1)) MB)."
            }
            'LogoffSession' {
                if ([string]::IsNullOrWhiteSpace($target)) {
                    $sessions = & quser.exe 2>&1
                    $ids = @()
                    foreach ($line in $sessions) {
                        if ($line -match '\s+(\d+)\s+(Active|Disc|Aktywne|Rozłącz)') {
                            $ids += $Matches[1]
                        }
                    }
                    if ($ids.Count -eq 0) { return 'Brak aktywnych sesji użytkownika do wylogowania.' }
                    foreach ($id in $ids) { & logoff.exe $id 2>&1 | Out-Null }
                    return "Wylogowano sesje o identyfikatorach: $($ids -join ', ')."
                } else {
                    $sessionId = [int]$target
                    & logoff.exe $sessionId 2>&1 | Out-Null
                    return "Wylogowano sesję ID $sessionId."
                }
            }
            'KillProcess' {
                $procId = [int]$target
                $proc = Get-Process -Id $procId -ErrorAction Stop
                $procName = $proc.ProcessName
                Stop-Process -Id $procId -Force -ErrorAction Stop
                return "Zakończono proces $procName (PID $procId)."
            }
            'ServiceStart' {
                Start-Service -Name $target -ErrorAction Stop
                $svc = Get-Service -Name $target -ErrorAction Stop
                return "Uruchomiono usługę $($svc.Name) (stan: $($svc.Status))."
            }
            'ServiceStop' {
                Stop-Service -Name $target -Force -ErrorAction Stop
                $svc = Get-Service -Name $target -ErrorAction Stop
                return "Zatrzymano usługę $($svc.Name) (stan: $($svc.Status))."
            }
            'ServiceRestart' {
                Restart-Service -Name $target -Force -ErrorAction Stop
                $svc = Get-Service -Name $target -ErrorAction Stop
                return "Zrestartowano usługę $($svc.Name) (stan: $($svc.Status))."
            }
        }
    } -ArgumentList $Action, $DelaySeconds, $Reason, $TargetId

    [pscustomobject]@{
        Success = $true
        ComputerName = $ComputerName
        Action = $Action
        Message = [string]$msg
    } | ConvertTo-Json -Compress
}
catch {
    [pscustomobject]@{
        Success = $false
        ComputerName = $ComputerName
        Action = $Action
        Message = $_.Exception.Message
    } | ConvertTo-Json -Compress
    exit 1
}
