[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ComputerName
)

# PowerShell 5.1: jawne UTF-8 dla przekierowanych strumieni aplikacji.
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    # Windows Update Agent (WUA) must run locally on the target computer.
    $sessionOption = New-PSSessionOption -OpenTimeout 15000 -OperationTimeout 120000 -CancelTimeout 15000

    $remoteResult = Invoke-Command -ComputerName $ComputerName -SessionOption $sessionOption -ErrorAction Stop -ScriptBlock {
        $ErrorActionPreference = 'Stop'

        try {
            $updateSession = New-Object -ComObject Microsoft.Update.Session
            $searcher = $updateSession.CreateUpdateSearcher()
            $searchResult = $searcher.Search("IsInstalled=0 and IsHidden=0")
            $resultCode = [int]$searchResult.ResultCode

            if ($resultCode -ge 4) {
                throw "Windows Update Agent search failed with result code $resultCode."
            }

            $updates = @()

            for ($index = 0; $index -lt $searchResult.Updates.Count; $index++) {
                $update = $searchResult.Updates.Item($index)

                # Domyślnie pokazujemy wyłącznie aktualizacje oprogramowania.
                # Sterowniki (Type=2) i aktualizacje opcjonalne (BrowseOnly) są pomijane.
                if ([int]$update.Type -ne 1 -or [bool]$update.BrowseOnly) {
                    continue
                }

                $kbArticles = (@($update.KBArticleIDs) | ForEach-Object { [string]$_ }) -join ', '

                $categories = @(
                    $update.Categories |
                    ForEach-Object { [string]$_.Name } |
                    Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
                ) -join ', '

                $severity = [string]$update.MsrcSeverity
                if ([string]::IsNullOrWhiteSpace($severity)) {
                    $severity = 'Nieokreslona'
                }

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

            $warningMessage = ''
            if ($resultCode -eq 3) {
                $warningMessage = 'Wyszukiwanie zakonczone z ostrzezeniami.'
            }

            [pscustomobject]@{
                ComputerName = $env:COMPUTERNAME
                Status = 'Online'
                UpdateCount = [int]$updates.Count
                SearchResultCode = $resultCode
                ScannedAt = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
                WarningMessage = $warningMessage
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

    if ($null -eq $remoteResult) {
        throw 'Komputer docelowy nie zwrocil wyniku skanowania.'
    }

    $updateItems = @(
        foreach ($item in @($remoteResult.Updates)) {
            [pscustomobject]@{
                ComputerName = $ComputerName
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

    $result = [pscustomobject]@{
        ComputerName = $ComputerName
        Status = [string]$remoteResult.Status
        UpdateCount = [int]$remoteResult.UpdateCount
        SearchResultCode = [int]$remoteResult.SearchResultCode
        ScannedAt = [string]$remoteResult.ScannedAt
        WarningMessage = [string]$remoteResult.WarningMessage
        ErrorMessage = [string]$remoteResult.ErrorMessage
        Updates = @($updateItems)
    }
}
catch {
    $result = [pscustomobject]@{
        ComputerName = $ComputerName
        Status = 'Niedostepny'
        UpdateCount = 0
        SearchResultCode = 0
        ScannedAt = ''
        WarningMessage = ''
        ErrorMessage = $_.Exception.Message
        Updates = @()
    }
}

$result | ConvertTo-Json -Depth 8 -Compress
