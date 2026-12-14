[CmdletBinding()]
param(
    [ValidateSet('Scan','Clean','RemoveDriver')]
    [string]$Mode = 'Scan',
    [string]$ComputerName = '.',
    [string[]]$Categories = @(),
    [string]$PublishedName = ''
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$work = {
    param($Action, $SelectedCategories, $DriverName)
    $SelectedCategories = @(([string]$SelectedCategories) -split ',' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })

    $systemDrive = $env:SystemDrive
    if ([string]::IsNullOrWhiteSpace($systemDrive)) { $systemDrive = 'C:' }
    $root = $systemDrive.TrimEnd('\') + '\'

    function Get-FolderBytes([string]$Path) {
        if (-not (Test-Path -LiteralPath $Path -PathType Container)) { return [int64]0 }
        $sum = [int64]0
        Get-ChildItem -LiteralPath $Path -File -Force -Recurse -ErrorAction SilentlyContinue |
            ForEach-Object { $sum += [int64]$_.Length }
        return $sum
    }

    function Get-DriverInventory {
        $items = @()
        try {
            $all = @(Get-WindowsDriver -Online -All -ErrorAction Stop)
            foreach ($d in $all) {
                if ([string]::IsNullOrWhiteSpace([string]$d.Driver)) { continue }
                $items += [pscustomobject]@{
                    PublishedName = [string]$d.Driver
                    OriginalName = [string]$d.OriginalFileName
                    Provider = [string]$d.ProviderName
                    ClassName = [string]$d.ClassName
                    Version = [string]$d.Version
                    Date = [string]$d.Date
                    BootCritical = [bool]$d.BootCritical
                    Inbox = [bool]$d.Inbox
                    Status = 'Zainstalowany'
                    Candidate = $false
                }
            }
        } catch { }
        $groups = $items | Where-Object { -not $_.Inbox -and -not $_.BootCritical } |
            Group-Object { "$($_.Provider)|$($_.ClassName)|$([IO.Path]::GetFileName($_.OriginalName))" }
        foreach ($group in $groups) {
            if ($group.Count -lt 2) { continue }
            $ordered = @($group.Group | Sort-Object -Property @{ Expression = { try { [version]$_.Version } catch { [version]'0.0' } }; Descending = $true })
            for ($i = 1; $i -lt $ordered.Count; $i++) {
                $ordered[$i].Candidate = $true
                $ordered[$i].Status = 'Możliwy starszy duplikat – sprawdź przed usunięciem'
            }
        }
        return @($items)
    }

    if ($Action -eq 'RemoveDriver') {
        if ($DriverName -notmatch '^oem[0-9]+\.inf$') { throw 'Nieprawidłowa nazwa pakietu sterownika.' }
        $drivers = @(Get-DriverInventory)
        $driver = $drivers | Where-Object { $_.PublishedName -eq $DriverName } | Select-Object -First 1
        if (-not $driver) { throw "Nie znaleziono pakietu $DriverName." }
        if ($driver.Inbox -or $driver.BootCritical) { throw 'Odmowa usunięcia: sterownik systemowy lub krytyczny dla rozruchu.' }
        if (-not $driver.Candidate) { throw 'Odmowa usunięcia: pakiet nie został sklasyfikowany jako starszy duplikat.' }
        $output = & pnputil.exe /delete-driver $DriverName 2>&1
        if ($LASTEXITCODE -ne 0) { throw "pnputil odmówił usunięcia pakietu $DriverName (kod $LASTEXITCODE): $($output -join ' ')" }
        return [pscustomobject]@{ ComputerName=$env:COMPUTERNAME; Mode='RemoveDriver'; Success=$true; Message="Usunięto pakiet sterownika $DriverName."; Driver=$DriverName }
    }

    $areas = @(
        @{ Id='WindowsTemp'; Name='Pliki tymczasowe Windows'; Paths=@((Join-Path $env:SystemRoot 'Temp')) },
        @{ Id='UserTemp'; Name='Pliki tymczasowe użytkowników'; Paths=@($env:TEMP, (Join-Path $env:LOCALAPPDATA 'Temp')) },
        @{ Id='WindowsUpdateCache'; Name='Pobrane pliki Windows Update'; Paths=@((Join-Path $env:SystemRoot 'SoftwareDistribution\Download')) },
        @{ Id='DeliveryOptimization'; Name='Pamięć optymalizacji dostarczania'; Paths=@((Join-Path $env:SystemRoot 'ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache')) },
        @{ Id='ErrorReports'; Name='Raporty błędów i zrzuty pamięci'; Paths=@((Join-Path $env:ProgramData 'Microsoft\Windows\WER\ReportArchive'),(Join-Path $env:ProgramData 'Microsoft\Windows\WER\ReportQueue'),(Join-Path $env:SystemRoot 'Minidump')) },
        @{ Id='Thumbnails'; Name='Pamięć podręczna miniatur'; Paths=@((Join-Path $env:LOCALAPPDATA 'Microsoft\Windows\Explorer')) },
        @{ Id='RecycleBin'; Name='Kosz'; Paths=@() },
        @{ Id='ComponentStore'; Name='Składniki systemu Windows (DISM)'; Paths=@() }
    )

    if ($Action -eq 'Scan') {
        $results = @()
        foreach ($area in $areas) {
            $bytes = [int64]0
            foreach ($path in $area.Paths) { $bytes += Get-FolderBytes $path }
            if ($area.Id -eq 'RecycleBin') {
                $bytes = Get-FolderBytes (Join-Path $root '$Recycle.Bin')
            }
            if ($area.Id -eq 'ComponentStore') {
                try {
                    $dism = & dism.exe /Online /Cleanup-Image /AnalyzeComponentStore 2>&1 | Out-String
                    if ($dism -match 'Actual Size of Component Store\s*:\s*([\d,]+)\s*MB') { $bytes = [int64]([double]($Matches[1] -replace ',','') * 1MB) }
                    elseif ($dism -match 'Rzeczywisty rozmiar magazynu składników\s*:\s*([\d\s,]+)\s*MB') { $bytes = [int64]([double](($Matches[1] -replace '[^\d]','')) * 1MB) }
                } catch { }
            }
            $results += [pscustomobject]@{ Id=$area.Id; Name=$area.Name; Bytes=$bytes; Available=($area.Id -notin @('RecycleBin','ComponentStore') -or $true) }
        }
        $drivers = @(Get-DriverInventory)
        $disk = Get-CimInstance -ClassName Win32_LogicalDisk -Filter "DeviceID='$systemDrive'"
        return [pscustomobject]@{
            ComputerName=$env:COMPUTERNAME
            Mode='Scan'
            Drive=$systemDrive
            TotalBytes=[int64]$disk.Size
            FreeBytes=[int64]$disk.FreeSpace
            Areas=@($results)
            Drivers=$drivers
            DriverCandidates=@($drivers | Where-Object Candidate)
        }
    }

    if ($Action -eq 'Clean') {
        $cleaned = @()
        foreach ($area in $areas) {
            if ($SelectedCategories -notcontains $area.Id) { continue }
            $before = [int64]0
            foreach ($path in $area.Paths) { $before += Get-FolderBytes $path }
            switch ($area.Id) {
                'WindowsTemp' { $paths = $area.Paths }
                'UserTemp' { $paths = @($env:TEMP, (Join-Path $env:LOCALAPPDATA 'Temp')) }
                'WindowsUpdateCache' {
                    Stop-Service -Name wuauserv -Force -ErrorAction SilentlyContinue
                    Stop-Service -Name bits -Force -ErrorAction SilentlyContinue
                    $paths = $area.Paths
                }
                'DeliveryOptimization' { $paths = $area.Paths }
                'ErrorReports' { $paths = $area.Paths }
                'Thumbnails' { $paths = $area.Paths }
                'RecycleBin' {
                    Clear-RecycleBin -DriveLetter $systemDrive.TrimEnd(':') -Force -ErrorAction SilentlyContinue
                    $paths = @()
                }
                'ComponentStore' {
                    $dismOut = & dism.exe /Online /Cleanup-Image /StartComponentCleanup 2>&1 | Out-String
                    if ($LASTEXITCODE -ne 0) { throw "DISM StartComponentCleanup nie powiódł się: $dismOut" }
                    $cleaned += [pscustomobject]@{ Id=$area.Id; Name=$area.Name; FreedBytes=0; Message='Wykonano konserwację magazynu składników; rozmiar odzysku zostanie przeliczony po ponownym skanowaniu.' }
                    continue
                }
                default { $paths = @() }
            }
            foreach ($path in $paths) {
                if (-not (Test-Path -LiteralPath $path -PathType Container)) { continue }
                Get-ChildItem -LiteralPath $path -Force -ErrorAction SilentlyContinue | ForEach-Object {
                    try {
                        Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction Stop
                    } catch { }
                }
            }
            if ($area.Id -eq 'WindowsUpdateCache') {
                Start-Service -Name bits -ErrorAction SilentlyContinue
                Start-Service -Name wuauserv -ErrorAction SilentlyContinue
            }
            $after = [int64]0
            foreach ($path in $area.Paths) { $after += Get-FolderBytes $path }
            $cleaned += [pscustomobject]@{ Id=$area.Id; Name=$area.Name; FreedBytes=[Math]::Max(0,($before-$after)); Message='Zakończono.' }
        }
        return [pscustomobject]@{ ComputerName=$env:COMPUTERNAME; Mode='Clean'; Success=$true; Results=@($cleaned) }
    }
}

try {
    $categoryArgument = [string]::Join(',', @($Categories))
    if ($ComputerName -eq '.' -or $ComputerName -eq 'localhost' -or $ComputerName -eq $env:COMPUTERNAME) {
        $result = & $work $Mode $categoryArgument $PublishedName
    } else {
        $result = Invoke-Command -ComputerName $ComputerName -ScriptBlock $work -ArgumentList $Mode, $categoryArgument, $PublishedName -ErrorAction Stop
    }
    $result | ConvertTo-Json -Depth 7 -Compress
} catch {
    [pscustomobject]@{ Success=$false; ComputerName=$ComputerName; Mode=$Mode; Message=$_.Exception.Message } | ConvertTo-Json -Compress
    exit 1
}