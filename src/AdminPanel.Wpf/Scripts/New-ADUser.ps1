[CmdletBinding()]
param(
    [string]$DomainController
)

[Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

try {
    Import-Module ActiveDirectory -ErrorAction Stop
    $common = @{}
    if (-not [string]::IsNullOrWhiteSpace($DomainController)) { $common.Server = $DomainController }

    $inputText = if ([Console]::IsInputRedirected) { [Console]::In.ReadToEnd() } else { '' }
    if ([string]::IsNullOrWhiteSpace($inputText)) { throw 'Brak danych nowego konta.' }
    $payload = $inputText | ConvertFrom-Json -ErrorAction Stop

    $sam = [string]$payload.SamAccountName
    $name = [string]$payload.Name
    $path = [string]$payload.Path
    if ($sam -notmatch '^[a-zA-Z0-9._-]{1,20}$') { throw 'Login musi mieć 1–20 znaków: litery, cyfry, kropka, podkreślenie lub łącznik.' }
    if ([string]::IsNullOrWhiteSpace($name)) { throw 'Nazwa użytkownika jest wymagana.' }
    if ([string]::IsNullOrWhiteSpace($path)) { throw 'Wybierz docelową jednostkę OU.' }

    $existing = Get-ADUser -Identity $sam @common -ErrorAction SilentlyContinue
    if ($existing) { throw "Konto o loginie $sam już istnieje." }
    $ou = Get-ADOrganizationalUnit -Identity $path @common -ErrorAction Stop

    $attributes = @{}
    $template = $null
    if (-not [string]::IsNullOrWhiteSpace([string]$payload.TemplateIdentity)) {
        $template = Get-ADUser -Identity ([string]$payload.TemplateIdentity) -Properties Department,Title,Description,physicalDeliveryOfficeName,telephoneNumber,Company,mail,StreetAddress,City,State,PostalCode,Country,MemberOf @common -ErrorAction Stop
        $attributes.Department = $template.Department
        $attributes.Title = $template.Title
        $attributes.Description = $template.Description
        $attributes.Office = $template.physicalDeliveryOfficeName
        $attributes.OfficePhone = $template.telephoneNumber
        $attributes.Company = $template.Company
        $attributes.EmailAddress = $template.mail
        $attributes.StreetAddress = $template.StreetAddress
        $attributes.City = $template.City
        $attributes.State = $template.State
        $attributes.PostalCode = $template.PostalCode
        $attributes.Country = $template.Country
    }

    foreach ($key in @('Department','Title','Description','Office','OfficePhone','Company','EmailAddress','StreetAddress','City','State','PostalCode','Country')) {
        $property = $payload.PSObject.Properties[$key]
        if ($property -and -not [string]::IsNullOrWhiteSpace([string]$property.Value)) { $attributes[$key] = [string]$property.Value }
    }

    $newParameters = @{
        Name = $name
        DisplayName = $name
        SamAccountName = $sam
        Path = $ou.DistinguishedName
        Enabled = $false
        OtherAttributes = @{}
        ErrorAction = 'Stop'
    }
    if (-not [string]::IsNullOrWhiteSpace([string]$payload.UserPrincipalName)) { $newParameters.UserPrincipalName = [string]$payload.UserPrincipalName }
    if ($attributes.EmailAddress) { $newParameters.EmailAddress = $attributes.EmailAddress }
    $attributeMap = @{
        Department='department'
        Title='title'
        Description='description'
        Office='physicalDeliveryOfficeName'
        OfficePhone='telephoneNumber'
        Company='company'
        StreetAddress='streetAddress'
        City='l'
        State='st'
        PostalCode='postalCode'
        Country='c'
    }
    foreach ($mapping in $attributeMap.GetEnumerator()) {
        if ($attributes.ContainsKey($mapping.Key) -and -not [string]::IsNullOrWhiteSpace([string]$attributes[$mapping.Key])) {
            $newParameters.OtherAttributes[$mapping.Value] = [string]$attributes[$mapping.Key]
        }
    }
    if ($common.ContainsKey('Server')) { $newParameters.Server = $common.Server }

    New-ADUser @newParameters
    $copiedGroups = 0
    $groupFailures = [System.Collections.Generic.List[string]]::new()
    if ($template -and [bool]$payload.CopyGroups) {
        $directGroups = @($template.MemberOf | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) })
        foreach ($groupDn in $directGroups) {
            try {
                $group = Get-ADGroup -Identity $groupDn @common -ErrorAction Stop
                Add-ADGroupMember -Identity $group -Members $sam -Confirm:$false @common -ErrorAction Stop
                $copiedGroups++
            }
            catch { $groupFailures.Add("$groupDn : $($_.Exception.Message)") }
        }
    }

    $message = "Utworzono wyłączone konto $sam w OU $($ou.Name). Nie ustawiono hasła. Skopiowane grupy: $copiedGroups."
    if ($groupFailures.Count -gt 0) {
        $message += " Nie udało się dodać do $($groupFailures.Count) grup: " + ($groupFailures -join ' | ')
    }
    [PSCustomObject]@{
        Success = $true
        Warning = ($groupFailures.Count -gt 0)
        Identity = $sam
        Message = $message
    } | ConvertTo-Json -Compress
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
