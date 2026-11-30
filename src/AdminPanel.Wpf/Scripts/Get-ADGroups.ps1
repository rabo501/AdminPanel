[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SearchText,
    [string]$DomainController
)

[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $common = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $common.Server = $DomainController }

    $escaped = $SearchText.Replace("'", "''")
    $filter = "Name -like '*$escaped*' -or SamAccountName -like '*$escaped*'"
    $groups = @(
        Get-ADGroup -Filter $filter -Properties Description,GroupCategory,GroupScope,Members @common -ResultSetSize 200 -ErrorAction Stop |
        Sort-Object Name |
        ForEach-Object {
            [PSCustomObject]@{
                Name = [string]$_.Name
                SamAccountName = [string]$_.SamAccountName
                DistinguishedName = [string]$_.DistinguishedName
                GroupCategory = [string]$_.GroupCategory
                GroupScope = [string]$_.GroupScope
                Description = [string]$_.Description
                MemberCount = @($_.Members).Count
            }
        }
    )
    [PSCustomObject]@{ Groups = $groups } | ConvertTo-Json -Depth 5 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
