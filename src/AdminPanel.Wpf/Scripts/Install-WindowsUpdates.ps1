[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ComputerName,

    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string[]]$UpdateIds
)

# PowerShell 5.1: jawne UTF-8 dla przekierowanych strumieni aplikacji.
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    if ($UpdateIds.Count -eq 0) {
        throw 'Nie wskazano aktualizacji do instalacji.'
    }

    foreach ($entry in $UpdateIds) {
        if ($entry -notmatch '^[0-9a-fA-F-]{36}\|[0-9]{1,6}$') {
            throw 'Lista aktualizacji zawiera nieprawidłowy identyfikator.'
        }
    }

    $sessionOption = New-PSSessionOption -OpenTimeout 15000 -OperationTimeout 1800000 -CancelTimeout 30000
    $remoteResult = Invoke-Command -ComputerName $ComputerName -SessionOption $sessionOption -ArgumentList (,$UpdateIds) -ErrorAction Stop -ScriptBlock {
        param([string[]]$RequestedUpdateIds)

        $ErrorActionPreference = 'Stop'
        $downloadStatus = 'Nie rozpoczęto'
        $installStatus = 'Nie rozpoczęto'
        $operationStage = 'Inicjalizacja Windows Update Agent'
        $remoteIdentity = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
        $remoteIsAdministrator = ([System.Security.Principal.WindowsPrincipal]::new([System.Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)

        try {
            $operationStage = 'Wyszukiwanie aktualizacji'
            $updateSession = New-Object -ComObject Microsoft.Update.Session
            $searcher = $updateSession.CreateUpdateSearcher()
            $searchResult = $searcher.Search("IsInstalled=0 and IsHidden=0")

            if ([int]$searchResult.ResultCode -ge 4) {
                throw "Windows Update search failed with result code $([int]$searchResult.ResultCode)."
            }

            $selectedUpdates = New-Object -ComObject Microsoft.Update.UpdateColl
            foreach ($entry in $RequestedUpdateIds) {
                $parts = $entry -split '\|', 2
                $requestedId = $parts[0]
                $requestedRevision = [int]$parts[1]
                $found = $null

                for ($index = 0; $index -lt $searchResult.Updates.Count; $index++) {
                    $candidate = $searchResult.Updates.Item($index)
                    if ([string]$candidate.Identity.UpdateID -eq $requestedId -and
                        [int]$candidate.Identity.RevisionNumber -eq $requestedRevision) {
                        $found = $candidate
                        break
                    }
                }

                if ($null -eq $found) {
                    throw "Update $requestedId revision $requestedRevision is no longer available. Run the scan again."
                }

                if ([int]$found.Type -ne 1 -or [bool]$found.BrowseOnly) {
                    throw "Update '$($found.Title)' is a driver or optional update and is excluded from standard installations."
                }

                if (-not [bool]$found.EulaAccepted) {
                    throw "Update '$($found.Title)' requires EULA acceptance. It was not installed."
                }

                [void]$selectedUpdates.Add($found)
            }

            $operationStage = 'Przygotowanie pobierania aktualizacji'
            $downloadCollection = New-Object -ComObject Microsoft.Update.UpdateColl
            for ($index = 0; $index -lt $selectedUpdates.Count; $index++) {
                $candidate = $selectedUpdates.Item($index)
                if (-not [bool]$candidate.IsDownloaded) {
                    [void]$downloadCollection.Add($candidate)
                }
            }

            if ($downloadCollection.Count -gt 0) {
                $operationStage = 'Pobieranie aktualizacji (IUpdateDownloader.Download)'
                $downloadStatus = 'Pobieranie'
                $downloader = $updateSession.CreateUpdateDownloader()
                $downloader.Updates = $downloadCollection
                $downloadResult = $downloader.Download()
                $downloadCode = [int]$downloadResult.ResultCode

                if ($downloadCode -notin @(2, 3)) {
                    $downloadStatus = "Blad pobierania (kod $downloadCode)"
                    throw "Windows Update download failed with result code $downloadCode."
                }
                $downloadStatus = 'Pobrano'
            }
            else {
                $downloadStatus = 'Aktualizacje były już pobrane'
            }

            $operationStage = 'Przygotowanie instalatora Windows Update'
            $installStatus = 'Instalacja'
            $installer = $updateSession.CreateUpdateInstaller()
            $installer.Updates = $selectedUpdates
            $operationStage = 'Instalowanie aktualizacji (IUpdateInstaller.Install)'
            $installationResult = $installer.Install()
            $installationCode = [int]$installationResult.ResultCode
            $itemResults = @()

            for ($index = 0; $index -lt $selectedUpdates.Count; $index++) {
                $update = $selectedUpdates.Item($index)
                $itemResult = $installationResult.GetUpdateResult($index)
                $itemCode = [int]$itemResult.ResultCode
                $itemStatus = switch ($itemCode) {
                    2 { 'Zainstalowano' }
                    3 { 'Zainstalowano z ostrzeżeniami' }
                    4 { 'Błąd instalacji' }
                    5 { 'Anulowano' }
                    default { 'Nieznany wynik' }
                }

                $itemResults += [pscustomobject]@{
                    UpdateId = [string]$update.Identity.UpdateID
                    Title = [string]$update.Title
                    KbArticles = (@($update.KBArticleIDs) | ForEach-Object { [string]$_ }) -join ', '
                    Status = $itemStatus
                    ResultCode = $itemCode
                    HResult = [int]$itemResult.HResult
                    RebootRequired = [bool]$itemResult.RebootRequired
                    Message = ''
                }
            }

            $installStatus = if ($installationCode -in @(2, 3)) { 'Zakończono' } else { "Blad instalacji (kod $installationCode)" }
            $overallStatus = if ($installationCode -in @(2, 3)) { 'Zakonczono' } else { 'Błąd' }
            if (@($itemResults | Where-Object { $_.ResultCode -ge 4 }).Count -gt 0) {
                $overallStatus = 'Czesciowy blad'
            }

            [pscustomobject]@{
                ComputerName = $env:COMPUTERNAME
                Status = $overallStatus
                RebootRequired = [bool]$installationResult.RebootRequired
                DownloadStatus = $downloadStatus
                InstallStatus = $installStatus
                Message = "Kod wyniku instalacji: $installationCode"
                Items = @($itemResults)
            }
        }
        catch {
            $exception = $_.Exception
            $hresult = '0x{0:X8}' -f ($exception.HResult -band 0xFFFFFFFFL)
            $message = "Etap: $operationStage; konto: $remoteIdentity; token administratora: $remoteIsAdministrator; HRESULT: $hresult; szczegóły: $($exception.Message)"
            [pscustomobject]@{
                ComputerName = $env:COMPUTERNAME
                Status = 'Blad'
                RebootRequired = $false
                DownloadStatus = $downloadStatus
                InstallStatus = $installStatus
                Message = $message
                Items = @()
            }
        }
    }

    if ($null -eq $remoteResult) {
        throw 'Komputer docelowy nie zwrócił wyniku instalacji.'
    }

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
    $result = [pscustomobject]@{
        ComputerName = $ComputerName
        Status = 'Niedostępny lub błąd'
        RebootRequired = $false
        DownloadStatus = 'Nie rozpoczeco'
        InstallStatus = 'Nie rozpoczeco'
        Message = $_.Exception.Message
        Items = @()
    }
}

$result | ConvertTo-Json -Depth 8 -Compress
