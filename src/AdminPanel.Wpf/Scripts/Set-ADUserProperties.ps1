[CmdletBinding()]
param([Parameter(Mandatory)][string]$Identity,[string]$DomainController)
# PowerShell 5.1: jawne UTF-8 dla przekierowanych strumieni aplikacji.
[Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $lookupParameters = @{ Identity = $Identity; ErrorAction = 'Stop' }
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $lookupParameters['Server'] = $DomainController }
    $user = Get-ADUser @lookupParameters
    $inputText = [Console]::In.ReadToEnd()
    if ([string]::IsNullOrWhiteSpace($inputText)) { throw 'Nie otrzymano danych do aktualizacji profilu użytkownika.' }
    $payload = $inputText | ConvertFrom-Json -ErrorAction Stop
    $attributeMap = @{
        DisplayName='displayName'; GivenName='givenName'; Surname='sn'; EmailAddress='mail'
        Department='department'; Title='title'; Description='description'
        Office='physicalDeliveryOfficeName'; OfficePhone='telephoneNumber'; Company='company'
        StreetAddress='streetAddress'; City='l'; State='st'; PostalCode='postalCode'; Country='c'
    }
    $replace=@{}; $clear=[System.Collections.Generic.List[string]]::new()
    foreach ($property in $payload.PSObject.Properties) {
        if (-not $attributeMap.ContainsKey($property.Name)) { throw "Nieobsługiwane pole profilu: $($property.Name)" }
        $value=[string]$property.Value; $ldapName=$attributeMap[$property.Name]
        if ([string]::IsNullOrWhiteSpace($value)) { $clear.Add($ldapName) } else { $replace[$ldapName]=$value }
    }
    if ($replace.Count -eq 0 -and $clear.Count -eq 0) { throw 'Nie przekazano żadnych pól do aktualizacji.' }
    $parameters=@{Identity=$user; ErrorAction='Stop'}
    if ($replace.Count -gt 0) { $parameters['Replace']=$replace }
    if ($clear.Count -gt 0) { $parameters['Clear']=$clear.ToArray() }
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $parameters['Server']=$DomainController }
    Set-ADUser @parameters
    [PSCustomObject]@{Success=$true; Identity=$user.SamAccountName; Action='SetProperties'; UpdatedFields=@($payload.PSObject.Properties.Name); Message='Zaktualizowano wyłącznie przekazane atrybuty użytkownika.'} | ConvertTo-Json -Depth 4 -Compress
}
catch { [Console]::Error.WriteLine(($_ | Out-String)); exit 1 }
