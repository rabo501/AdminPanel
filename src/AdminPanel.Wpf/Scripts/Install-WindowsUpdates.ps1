[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ComputerName,

    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string[]]$UpdateIds
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    if ($UpdateIds.Count -eq 0) {
        throw 'Nie wskazano aktualizacji do instalacji.'
    }

    foreach ($entry in $UpdateIds) {
        if ($entry -notmatch '^[0-9a-fA-F-]{36}\|[0-9]{1,6}$') {
            throw 'Lista aktualizacji zawiera nieprawidlowy identyfikator.'
        }
    }

    $sessionOption = New-PSSessionOption -OpenTimeout 15000 -OperationTimeout 1800000 -CancelTimeout 30000
    $remoteResult = Invoke-Command -ComputerName $ComputerName -SessionOption $sessionOption -ArgumentList (,$UpdateIds) -ErrorAction Stop -ScriptBlock {
        param([string[]]$RequestedUpdateIds)

        $ErrorActionPreference = 'Stop'

        try {
            $updateSession = New-Object -ComObject Microsoft.Update.Session
            $searcher = $updateSession.CreateUpdateSearcher()
            $searchResult = $searcher.Search("IsInstalled=0 and IsHidden=0")

            if ([int]$searchResult.ResultCode -ge 4) {
                throw "Windows Update search failed with result code $([int]$searchResult.ResultCode)."
            }

            $selectedUpdates = New-Object -ComObject Microsoft.Update.UpdateColl
            $selectedMetadata = @()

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

                if (-not [bool]$found.EulaAccepted) {
                    throw "Update '$($found.Title)' requires EULA acceptance. It was not installed."
                }

                [void]$selectedUpdates.Add($found)
                $selectedMetadata += [pscustomobject]@{
                    UpdateId = [string]$found.Identity.UpdateID
                    Title = [string]$found.Title
                    KbArticles = (@($found.KBArticleIDs) | ForEach-Object { [string]$_ }) -join ', '
                }
            }

            $downloadCollection = New-Object -ComObject Microsoft.Update.UpdateColl
            for ($index = 0; $index -lt $selectedUpdates.Count; $index++) {
                $candidate = $selectedUpdates.Item($index)
                if (-not [bool]$candidate.IsDownloaded) {
                    [void]$downloadCollection.Add($candidate)
                }
            }

            if ($downloadCollection.Count -gt 0) {
                $downloader = $updateSession.CreateUpdateDownloader()
                $downloader.Updates = $downloadCollection
                $downloadResult = $downloader.Download()
                $downloadCode = [int]$downloadResult.ResultCode

                if ($downloadCode -notin @(2, 3)) {
                    throw "Windows Update download failed with result code $downloadCode."
                }
            }

            $installer = $updateSession.CreateUpdateInstaller()
            $installer.Updates = $selectedUpdates
            $installationResult = $installer.Install()
            $installationCode = [int]$installationResult.ResultCode
            $itemResults = @()

            for ($index = 0; $index -lt $selectedUpdates.Count; $index++) {
                $update = $selectedUpdates.Item($index)
                $itemResult = $installationResult.GetUpdateResult($index)
                $itemCode = [int]$itemResult.ResultCode
                $itemStatus = switch ($itemCode) {
                    2 { 'Zainstalowano' }
                    3 { 'Zainstalowano z ostrzezeniami' }
                    4 { 'Blad instalacji' }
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

            $overallStatus = if ($installationCode -in @(2, 3)) { 'Zakonczono' } else { 'Blad' }
            if (@($itemResults | Where-Object { $_.ResultCode -ge 4 }).Count -gt 0) {
                $overallStatus = 'Czesciowy blad'
            }

            [pscustomobject]@{
                ComputerName = $env:COMPUTERNAME
                Status = $overallStatus
                RebootRequired = [bool]$installationResult.RebootRequired
                Message = "Installation result code: $installationCode"
                Items = @($itemResults)
            }
        }
        catch {
            [pscustomobject]@{
                ComputerName = $env:COMPUTERNAME
                Status = 'Blad'
                RebootRequired = $false
                Message = $_.Exception.Message
                Items = @()
            }
        }
    }

    if ($null -eq $remoteResult) {
        throw 'Komputer docelowy nie zwrocil wyniku instalacji.'
    }

    $result = [pscustomobject]@{
        ComputerName = $ComputerName
        Status = [string]$remoteResult.Status
        RebootRequired = [bool]$remoteResult.RebootRequired
        Message = [string]$remoteResult.Message
        Items = @($remoteResult.Items)
    }
}
catch {
    $result = [pscustomobject]@{
        ComputerName = $ComputerName
        Status = 'Niedostepny lub blad'
        RebootRequired = $false
        Message = $_.Exception.Message
        Items = @()
    }
}

$result | ConvertTo-Json -Depth 8 -Compress
