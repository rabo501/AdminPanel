[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ComputerName,

    [string[]]$UpdateIds,
    [string]$UpdateIdsCsv
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    $resolvedIds = @()
    if (-not [string]::IsNullOrWhiteSpace($UpdateIdsCsv)) {
        $resolvedIds += ($UpdateIdsCsv -split '[,;]' | ForEach-Object { $_.Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    }
    if ($UpdateIds) {
        $resolvedIds += ($UpdateIds | ForEach-Object { $_.Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    }
    $UpdateIds = @($resolvedIds | Select-Object -Unique)
    if ($UpdateIds.Count -eq 0) { throw 'Nie wskazano aktualizacji do instalacji.' }
    foreach ($entry in $UpdateIds) {
        if ($entry -notmatch '^[0-9a-fA-F-]{36}\|[0-9]{1,6}$') {
            throw 'Lista aktualizacji zawiera nieprawidłowy identyfikator.'
        }
    }

    $localTaskScript = Join-Path $PSScriptRoot 'Invoke-WindowsUpdateLocalTask.ps1'
    if (-not (Test-Path -LiteralPath $localTaskScript -PathType Leaf)) {
        throw "Nie znaleziono lokalnego skryptu zadania Windows Update: $localTaskScript"
    }
    $taskScriptContent = [System.IO.File]::ReadAllText($localTaskScript)

    $sessionOption = New-PSSessionOption -OpenTimeout 15000 -OperationTimeout 10800000 -CancelTimeout 30000
    $remoteResult = Invoke-Command -ComputerName $ComputerName -SessionOption $sessionOption -ArgumentList (,$UpdateIds), $taskScriptContent -ErrorAction Stop -ScriptBlock {
        param([string[]]$RequestedUpdateIds, [string]$TaskScriptContent)

        $ErrorActionPreference = 'Stop'
        $taskName = "AdminPanel-WindowsUpdate-$([guid]::NewGuid().ToString('N'))"
        $baseDirectory = Join-Path $env:ProgramData 'AdminPanel\WindowsUpdate'
        $workDirectory = Join-Path $baseDirectory ([guid]::NewGuid().ToString('N'))
        $taskRegistered = $false
        $taskFinished = $false

        try {
            if (-not (Test-Path -LiteralPath $baseDirectory)) {
                New-Item -Path $baseDirectory -ItemType Directory -Force | Out-Null
            }
            New-Item -Path $workDirectory -ItemType Directory -Force | Out-Null

            # Katalog roboczy dostępny wyłącznie dla SYSTEM i lokalnych administratorów.
            $directoryAcl = New-Object System.Security.AccessControl.DirectorySecurity
            $directoryAcl.SetAccessRuleProtection($true, $false)
            $systemSid = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')
            $adminsSid = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')
            $inheritance = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
            $propagation = [System.Security.AccessControl.PropagationFlags]::None
            $allow = [System.Security.AccessControl.AccessControlType]::Allow
            $directoryAcl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($systemSid, 'FullControl', $inheritance, $propagation, $allow)))
            $directoryAcl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($adminsSid, 'FullControl', $inheritance, $propagation, $allow)))
            Set-Acl -LiteralPath $workDirectory -AclObject $directoryAcl

            $taskScriptPath = Join-Path $workDirectory 'Invoke-WindowsUpdateLocalTask.ps1'
            $resultPath = Join-Path $workDirectory 'result.json'
            [System.IO.File]::WriteAllText($taskScriptPath, $TaskScriptContent, (New-Object System.Text.UTF8Encoding($true)))

            $powershellExe = Join-Path $PSHOME 'powershell.exe'
            $quotedScript = '"' + $taskScriptPath + '"'
            $quotedResult = '"' + $resultPath + '"'
            $updateCsv = '"' + ($RequestedUpdateIds -join ',') + '"'
            $taskArguments = "-NoLogo -NoProfile -NonInteractive -File $quotedScript -UpdateIdsCsv $updateCsv -ResultPath $quotedResult"

            $action = New-ScheduledTaskAction -Execute $powershellExe -Argument $taskArguments
            $trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(5)
            $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
            $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit (New-TimeSpan -Hours 2) -MultipleInstances IgnoreNew -StartWhenAvailable
            Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
            $taskRegistered = $true

            $startedAt = Get-Date
            Start-ScheduledTask -TaskName $taskName -ErrorAction Stop

            $deadline = (Get-Date).AddHours(2).AddMinutes(5)
            while ((Get-Date) -lt $deadline) {
                if (Test-Path -LiteralPath $resultPath -PathType Leaf) {
                    $json = [System.IO.File]::ReadAllText($resultPath)
                    if (-not [string]::IsNullOrWhiteSpace($json)) {
                        $parsed = ConvertFrom-Json -InputObject $json -ErrorAction Stop
                        # Poczekaj na zakończenie procesu PowerShell zadania, aby bezpiecznie
                        # usunąć jego katalog roboczy i wpis Harmonogramu zadań.
                        $finishDeadline = (Get-Date).AddSeconds(30)
                        do {
                            $currentTask = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
                            if (-not $currentTask -or [string]$currentTask.State -ne 'Running') { break }
                            Start-Sleep -Seconds 1
                        } while ((Get-Date) -lt $finishDeadline)
                        $taskFinished = $true
                        return $parsed
                    }
                }

                $taskInfo = Get-ScheduledTaskInfo -TaskName $taskName -ErrorAction SilentlyContinue
                $task = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
                if ($task -and [string]$task.State -eq 'Ready' -and $taskInfo -and $taskInfo.LastRunTime -ge $startedAt.AddSeconds(-5)) {
                    throw "Lokalne zadanie Windows Update zakończyło się bez pliku wyniku. Kod zadania: $($taskInfo.LastTaskResult)."
                }
                Start-Sleep -Seconds 2
            }

            throw 'Przekroczono limit czasu oczekiwania na lokalne zadanie Windows Update (2 godziny).'
        }
        finally {
            $task = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
            $isRunning = $task -and [string]$task.State -eq 'Running'
            if ($taskRegistered -and -not $isRunning) {
                Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
            }
            # Jeśli zadanie nadal działa, pozostawiamy jego pliki, aby nie przerwać WUA.
            if (-not $isRunning -and (Test-Path -LiteralPath $workDirectory)) {
                Remove-Item -LiteralPath $workDirectory -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }

    if ($null -eq $remoteResult) { throw 'Komputer docelowy nie zwrócił wyniku lokalnego zadania Windows Update.' }

    $result = [pscustomobject]@{
        ComputerName = $ComputerName
        Status = [string]$remoteResult.Status
        RebootRequired = [bool]$remoteResult.RebootRequired
        DownloadStatus = [string]$remoteResult.DownloadStatus
        InstallStatus = [string]$remoteResult.InstallStatus
        Message = [string]$remoteResult.Message
        Items = @($remoteResult.Items)
    }
}
catch {
    $exception = $_.Exception
    $hresult = '0x{0:X8}' -f ($exception.HResult -band 0xFFFFFFFFL)
    $result = [pscustomobject]@{
        ComputerName = $ComputerName
        Status = 'Niedostępny lub błąd'
        RebootRequired = $false
        DownloadStatus = 'Nie rozpoczęto'
        InstallStatus = 'Nie rozpoczęto'
        Message = "Błąd przygotowania lub oczekiwania na lokalne zadanie: $($exception.Message); HRESULT: $hresult"
        Items = @()
    }
}

$result | ConvertTo-Json -Depth 8 -Compress
