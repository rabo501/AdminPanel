[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('ResetPassword','Unlock','Enable','Disable','Move')][string]$Action,
    [Parameter(Mandatory)][string]$Identity,
    [string]$TargetOu,
    [string]$DomainController
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop

    $common = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) {
        $common.Server = $DomainController
    }

    $user = Get-ADUser -Identity $Identity -Properties PasswordNeverExpires @common -ErrorAction Stop
    switch ($Action) {
        'ResetPassword' {
            $inputText = [Console]::In.ReadToEnd()
            if ([string]::IsNullOrWhiteSpace($inputText)) {
                throw 'Nie przekazano nowego hasła.'
            }
            $payload = $inputText | ConvertFrom-Json -ErrorAction Stop
            $plainPassword = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([string]$payload.PasswordBase64))
            if ([string]::IsNullOrWhiteSpace($plainPassword)) {
                throw 'Nowe hasło nie może być puste.'
            }
            $securePassword = ConvertTo-SecureString -String $plainPassword -AsPlainText -Force
            Set-ADAccountPassword -Identity $user -Reset -NewPassword $securePassword @common -ErrorAction Stop
            if (-not $user.PasswordNeverExpires) {
                Set-ADUser -Identity $user -ChangePasswordAtLogon $true @common -ErrorAction Stop
                $message = 'Hasło zostało zresetowane. Użytkownik będzie musiał zmienić je przy następnym logowaniu.'
            }
            else {
                $message = 'Hasło zostało zresetowane. Konto ma ustawioną politykę hasła bezterminowego, dlatego nie wymuszono zmiany przy następnym logowaniu.'
            }
            $plainPassword = $null
            $payload = $null
        }
        'Unlock' {
            Unlock-ADAccount -Identity $user @common -ErrorAction Stop
            $message = 'Konto użytkownika zostało odblokowane.'
        }
        'Enable' {
            Enable-ADAccount -Identity $user @common -ErrorAction Stop
            $message = 'Konto użytkownika zostało włączone.'
        }
        'Disable' {
            Disable-ADAccount -Identity $user @common -ErrorAction Stop
            $message = 'Konto użytkownika zostało wyłączone.'
        }
        'Move' {
            if ([string]::IsNullOrWhiteSpace($TargetOu)) { throw 'Nie wskazano docelowej jednostki organizacyjnej.' }
            $ou = Get-ADOrganizationalUnit -Identity $TargetOu @common -ErrorAction Stop
            Move-ADObject -Identity $user.DistinguishedName -TargetPath $ou.DistinguishedName @common -ErrorAction Stop
            $message = "Użytkownik został przeniesiony do OU: $($ou.Name)."
        }
    }

    [PSCustomObject]@{
        Success = $true
        Identity = [string]$user.SamAccountName
        Action = $Action
        Message = $message
    } | ConvertTo-Json -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
