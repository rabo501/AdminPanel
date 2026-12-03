[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$GroupIdentity,
    [string]$DomainController
)

[Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $inputText = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($inputText)) { throw 'Nie przekazano listy członków do usunięcia.' }
    $payload = $inputText | ConvertFrom-Json -ErrorAction Stop
    $identities = @($payload.DistinguishedNames | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) } | Select-Object -Unique)
    if ($identities.Count -eq 0) { throw 'Lista członków do usunięcia jest pusta.' }
    if ($identities.Count -gt 200) { throw 'Jednorazowo można usunąć maksymalnie 200 członków.' }

    $common = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $common.Server = $DomainController }
    $group = Get-ADGroup -Identity $GroupIdentity @common -ErrorAction Stop

    # Usuwamy wyłącznie bezpośrednich członków. Członkostwo wynikające z grup zagnieżdżonych
    # nie jest modyfikowane przez tę operację.
    $directMembers = @(Get-ADGroupMember -Identity $group.DistinguishedName @common -ErrorAction Stop)
    $directMap = @{}
    foreach ($member in $directMembers) {
        $directMap[[string]$member.DistinguishedName] = $member
    }

    $resolved = @()
    foreach ($dn in $identities) {
        if (-not $directMap.ContainsKey([string]$dn)) {
            throw "Obiekt nie jest bezpośrednim członkiem grupy lub nie należy już do grupy: $dn"
        }
        $member = $directMap[[string]$dn]
        if ($member.objectClass -ne 'user') {
            throw "Dozwolone jest usuwanie wyłącznie kont użytkowników. Odrzucono: $dn"
        }
        $resolved += $member
    }

    Remove-ADGroupMember -Identity $group -Members $resolved -Confirm:$false @common -ErrorAction Stop

    [pscustomobject]@{
        Success = $true
        GroupName = [string]$group.Name
        RemovedCount = $resolved.Count
        Removed = @($resolved | ForEach-Object { [string]$_.SamAccountName })
        Message = "Usunięto $($resolved.Count) bezpośrednich członków z grupy $($group.Name)."
    } | ConvertTo-Json -Depth 4 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
