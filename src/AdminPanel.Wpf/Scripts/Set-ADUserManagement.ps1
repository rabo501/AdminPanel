[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('ResetPassword','Unlock','Enable','Disable','Move','SetProperties','AddToGroup','RemoveFromGroup','SetExpiration','ClearExpiration','PasswordNeverExpires','PasswordExpires','RequirePasswordChange')]
    [string]$Action,
    [Parameter(Mandatory)][string]$Identity,
    [string]$TargetOu,
    [string]$DomainController
)

# PowerShell 5.1: jawne UTF-8 dla przekierowanych strumieni aplikacji.
[Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $common = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $common.Server = $DomainController }

    $inputText = if ([Console]::IsInputRedirected) { [Console]::In.ReadToEnd() } else { '' }
    $payload = @{}
    if (-not [string]::IsNullOrWhiteSpace($inputText)) {
        $parsed = $inputText | ConvertFrom-Json -ErrorAction Stop
        foreach ($property in $parsed.PSObject.Properties) { $payload[$property.Name] = $property.Value }
    }

    $user = Get-ADUser -Identity $Identity -Properties PasswordNeverExpires @common -ErrorAction Stop
    switch ($Action) {
        'ResetPassword' {
            if (-not $payload.PasswordBase64) { throw 'Nie przekazano nowego hasła.' }
            $passwordBytes = [Convert]::FromBase64String([string]$payload.PasswordBase64)
            $plainPassword = $null
            $securePassword = $null
            try {
                $plainPassword = [Text.Encoding]::UTF8.GetString($passwordBytes)
                if ([string]::IsNullOrWhiteSpace($plainPassword)) { throw 'Nowe hasło nie może być puste.' }
                $securePassword = ConvertTo-SecureString -String $plainPassword -AsPlainText -Force
                Set-ADAccountPassword -Identity $user -Reset -NewPassword $securePassword @common -ErrorAction Stop
                if (-not $user.PasswordNeverExpires) {
                    Set-ADUser -Identity $user -ChangePasswordAtLogon $true @common -ErrorAction Stop
                    $message = 'Hasło zresetowano; zmiana przy następnym logowaniu została wymuszona.'
                } else { $message = 'Hasło zresetowano; konto ma ustawione hasło bezterminowe.' }
            }
            finally {
                [Array]::Clear($passwordBytes, 0, $passwordBytes.Length)
                $plainPassword = $null
                if ($null -ne $securePassword) { $securePassword.Dispose() }
            }
        }
        'Unlock' { Unlock-ADAccount -Identity $user @common -ErrorAction Stop; $message = 'Konto odblokowano.' }
        'Enable' { Enable-ADAccount -Identity $user @common -ErrorAction Stop; $message = 'Konto włączono.' }
        'Disable' { Disable-ADAccount -Identity $user @common -ErrorAction Stop; $message = 'Konto wyłączono.' }
        'Move' {
            if ([string]::IsNullOrWhiteSpace($TargetOu)) { throw 'Nie wskazano docelowej jednostki OU.' }
            $ou = Get-ADOrganizationalUnit -Identity $TargetOu @common -ErrorAction Stop
            Move-ADObject -Identity $user.DistinguishedName -TargetPath $ou.DistinguishedName @common -ErrorAction Stop
            $message = "Konto przeniesiono do OU: $($ou.Name)."
        }
        'SetProperties' {
            # Używamy jawnego mapowania na atrybuty LDAP zamiast splattingu
            # parametrów Set-ADUser. Zapobiega to przypadkowemu wyborowi innego
            # zestawu parametrów (np. operacji związanych z hasłem).
            $attributeMap = @{
                DisplayName = 'displayName'
                GivenName = 'givenName'
                Surname = 'sn'
                EmailAddress = 'mail'
                Department = 'department'
                Title = 'title'
                Description = 'description'
                Office = 'physicalDeliveryOfficeName'
                OfficePhone = 'telephoneNumber'
                Company = 'company'
                StreetAddress = 'streetAddress'
                City = 'l'
                State = 'st'
                PostalCode = 'postalCode'
                Country = 'c'
            }
            $replace = @{}
            $clear = [System.Collections.Generic.List[string]]::new()
            foreach ($key in $attributeMap.Keys) {
                if ($payload.ContainsKey($key)) {
                    $value = [string]$payload[$key]
                    if ([string]::IsNullOrWhiteSpace($value)) {
                        $clear.Add($attributeMap[$key])
                    } else {
                        $replace[$attributeMap[$key]] = $value
                    }
                }
            }
            if ($replace.Count -eq 0 -and $clear.Count -eq 0) {
                throw 'Nie przekazano żadnych obsługiwanych atrybutów.'
            }
            $setParameters = @{ Identity = $user; ErrorAction = 'Stop' }
            if ($replace.Count -gt 0) { $setParameters['Replace'] = $replace }
            if ($clear.Count -gt 0) { $setParameters['Clear'] = $clear.ToArray() }
            if ($common.ContainsKey('Server')) { $setParameters['Server'] = $common.Server }
            Set-ADUser @setParameters
            $message = 'Zaktualizowano wyłącznie przekazane atrybuty użytkownika.'
        }
        'AddToGroup' {
            if ([string]::IsNullOrWhiteSpace([string]$payload.Group)) { throw 'Nie wskazano grupy.' }
            $group = Get-ADGroup -Identity ([string]$payload.Group) @common -ErrorAction Stop
            Add-ADGroupMember -Identity $group -Members $user -Confirm:$false @common -ErrorAction Stop
            $message = "Dodano użytkownika do grupy $($group.Name)."
        }
        'RemoveFromGroup' {
            if ([string]::IsNullOrWhiteSpace([string]$payload.Group)) { throw 'Nie wskazano grupy.' }
            $group = Get-ADGroup -Identity ([string]$payload.Group) @common -ErrorAction Stop
            Remove-ADGroupMember -Identity $group -Members $user -Confirm:$false @common -ErrorAction Stop
            $message = "Usunięto użytkownika z grupy $($group.Name)."
        }
        'SetExpiration' {
            if ([string]::IsNullOrWhiteSpace([string]$payload.Date)) { throw 'Nie wskazano daty wygaśnięcia.' }
            $date = [DateTime]::Parse([string]$payload.Date, [Globalization.CultureInfo]::InvariantCulture)
            Set-ADAccountExpiration -Identity $user -DateTime $date @common -ErrorAction Stop
            $message = "Ustawiono wygaśnięcie konta: $($date.ToString('yyyy-MM-dd'))."
        }
        'ClearExpiration' {
            Clear-ADAccountExpiration -Identity $user @common -ErrorAction Stop
            $message = 'Usunięto datę wygaśnięcia konta.'
        }
        'PasswordNeverExpires' {
            Set-ADUser -Identity $user -PasswordNeverExpires $true @common -ErrorAction Stop
            $message = 'Ustawiono hasło bezterminowe.'
        }
        'PasswordExpires' {
            Set-ADUser -Identity $user -PasswordNeverExpires $false @common -ErrorAction Stop
            $message = 'Przywrócono wygasanie hasła zgodnie z polityką domeny.'
        }
        'RequirePasswordChange' {
            Set-ADUser -Identity $user -ChangePasswordAtLogon $true @common -ErrorAction Stop
            $message = 'Wymuszono zmianę hasła przy następnym logowaniu.'
        }
    }

    [PSCustomObject]@{ Success = $true; Identity = [string]$user.SamAccountName; Action = $Action; Message = $message } |
        ConvertTo-Json -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}