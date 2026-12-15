[CmdletBinding()]
param(
    [ValidateSet('Scan','Clean','RemoveDriver')]
    [string]$Mode = 'Scan',
    [string]$ComputerName = '.',
    [string[]]$Categories = @(),
    [string]$PublishedName = ''
)

$Categories = @($Categories | ForEach-Object { $_ -split ',' } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$work = {
    param($Action, $SelectedCategories, $DriverName)
    $SelectedCategories = @(([string]$SelectedCategories) -split ',' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })

    $systemDrive = $env:SystemDrive
    if ([string]::IsNullOrWhiteSpace($systemDrive)) { $systemDrive = 'C:' }
    $root = $systemDrive.TrimEnd('\') + '\'

    function Test-CleanupFolder([string]$Path) {
        try { return [bool](Test-Path -LiteralPath $Path -PathType Container -ErrorAction Stop) }
        catch { return $false }
    }

    function Get-FolderBytes([string]$Path, [datetime]$CutoffUtc = [datetime]::MinValue) {
        if (-not (Test-CleanupFolder $Path)) { return [int64]0 }
        try {
            $rootItem = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
            if (($rootItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return [int64]0 }
        } catch { return [int64]0 }
        $sum = [int64]0
        # -Recurse nie przechodzi przez punkty ponownej analizy w Windows PowerShell 5.1.
        Get-ChildItem -LiteralPath $Path -File -Force -Recurse -ErrorAction SilentlyContinue |
            Where-Object {
                ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0 -and
                $_.LastWriteTimeUtc -lt $CutoffUtc
            } | ForEach-Object { $sum += [int64]$_.Length }
        return $sum
    }

    function Remove-CleanupContents([string]$Path, [datetime]$CutoffUtc, [System.Collections.Generic.List[string]]$Warnings) {
        if (-not (Test-CleanupFolder $Path)) { return }
        try {
            $rootItem = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
            if (($rootItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                $Warnings.Add("Pominięto katalog będący punktem ponownej analizy: $Path")
                return
            }
            # Usuwamy wyłącznie stare pliki. Katalogi i nowsze pliki pozostają,
            # aby nie naruszyć danych chwilowo używanych przez aplikacje.
            $enumerationErrors = @()
            $files = @(Get-ChildItem -LiteralPath $Path -File -Force -Recurse -ErrorAction SilentlyContinue -ErrorVariable +enumerationErrors)
            foreach ($enumerationError in $enumerationErrors) {
                $Warnings.Add("Pominięto niedostępną część '$Path': $($enumerationError.Exception.Message)")
            }
            foreach ($file in $files) {
                if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                    $Warnings.Add("Pominięto punkt ponownej analizy: $($file.FullName)")
                    continue
                }
                if ($file.LastWriteTimeUtc -ge $CutoffUtc) { continue }
                try { Remove-Item -LiteralPath $file.FullName -Force -ErrorAction Stop }
                catch { $Warnings.Add("Nie usunięto '$($file.FullName)': $($_.Exception.Message)") }
            }
        }
        catch { $Warnings.Add("Nie można odczytać '$Path': $($_.Exception.Message)") }
    }

    function Get-UserTempPaths {
        $paths = @()
        # Zmienne TEMP/LOCALAPPDATA procesu PowerShell mogą wskazywać konto
        # administracyjne, a nie profile użytkowników komputera docelowego.
        # Dlatego uwzględniamy katalogi profili z dysku systemowego.
        $profilesRoot = Join-Path $root 'Users'
        if (Test-CleanupFolder $profilesRoot) {
            $excludedProfiles = @('Public', 'Default', 'Default User', 'All Users')
            foreach ($profile in Get-ChildItem -LiteralPath $profilesRoot -Directory -Force -ErrorAction SilentlyContinue) {
                if ($excludedProfiles -contains $profile.Name) { continue }
                $tempPath = Join-Path $profile.FullName 'AppData\Local\Temp'
                if (Test-CleanupFolder $tempPath) { $paths += $tempPath }
            }
        }

        # Uwzględnij także profile zarejestrowane przez Windows, jeśli mają
        # niestandardową lokalizację poza katalogiem Users.
        try {
            $userProfiles = @(Get-CimInstance -ClassName Win32_UserProfile -OperationTimeoutSec 5 -ErrorAction Stop |
                Where-Object { -not $_.Special -and -not [string]::IsNullOrWhiteSpace($_.LocalPath) })
            foreach ($profile in $userProfiles) {
                $tempPath = Join-Path $profile.LocalPath 'AppData\Local\Temp'
                if (Test-CleanupFolder $tempPath) { $paths += $tempPath }
            }
        } catch { }

        # Dodaj TEMP bieżącego kontekstu, jeżeli leży poza katalogami profili.
        foreach ($candidate in @($env:TEMP, (Join-Path $env:LOCALAPPDATA 'Temp'))) {
            if (-not [string]::IsNullOrWhiteSpace([string]$candidate) -and
                (Test-CleanupFolder $candidate)) {
                $paths += $candidate
            }
        }

        return @($paths | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
            Select-Object -Unique)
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

    $thumbnailPaths = @()
    foreach ($tempPath in (Get-UserTempPaths)) {
        $localAppData = [System.IO.Directory]::GetParent($tempPath)
        $appData = if ($localAppData) { [System.IO.Directory]::GetParent($localAppData.FullName) }
        if ($localAppData -and $appData -and $localAppData.Name -ieq 'Local' -and $appData.Name -ieq 'AppData') {
            $thumbnailPaths += Join-Path $localAppData.FullName 'Microsoft\Windows\Explorer'
        }
    }
    $thumbnailPaths = @($thumbnailPaths | Select-Object -Unique)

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
        @{ Id='UserTemp'; Name='Pliki tymczasowe użytkowników'; Paths=@(Get-UserTempPaths) },
        @{ Id='WindowsUpdateCache'; Name='Pobrane pliki Windows Update'; Paths=@((Join-Path $env:SystemRoot 'SoftwareDistribution\Download')) },
        @{ Id='DeliveryOptimization'; Name='Pamięć optymalizacji dostarczania'; Paths=@((Join-Path $env:SystemRoot 'ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache')) },
        @{ Id='ErrorReports'; Name='Raporty błędów i zrzuty pamięci (dane diagnostyczne)'; Paths=@((Join-Path $env:ProgramData 'Microsoft\Windows\WER\ReportArchive'),(Join-Path $env:ProgramData 'Microsoft\Windows\WER\ReportQueue'),(Join-Path $env:SystemRoot 'Minidump')) },
        @{ Id='Thumbnails'; Name='Pamięć podręczna miniatur profili użytkowników'; Paths=$thumbnailPaths },
        @{ Id='RecycleBin'; Name='Kosz (cała zawartość po potwierdzeniu)'; Paths=@() },
        @{ Id='ComponentStore'; Name='Składniki systemu Windows (DISM; odzysk nie jest szacowany)'; Paths=@() }
    )

    if ($Action -eq 'Scan') {
        $results = @()
        $scanCutoffUtc = [DateTime]::UtcNow.AddDays(-7)
        foreach ($area in $areas) {
            $areaCutoffUtc = if ($area.Id -eq 'RecycleBin') { [datetime]::MaxValue } else { $scanCutoffUtc }
            $bytes = [int64]0
            foreach ($path in $area.Paths) { $bytes += Get-FolderBytes $path $areaCutoffUtc }
            if ($area.Id -eq 'RecycleBin') {
                $bytes = Get-FolderBytes (Join-Path $root '$Recycle.Bin') $areaCutoffUtc
            }
            $results += [pscustomobject]@{ Id=$area.Id; Name=$area.Name; Bytes=$bytes; Available=$true }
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
            $paths = @($area.Paths)
            if ($area.Id -eq 'RecycleBin') { $paths = @((Join-Path $root '$Recycle.Bin')) }
            $before = [int64]0
            $warnings = New-Object 'System.Collections.Generic.List[string]'
            $cutoffUtc = if ($area.Id -eq 'RecycleBin') { [datetime]::MaxValue } else { [DateTime]::UtcNow.AddDays(-7) }
            foreach ($path in $paths) { $before += Get-FolderBytes $path $cutoffUtc }
            switch ($area.Id) {
                'WindowsTemp' { $paths = $area.Paths }
                'UserTemp' { $paths = @(Get-UserTempPaths) }
                'WindowsUpdateCache' {
                    $paths = $area.Paths
                }
                'DeliveryOptimization' { $paths = $area.Paths }
                'ErrorReports' { $paths = $area.Paths }
                'Thumbnails' { $paths = $area.Paths }
                'RecycleBin' {
                    # Opcja jawnie zaznaczana; usuwa dane, które użytkownik mógłby odzyskać z Kosza.
                    $paths = @((Join-Path $root '$Recycle.Bin'))
                }
                'ComponentStore' {
                    $dismOut = & dism.exe /Online /Cleanup-Image /StartComponentCleanup 2>&1 | Out-String
                    if ($LASTEXITCODE -ne 0) { throw "DISM StartComponentCleanup nie powiódł się: $dismOut" }
                    $cleaned += [pscustomobject]@{ Id=$area.Id; Name=$area.Name; FreedBytes=0; Message='Wykonano konserwację magazynu składników; rozmiar odzysku zostanie przeliczony po ponownym skanowaniu.' }
                    continue
                }
                default { $paths = @() }
            }
            if ($area.Id -eq 'WindowsUpdateCache') {
                # Przywróć dokładnie stan usług sprzed operacji.
                $servicesToRestore = @()
                try {
                    foreach ($serviceName in @('wuauserv', 'bits')) {
                        $service = Get-Service -Name $serviceName -ErrorAction Stop
                        if ($service.Status -eq 'Running') {
                            $servicesToRestore += $serviceName
                            Stop-Service -Name $serviceName -ErrorAction Stop
                            (Get-Service -Name $serviceName).WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Stopped, [TimeSpan]::FromSeconds(30))
                        }
                    }
                    foreach ($path in $paths) {
                        Remove-CleanupContents $path $cutoffUtc $warnings
                    }
                }
                finally {
                    foreach ($serviceName in $servicesToRestore) {
                        try {
                            Start-Service -Name $serviceName -ErrorAction Stop
                            (Get-Service -Name $serviceName).WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running, [TimeSpan]::FromSeconds(30))
                        }
                        catch { $warnings.Add(("Nie udało się przywrócić stanu usługi {0}: {1}" -f $serviceName, $_.Exception.Message)) }
                    }
                }
            }
            else {
                foreach ($path in $paths) { Remove-CleanupContents $path $cutoffUtc $warnings }
            }
            $after = [int64]0
            foreach ($path in $paths) { $after += Get-FolderBytes $path $cutoffUtc }
            $message = if ($area.Id -eq 'RecycleBin') {
                'Usunięto zawartość zaznaczonego Kosza; plików nie można odzyskać.'
            } else {
                'Usunięto pliki starsze niż 7 dni; nowsze pliki pozostawiono.'
            }
            if ($warnings.Count -gt 0) { $message += " Ostrzeżenia ($($warnings.Count)): " + (@($warnings | Select-Object -First 3) -join '; ') }
            $cleaned += [pscustomobject]@{ Id=$area.Id; Name=$area.Name; FreedBytes=[Math]::Max([int64]0, [int64]($before - $after)); Message=$message }
        }
        return [pscustomobject]@{ ComputerName=$env:COMPUTERNAME; Mode='Clean'; Success=$true; Results=@($cleaned) }
    }
}

try {
    $categoryArgument = [string]::Join(',', @($Categories))
    if ($ComputerName -eq '.' -or $ComputerName -eq 'localhost' -or $ComputerName -eq $env:COMPUTERNAME) {
        $result = & $work $Mode $categoryArgument $PublishedName
    } else {
        # Jawna tablica przekazuje trzy argumenty parametrom skryptbloku w stałej kolejności.
        $result = Invoke-Command -ComputerName $ComputerName -ScriptBlock $work -ArgumentList @($Mode, $categoryArgument, $PublishedName)
    }
    $result | ConvertTo-Json -Depth 7 -Compress
} catch {
    $location = if ($_.InvocationInfo -and $_.InvocationInfo.PositionMessage) { $_.InvocationInfo.PositionMessage.Trim() } else { '' }
    $message = "$($_.FullyQualifiedErrorId): $($_.Exception.Message)"
    if ($location) { $message += " | Miejsce: $location" }
    [pscustomobject]@{ Success=$false; ComputerName=$ComputerName; Mode=$Mode; Message=$message } | ConvertTo-Json -Compress
    exit 1
}
