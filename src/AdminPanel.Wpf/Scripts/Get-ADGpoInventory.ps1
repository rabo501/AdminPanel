[CmdletBinding()]
param([string]$DomainController = '')

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    Import-Module GroupPolicy -ErrorAction Stop

    $domain = Get-ADDomain -ErrorAction Stop
    $server = if ([string]::IsNullOrWhiteSpace($DomainController)) { [string]$domain.PDCEmulator } else { $DomainController.Trim() }
    $gpoParams = @{ All = $true; Domain = [string]$domain.DNSRoot; Server = $server; ErrorAction = 'Stop' }
    $gpos = @(Get-GPO @gpoParams | ForEach-Object {
        [pscustomobject]@{
            DisplayName = [string]$_.DisplayName
            Id = [string]$_.Id
            GpoStatus = [string]$_.GpoStatus
            Owner = [string]$_.Owner
            CreationTime = if ($_.CreationTime) { $_.CreationTime.ToString('o') } else { '' }
            ModificationTime = if ($_.ModificationTime) { $_.ModificationTime.ToString('o') } else { '' }
            WmiFilter = if ($_.WmiFilter) { [string]$_.WmiFilter.Name } else { '' }
            UserVersion = [int]$_.User.DSVersion
            ComputerVersion = [int]$_.Computer.DSVersion
        }
    })

    $targets = @([string]$domain.DistinguishedName)
    $targets += @(Get-ADOrganizationalUnit -Filter * -Server $server -ErrorAction Stop | Select-Object -ExpandProperty DistinguishedName)
    $links = @()
    $warnings = @()
    foreach ($target in $targets) {
        try {
            $inheritance = Get-GPInheritance -Target $target -Domain $domain.DNSRoot -Server $server -ErrorAction Stop
            foreach ($link in @($inheritance.GpoLinks)) {
                $links += [pscustomobject]@{
                    Target = [string]$target
                    GpoName = [string]$link.DisplayName
                    GpoId = [string]$link.GpoId
                    Enabled = [bool]$link.Enabled
                    Enforced = [bool]$link.Enforced
                    Order = [int]$link.Order
                }
            }
        } catch {
            $warnings += "Nie można odczytać powiązań dla '$target': $($_.Exception.Message)"
        }
    }

    $output = [ordered]@{
        Domain = [string]$domain.DNSRoot
        DomainController = $server
        GeneratedAt = [DateTime]::Now.ToString('o')
        Gpos = [object[]]$gpos
        Links = [object[]]$links
        Warnings = [string[]]$warnings
    }
    ConvertTo-Json -InputObject $output -Depth 6 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    if ($_.InvocationInfo -and $_.InvocationInfo.PositionMessage) {
        [Console]::Error.WriteLine($_.InvocationInfo.PositionMessage)
    }
    exit 1
}
