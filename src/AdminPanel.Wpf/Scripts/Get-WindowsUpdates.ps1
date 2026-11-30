[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$ComputerName
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    # WUA działa na komputerze docelowym. Nie próbujemy tworzyć zdalnego
    # obiektu COM – uruchamiamy zatwierdzony blok w sesji PowerShell Remoting.
    $sessionOption = New-PSSessionOption -OpenTimeout 15000 -OperationTimeout 120000 -CancelTimeout 15000

    $remoteResult = Invoke-Command -ComputerName $ComputerName -SessionOption $sessionOption -ErrorAction Stop -ScriptBlock {
        $ErrorActionPreference = 'Stop'
        try {
            $updateSession = New-Object -ComObject Microsoft.Update.Session
            $searcher = $updateSession.CreateUpdateSearcher()
            $searchResult = $searcher.Search("IsInstalled=0 and IsHidden=0")

            if ([int]$searchResult.ResultCode -ge 4) {
                throw "Windows Update Agent zakończył wyszukiwanie kodem $([int]$searchResult.ResultCode)."
            }

            $updates = @()
            for ($index = 0; $index -lt $searchResult.Updates.Count; $index++) {
                $update = $searchResult.Updates.Item($index)
                $kbArticles = @($update.KBArticleIDs) -join ', '
                $categories = @(
                    $update.Categories |
                    ForEach-Object { [string]$_.Name } |
                    Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
                ) -join ', '

                $updates += [pscustomobject]@{
                    ComputerName = $env:COMPUTERNAME
                    Title = [string]$update.Title
                    KbArticles = [string]$kbArticles
                    Severity = if ([string]::IsNullOrWhiteSpace([string]$update.MsrcSeverity)) { 'Nieokreślona' } else { [string]$update.MsrcSeverity }
                    SizeMb = [math]::Round(([double]$update.MaxDownloadSize / 1MB), 1)
                    IsDownloaded = [bool]$update.IsDownloaded
                    Categories = [string]$categories
                }
            }

            [pscustomobject]@{
                ComputerName = $env:COMPUTERNAME
                Status = 'Online'
                UpdateCount = [int]$searchResult.Updates.Count
                SearchResultCode = [int]$searchResult.ResultCode
                ScannedAt = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
                WarningMessage = if ([int]$searchResult.ResultCode -eq 3) { 'Wyszukiwanie zakończone z ostrzeżeniami.' } else { '' }
                ErrorMessage = ''
                Updates = @($updates)
            }
        }
        catch {
            [pscustomobject]@{
                ComputerName = $env:COMPUTERNAME
                Status = 'Błąd'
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
        throw 'Komputer docelowy nie zwrócił wyniku skanowania.'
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
        Status = 'Niedostępny'
        UpdateCount = 0
        SearchResultCode = 0
        ScannedAt = ''
        WarningMessage = ''
        ErrorMessage = $_.Exception.Message
        Updates = @()
    }
}

$result | ConvertTo-Json -Depth 8 -Compress
