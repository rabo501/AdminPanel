[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ComputerNames,
    [ValidateRange(1, 32)]
    [int]$ThrottleLimit = 5
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$targets = @($ComputerNames -split '[,;]' | ForEach-Object { $_.Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique)
if ($targets.Count -eq 0) { throw 'Nie wskazano komputerów do skanowania.' }

$sessionOption = New-PSSessionOption -OpenTimeout 15000 -OperationTimeout 120000 -CancelTimeout 15000
$remoteResults = @()
try {
    $remoteResults = @(
        Invoke-Command -ComputerName $targets -ThrottleLimit $ThrottleLimit -SessionOption $sessionOption -ErrorAction SilentlyContinue -ScriptBlock {
            $ErrorActionPreference = 'Stop'
            try {
                # WUA COM musi być uruchomiony lokalnie na komputerze docelowym.
                $updateSession = New-Object -ComObject Microsoft.Update.Session
                $searcher = $updateSession.CreateUpdateSearcher()
                $searchResult = $searcher.Search("IsInstalled=0 and IsHidden=0")
                $resultCode = [int]$searchResult.ResultCode
                if ($resultCode -ge 4) { throw "Windows Update Agent search failed with result code $resultCode." }

                $updates = @()
                for ($index = 0; $index -lt $searchResult.Updates.Count; $index++) {
                    $update = $searchResult.Updates.Item($index)
                    if ([int]$update.Type -ne 1 -or [bool]$update.BrowseOnly) { continue }

                    $kbArticles = (@($update.KBArticleIDs) | ForEach-Object { [string]$_ }) -join ', '
                    $categories = @($update.Categories | ForEach-Object { [string]$_.Name } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) -join ', '
                    $severity = [string]$update.MsrcSeverity
                    if ([string]::IsNullOrWhiteSpace($severity)) { $severity = 'Nieokreslona' }

                    $updates += [pscustomobject]@{
                        ComputerName = $env:COMPUTERNAME
                        Title = [string]$update.Title
                        KbArticles = [string]$kbArticles
                        Severity = $severity
                        SizeMb = [math]::Round(([double]$update.MaxDownloadSize / 1MB), 1)
                        IsDownloaded = [bool]$update.IsDownloaded
                        Categories = [string]$categories
                        UpdateId = [string]$update.Identity.UpdateID
                        RevisionNumber = [int]$update.Identity.RevisionNumber
                    }
                }

                [pscustomobject]@{
                    ComputerName = $env:COMPUTERNAME
                    Status = 'Online'
                    UpdateCount = [int]$updates.Count
                    SearchResultCode = $resultCode
                    ScannedAt = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
                    WarningMessage = if ($resultCode -eq 3) { 'Wyszukiwanie zakonczone z ostrzezeniami.' } else { '' }
                    ErrorMessage = ''
                    Updates = @($updates)
                }
            }
            catch {
                [pscustomobject]@{
                    ComputerName = $env:COMPUTERNAME
                    Status = 'Blad'
                    UpdateCount = 0
                    SearchResultCode = 4
                    ScannedAt = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
                    WarningMessage = ''
                    ErrorMessage = $_.Exception.Message
                    Updates = @()
                }
            }
        }
    )

    $byName = @{}
    foreach ($item in $remoteResults) {
        if (-not [string]::IsNullOrWhiteSpace([string]$item.PSComputerName)) { $byName[[string]$item.PSComputerName] = $item }
        if (-not [string]::IsNullOrWhiteSpace([string]$item.ComputerName)) { $byName[[string]$item.ComputerName] = $item }
    }

    $results = @(
        foreach ($target in $targets) {
            $remote = $byName[$target]
            if ($null -eq $remote) { $remote = $byName[($target -split '\.')[0]] }
            if ($null -eq $remote) {
                [pscustomobject]@{
                    ComputerName = $target; Status = 'Niedostepny'; UpdateCount = 0
                    SearchResultCode = 0; ScannedAt = ''; WarningMessage = ''
                    ErrorMessage = 'Komputer nie zwrocil wyniku skanowania.'; Updates = @()
                }
                continue
            }

            $updateItems = @(
                foreach ($item in @($remote.Updates)) {
                    [pscustomobject]@{
                        ComputerName = $target
                        Title = [string]$item.Title
                        KbArticles = [string]$item.KbArticles
                        Severity = [string]$item.Severity
                        SizeMb = [double]$item.SizeMb
                        IsDownloaded = [bool]$item.IsDownloaded
                        Categories = [string]$item.Categories
                        UpdateId = [string]$item.UpdateId
                        RevisionNumber = [int]$item.RevisionNumber
                    }
                }
            )
            [pscustomobject]@{
                ComputerName = $target
                Status = [string]$remote.Status
                UpdateCount = [int]$remote.UpdateCount
                SearchResultCode = [int]$remote.SearchResultCode
                ScannedAt = [string]$remote.ScannedAt
                WarningMessage = [string]$remote.WarningMessage
                ErrorMessage = [string]$remote.ErrorMessage
                Updates = @($updateItems)
            }
        }
    )
}
catch {
    $results = @(
        foreach ($target in $targets) {
            [pscustomobject]@{
                ComputerName = $target; Status = 'Niedostepny'; UpdateCount = 0
                SearchResultCode = 0; ScannedAt = ''; WarningMessage = ''
                ErrorMessage = $_.Exception.Message; Updates = @()
            }
        }
    )
}

ConvertTo-Json -InputObject @($results) -Depth 8 -Compress
