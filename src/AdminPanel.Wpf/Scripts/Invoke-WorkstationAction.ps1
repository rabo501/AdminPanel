[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}$')]
    [string]$ComputerName,

    [Parameter(Mandatory = $true)]
    [ValidateSet(
        'Restart', 'Shutdown', 'GpUpdate', 'ClearTempCache', 'LogoffSession',
        'KillProcess', 'ServiceStart', 'ServiceStop', 'ServiceRestart', 'TestConnectivity',
        'SendMessage', 'RestartPrintSpooler', 'FlushDns', 'GetGpResult',
        'InstallPackage', 'CleanOldUserProfiles', 'CloseSmbOpenFile'
    )]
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
                $cleanReason = if ([string]::IsNullOrWhiteSpace($reasonText)) { 'Restart zainicjowany przez administratora' } else { ($reasonText -replace '[\r\n\0"]', ' ').Trim() }
                if ([string]::IsNullOrWhiteSpace($cleanReason)) { $cleanReason = 'Restart zainicjowany przez administratora' }
                $safeReason = if ($cleanReason.Length -gt 512) { $cleanReason.Substring(0, 512) } else { $cleanReason }
                $null = & shutdown.exe /r /t $safeDelay /c $safeReason 2>&1
                if ($LASTEXITCODE -ne 0) { throw "shutdown.exe zakończył się kodem $LASTEXITCODE" }
                return "Zaplanowano restart za $safeDelay s."
            }
            'Shutdown' {
                $safeDelay = [Math]::Max(5, [Math]::Min(3600, [int]$delay))
                $cleanReason = if ([string]::IsNullOrWhiteSpace($reasonText)) { 'Wyłączenie zainicjowane przez administratora' } else { ($reasonText -replace '[\r\n\0"]', ' ').Trim() }
                if ([string]::IsNullOrWhiteSpace($cleanReason)) { $cleanReason = 'Wyłączenie zainicjowane przez administratora' }
                $safeReason = if ($cleanReason.Length -gt 512) { $cleanReason.Substring(0, 512) } else { $cleanReason }
                $null = & shutdown.exe /s /t $safeDelay /c $safeReason 2>&1
                if ($LASTEXITCODE -ne 0) { throw "shutdown.exe zakończył się kodem $LASTEXITCODE" }
                return "Zaplanowano wyłączenie systemu za $safeDelay s."
            }
            'GpUpdate' {
                $output = (& gpupdate.exe /force /wait:30 2>&1 | Out-String).Trim()
                return "Wykonano gpupdate /force. $output"
            }
            'GetGpResult' {
                $output = (& gpresult.exe /r 2>&1 | Out-String).Trim()
                return $output
            }
            'SendMessage' {
                $cleanMsg = if ($null -eq $reasonText) { '' } else { ($reasonText -replace '[\r\n\0"]', ' ').Trim() }
                if ([string]::IsNullOrWhiteSpace($cleanMsg)) {
                    throw 'Treść komunikatu nie może być pusta.'
                }
                $safeMsg = if ($cleanMsg.Length -gt 512) { $cleanMsg.Substring(0, 512) } else { $cleanMsg }
                $out = (& msg.exe * /TIME:120 $safeMsg 2>&1 | Out-String).Trim()
                if ($LASTEXITCODE -ne 0) {
                    if ($out -match 'not exist|nie istnieje|Brak') {
                        return 'Brak aktywnych sesji użytkowników do wyświetlenia komunikatu.'
                    }
                    throw "msg.exe zakończył się kodem $LASTEXITCODE ($out)"
                }
                return "Wysłano komunikat do aktywnych sesji."
            }
            'RestartPrintSpooler' {
                Stop-Service -Name 'Spooler' -Force -ErrorAction Stop
                $spoolDir = Join-Path $env:SystemRoot 'System32\spool\PRINTERS'
                $removed = 0
                if (Test-Path -LiteralPath $spoolDir) {
                    Get-ChildItem -LiteralPath $spoolDir -Force -ErrorAction SilentlyContinue | ForEach-Object {
                        try {
                            Remove-Item -LiteralPath $_.FullName -Force -Recurse -ErrorAction Stop
                            $removed++
                        } catch { }
                    }
                }
                Start-Service -Name 'Spooler' -ErrorAction Stop
                return "Zrestartowano usługę Spooler i usunięto $removed plików z kolejki wydruku."
            }
            'FlushDns' {
                $ipOut = (& ipconfig.exe /flushdns 2>&1 | Out-String).Trim()
                if (Get-Command Clear-DnsClientCache -ErrorAction SilentlyContinue) {
                    Clear-DnsClientCache -ErrorAction SilentlyContinue
                }
                return "Wyczyszczono lokalną pamięć podręczną DNS. $ipOut"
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
                return "Wyczyszczono katalogi tymczasowe (zwoliono ok. $([math]::Round($cleanedMb, 1)) MB)."
            }
            'InstallPackage' {
                if ([string]::IsNullOrWhiteSpace($target)) {
                    throw 'Podaj ścieżkę instalatora (.msi / .exe) lub identyfikator winget:NazwaPaczki.'
                }
                $pkg = $target.Trim()
                if ($pkg.StartsWith('winget:', [StringComparison]::OrdinalIgnoreCase)) {
                    $wingetId = $pkg.Substring(7).Trim()
                    if ([string]::IsNullOrWhiteSpace($wingetId) -or $wingetId -notmatch '^[a-zA-Z0-9][a-zA-Z0-9._-]{0,127}$') {
                        throw 'Nieprawidłowy identyfikator paczki winget.'
                    }
                    $wingetExe = Get-Command winget.exe -ErrorAction SilentlyContinue
                    if (-not $wingetExe) { throw 'Na stacji docelowej nie znaleziono narzędzia winget.exe.' }
                    $out = (& winget.exe install --id $wingetId --exact --silent --accept-package-agreements --accept-source-agreements 2>&1 | Out-String).Trim()
                    if ($LASTEXITCODE -ne 0) {
                        throw "winget zakończył się kodem $LASTEXITCODE. $out"
                    }
                    return "Zainstalowano paczkę winget: $wingetId."
                }
                if ($pkg -match '["|&;`$<>]' -or $pkg -match '[\r\n\0]') {
                    throw 'Ścieżka instalatora zawiera niedozwolone znaki.'
                }
                if (-not [System.IO.Path]::IsPathRooted($pkg)) {
                    throw 'Ścieżka instalatora musi być pełną ścieżką lokalną lub UNC.'
                }
                $ext = [System.IO.Path]::GetExtension($pkg).ToLowerInvariant()
                if ($ext -notin @('.msi', '.exe')) {
                    throw 'Dozwolone są wyłącznie instalatory z rozszerzeniem .msi lub .exe.'
                }
                if (-not (Test-Path -LiteralPath $pkg -PathType Leaf)) {
                    throw "Nie znaleziono pliku instalatora pod ścieżką: $pkg (sprawdź uprawnienia dostępu sieciowego)."
                }
                $extraTokens = @()
                if (-not [string]::IsNullOrWhiteSpace($reasonText)) {
                    $rawExtra = $reasonText.Trim()
                    if ($rawExtra -match '["|&;`$<>]' -or $rawExtra -match '[\r\n\0]') {
                        throw 'Dodatkowe argumenty instalatora zawierają niedozwolone znaki.'
                    }
                    $extraTokens = @($rawExtra -split '\s+' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
                }
                if ($ext -eq '.msi') {
                    [string[]]$msiArgs = @('/i', "`"$pkg`"", '/qn', '/norestart') + $extraTokens
                    $proc = Start-Process -FilePath 'msiexec.exe' -ArgumentList $msiArgs -Wait -PassThru -ErrorAction Stop
                    if ($proc.ExitCode -notin @(0, 3010)) {
                        throw "Instalacja MSI zakończyła się kodem $($proc.ExitCode)."
                    }
                    $rebootNote = if ($proc.ExitCode -eq 3010) { ' (wymagany restart)' } else { '' }
                    return "Zainstalowano pakiet MSI: $pkg$rebootNote."
                }
                [string[]]$exeArgs = if ($extraTokens.Count -gt 0) { $extraTokens } else { @('/S') }
                $exeProc = Start-Process -FilePath $pkg -ArgumentList $exeArgs -Wait -PassThru -ErrorAction Stop
                if ($exeProc.ExitCode -notin @(0, 3010)) {
                    throw "Instalator zakończył się kodem $($exeProc.ExitCode)."
                }
                return "Uruchomiono instalator $pkg (kod wyjścia: $($exeProc.ExitCode))."
            }
            'CleanOldUserProfiles' {
                $days = [Math]::Max(7, [int]$delay)
                $cutoff = (Get-Date).AddDays(-$days)
                $profiles = @(
                    Get-CimInstance -ClassName Win32_UserProfile -ErrorAction Stop |
                    Where-Object {
                        -not $_.Special -and
                        -not $_.Loaded -and
                        $_.LocalPath -and
                        $_.LastUseTime -and
                        $_.LastUseTime -lt $cutoff
                    }
                )
                if ($profiles.Count -eq 0) {
                    return "Brak nieaktywnych profili użytkowników starszych niż $days dni."
                }
                $removedPaths = @()
                foreach ($prof in $profiles) {
                    try {
                        $path = [string]$prof.LocalPath
                        Remove-CimInstance -InputObject $prof -ErrorAction Stop
                        $removedPaths += $path
                    } catch { }
                }
                return "Usunięto $($removedPaths.Count) nieaktywnych profili (> $days dni): $($removedPaths -join ', ')."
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
                if ([string]::IsNullOrWhiteSpace($target) -or $target -notmatch '^[a-zA-Z0-9_.$ -]{1,256}$') { throw 'Nieprawidłowa nazwa usługi.' }
                Start-Service -Name $target -ErrorAction Stop
                $svc = Get-Service -Name $target -ErrorAction Stop
                return "Uruchomiono usługę $($svc.Name) (stan: $($svc.Status))."
            }
            'ServiceStop' {
                if ([string]::IsNullOrWhiteSpace($target) -or $target -notmatch '^[a-zA-Z0-9_.$ -]{1,256}$') { throw 'Nieprawidłowa nazwa usługi.' }
                Stop-Service -Name $target -Force -ErrorAction Stop
                $svc = Get-Service -Name $target -ErrorAction Stop
                return "Zatrzymano usługę $($svc.Name) (stan: $($svc.Status))."
            }
            'ServiceRestart' {
                if ([string]::IsNullOrWhiteSpace($target) -or $target -notmatch '^[a-zA-Z0-9_.$ -]{1,256}$') { throw 'Nieprawidłowa nazwa usługi.' }
                Restart-Service -Name $target -Force -ErrorAction Stop
                $svc = Get-Service -Name $target -ErrorAction Stop
                return "Zrestartowano usługę $($svc.Name) (stan: $($svc.Status))."
            }
            'CloseSmbOpenFile' {
                $fid = [uint64]$target
                Close-SmbOpenFile -FileId $fid -Force -ErrorAction Stop
                return "Zamknięto otwarty plik SMB o ID $fid."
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
