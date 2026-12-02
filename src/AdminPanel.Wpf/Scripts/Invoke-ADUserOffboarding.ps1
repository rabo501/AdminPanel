[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$Identity,

    [string]$DomainController
)

[Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $inputText = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($inputText)) { throw 'Brak konfiguracji offboardingu.' }
    $payload = $inputText | ConvertFrom-Json -ErrorAction Stop

    $common = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $common['Server'] = $DomainController }

    $user = Get-ADUser -Identity $Identity -Properties MemberOf, Description @common -ErrorAction Stop
    $actions = [System.Collections.Generic.List[string]]::new()
    $removedGroups = [System.Collections.Generic.List[string]]::new()

    if ($payload.ScramblePassword) {
        $rng = $null
        $bytes = $null
        $randomPwd = $null
        $secure = $null
        try {
            $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
            $bytes = New-Object byte[] 24
            $rng.GetBytes($bytes)
            $randomPwd = [Convert]::ToBase64String($bytes) + '!9aZ'
            $secure = ConvertTo-SecureString -String $randomPwd -AsPlainText -Force
            Set-ADAccountPassword -Identity $user -Reset -NewPassword $secure @common -ErrorAction Stop
            $actions.Add('zresetowano hasło losowe')
        }
        finally {
            if ($null -ne $bytes) { [Array]::Clear($bytes, 0, $bytes.Length) }
            $randomPwd = $null
            if ($null -ne $secure) { $secure.Dispose() }
            if ($null -ne $rng) { $rng.Dispose() }
        }
    }

    if ($payload.DisableAccount) {
        Disable-ADAccount -Identity $user @common -ErrorAction Stop
        $actions.Add('wyłączono konto')
    }

    if ($payload.RemoveFromAllGroups) {
        foreach ($groupDn in @($user.MemberOf)) {
            $group = Get-ADGroup -Identity $groupDn @common -ErrorAction Stop
            if ($group.Name -ne 'Domain Users') {
                Remove-ADGroupMember -Identity $group -Members $user -Confirm:$false @common -ErrorAction Stop
                $removedGroups.Add($group.Name)
            }
        }
        $actions.Add("usunięto z $($removedGroups.Count) grup")
    }

    if ($payload.HideFromAddressList) {
        try {
            Set-ADUser -Identity $user -Replace @{ msExchHideFromAddressLists = $true } @common -ErrorAction Stop
            $actions.Add('ukryto w GAL')
        } catch {
            $actions.Add('pominięto msExchHideFromAddressLists (brak atrybutu w schemacie)')
        }
    }

    if (-not [string]::IsNullOrWhiteSpace([string]$payload.DescriptionNote)) {
        $prefix = if ([string]::IsNullOrWhiteSpace($user.Description)) { '' } else { "$($user.Description) | " }
        $newDesc = "$prefix[Offboarding $(Get-Date -Format 'yyyy-MM-dd')] $($payload.DescriptionNote)"
        Set-ADUser -Identity $user -Description $newDesc @common -ErrorAction Stop
    }

    if (-not [string]::IsNullOrWhiteSpace([string]$payload.TargetOu)) {
        $ou = Get-ADOrganizationalUnit -Identity ([string]$payload.TargetOu) @common -ErrorAction Stop
        Move-ADObject -Identity $user.DistinguishedName -TargetPath $ou.DistinguishedName @common -ErrorAction Stop
        $actions.Add("przeniesiono do OU $($ou.Name)")
    }

    [pscustomobject]@{
        Success = $true
        Identity = [string]$user.SamAccountName
        RemovedGroups = $removedGroups.ToArray()
        Message = "Offboarding zakończony ($($actions -join ', '))."
    } | ConvertTo-Json -Depth 4 -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
