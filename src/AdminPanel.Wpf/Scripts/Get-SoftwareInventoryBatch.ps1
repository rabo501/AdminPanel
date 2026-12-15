[CmdletBinding()]
param(
    [string]$ComputerNamesCsv,
    [ValidateRange(1, 32)]
    [int]$ThrottleLimit = 5
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$targets = @($ComputerNamesCsv -split '[,;]' | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Sort-Object -Unique)
if ($targets.Count -eq 0) { throw 'Nie przekazano komputerów do inwentaryzacji oprogramowania.' }

$remoteErrors = @()
$remote = @(Invoke-Command -ComputerName $targets -ThrottleLimit $ThrottleLimit -ErrorAction SilentlyContinue -ErrorVariable +remoteErrors -ScriptBlock {
    $paths = @(
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*'
    )

    $software = @(Get-ItemProperty -Path $paths -ErrorAction SilentlyContinue |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_.DisplayName) -and $_.SystemComponent -ne 1 } |
        Sort-Object DisplayName, DisplayVersion -Unique |
        ForEach-Object {
            [pscustomobject]@{
                ComputerName = [string]$env:COMPUTERNAME
                Name = [string]$_.DisplayName
                Version = [string]$_.DisplayVersion
                Publisher = [string]$_.Publisher
                InstallDate = [string]$_.InstallDate
            }
        })

    # Zwracamy również pustą listę programów, aby odróżnić komputer osiągalny
    # od hosta, z którym WinRM nie nawiązał połączenia.
    [pscustomobject]@{
        ComputerName = [string]$env:COMPUTERNAME
        Items = $software
    }
})

$items = @()
$responding = @()
foreach ($computer in $remote) {
    $computerName = if ($computer.PSComputerName) { [string]$computer.PSComputerName } else { [string]$computer.ComputerName }
    if (-not [string]::IsNullOrWhiteSpace($computerName)) {
        $responding += $computerName
    }

    foreach ($entry in @($computer.Items)) {
        if ($null -eq $entry) { continue }
        $items += [pscustomobject]@{
            ComputerName = $computerName
            Name = [string]$entry.Name
            Version = [string]$entry.Version
            Publisher = [string]$entry.Publisher
            InstallDate = [string]$entry.InstallDate
        }
    }
}

$responding = @($responding | Sort-Object -Unique)
$failed = @($targets | Where-Object { $responding -notcontains $_ })
$errors = @($remoteErrors | ForEach-Object { $_.ToString() } | Where-Object { $_ } | Select-Object -Unique)

[pscustomobject]@{
    Items = @($items)
    RequestedComputerCount = $targets.Count
    RespondingComputers = @($responding)
    FailedComputers = @($failed)
    ConnectionErrors = @($errors)
} | ConvertTo-Json -Depth 7 -Compress
