using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using AdminPanel.Models;
using Microsoft.Extensions.Configuration;

namespace AdminPanel.Services;

/// <summary>
/// Zarządzanie kontami użytkowników Active Directory przez ograniczone, zatwierdzone skrypty PowerShell 5.1.
/// Operacje wykonywane są w bieżącym kontekście Windows.
/// </summary>
public sealed class ActiveDirectoryUserService
{
    private readonly PowerShellRunner _powerShell;
    private readonly AuditLogService _audit;
    private readonly IConfiguration _configuration;

    public ActiveDirectoryUserService(
        PowerShellRunner powerShell,
        AuditLogService audit,
        IConfiguration configuration)
    {
        _powerShell = powerShell;
        _audit = audit;
        _configuration = configuration;
    }

    public Task LogUserExportAsync(int count, string filePath, CancellationToken cancellationToken = default)
        => _audit.WriteAsync("Eksport raportu użytkowników AD", filePath, "Sukces",
            $"Wyeksportowano {count} rekordów do pliku CSV.", cancellationToken);

    public async Task<IReadOnlyList<AdGroup>> SearchGroupsAsync(string searchText, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(searchText);
        var cleanSearch = InputValidation.ValidateSingleLineText(searchText, 256, nameof(searchText));
        var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        var searchBase = InputValidation.ValidateOptionalDistinguishedName(_configuration["ActiveDirectory:SearchBase"], "SearchBase");

        try
        {
            IReadOnlyList<AdGroup> groups;
            if (OperatingSystem.IsWindows())
            {
                groups = await LdapDirectoryReader.SearchGroupsAsync(cleanSearch, domainController, searchBase, cancellationToken);
            }
            else
            {
                var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ADGroups.ps1");
                var arguments = new List<string> { "-SearchText", cleanSearch };
                if (!string.IsNullOrWhiteSpace(domainController))
                {
                    arguments.Add("-DomainController");
                    arguments.Add(domainController);
                }
                if (!string.IsNullOrWhiteSpace(searchBase))
                {
                    arguments.Add("-SearchBase");
                    arguments.Add(searchBase);
                }

                var result = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken);
                if (!result.Success)
                {
                    var message = string.IsNullOrWhiteSpace(result.StandardError)
                        ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                        : result.StandardError.Trim();
                    throw new InvalidOperationException(message);
                }

                var response = JsonSerializer.Deserialize<AdGroupSearchResult>(result.StandardOutput, AdminPanelJson.Options);
                groups = response?.Groups ?? [];
            }

            await _audit.WriteAsync("Wyszukiwanie grup Active Directory", searchText, "Sukces",
                $"Znaleziono {groups.Count} grup (limit 200).");
            return groups;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.WriteAsync("Wyszukiwanie grup Active Directory", searchText, "Błąd", ex.Message, CancellationToken.None);
            throw;
        }
    }

    public async Task<string> CreateUserAsync(
        string name,
        string samAccountName,
        string userPrincipalName,
        string targetOu,
        string emailAddress,
        string department,
        string title,
        string? templateIdentity,
        bool copyGroups,
        CancellationToken cancellationToken = default)
    {
        OperationModeGuard.EnsureWriteAllowed(_configuration, "Tworzenie użytkownika AD");

        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var cleanSam = InputValidation.ValidateSamAccountName(samAccountName, nameof(samAccountName));
        var cleanOu = InputValidation.ValidateDistinguishedName(targetOu, nameof(targetOu), requireOuPrefix: true);
        if (!string.IsNullOrWhiteSpace(templateIdentity))
            InputValidation.ValidateSamAccountName(templateIdentity, nameof(templateIdentity));

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "New-ADUser.ps1");
        var arguments = new List<string>();
        var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        if (!string.IsNullOrWhiteSpace(domainController))
        {
            arguments.Add("-DomainController");
            arguments.Add(domainController);
        }

        var payload = JsonSerializer.Serialize(new
        {
            Name = name.Trim(),
            SamAccountName = samAccountName.Trim(),
            UserPrincipalName = userPrincipalName.Trim(),
            Path = targetOu,
            EmailAddress = emailAddress.Trim(),
            Department = department.Trim(),
            Title = title.Trim(),
            TemplateIdentity = templateIdentity ?? string.Empty,
            CopyGroups = copyGroups
        });

        try
        {
            var result = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken, payload);
            if (!result.Success)
            {
                var message = string.IsNullOrWhiteSpace(result.StandardError)
                    ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                    : result.StandardError.Trim();
                throw new InvalidOperationException(message);
            }

            var response = JsonSerializer.Deserialize<AdUserActionResponse>(
                result.StandardOutput, AdminPanelJson.Options);
            if (response is null || !response.Success)
                throw new InvalidOperationException(response?.Message ?? "Nie udało się potwierdzić utworzenia konta.");

            await _audit.WriteAsync("Active Directory – utworzenie użytkownika",
                samAccountName, response.Warning ? "Ostrzeżenie" : "Sukces", response.Message, CancellationToken.None);
            return response.Message;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.WriteAsync("Active Directory – utworzenie użytkownika",
                samAccountName, "Błąd", ex.Message, CancellationToken.None);
            throw;
        }
    }

    public async Task<AdUserDirectorySnapshot> GetUsersAsync(CancellationToken cancellationToken = default)
    {
        var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        var searchBase = InputValidation.ValidateOptionalDistinguishedName(_configuration["ActiveDirectory:SearchBase"], "SearchBase");

        try
        {
            AdUserDirectorySnapshot snapshot;
            if (OperatingSystem.IsWindows())
            {
                snapshot = await LdapDirectoryReader.GetUsersAsync(domainController, searchBase, cancellationToken);
            }
            else
            {
                var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ADUsers.ps1");
                var arguments = GetDirectoryArguments();

                var result = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken);
                if (!result.Success)
                {
                    var message = string.IsNullOrWhiteSpace(result.StandardError)
                        ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                        : result.StandardError.Trim();
                    throw new InvalidOperationException(message);
                }

                snapshot = JsonSerializer.Deserialize<AdUserDirectorySnapshot>(result.StandardOutput, AdminPanelJson.Options)
                    ?? throw new InvalidDataException("Active Directory zwróciło pustą lub nieprawidłową odpowiedź.");
            }

            await _audit.WriteAsync(
                "Odczyt użytkowników Active Directory",
                snapshot.Domain,
                "Sukces",
                $"Użytkownicy: {snapshot.Users.Count}; jednostki OU: {snapshot.OrganizationalUnits.Count}; kontroler: {snapshot.DomainController}.");

            return snapshot;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.WriteAsync("Odczyt użytkowników Active Directory", "Domena", "Błąd", ex.Message, CancellationToken.None);
            throw;
        }
    }

    public Task ExecuteAsync(
        string action,
        string samAccountName,
        string? targetOu = null,
        SecureString? newPassword = null,
        CancellationToken cancellationToken = default)
    {
        OperationModeGuard.EnsureWriteAllowed(_configuration, "Modyfikacja konta użytkownika AD");

        var cleanSam = InputValidation.ValidateSamAccountName(samAccountName, nameof(samAccountName));

        var allowedActions = new[] { "ResetPassword", "Unlock", "Enable", "Disable", "Move" };
        if (!allowedActions.Contains(action, StringComparer.Ordinal))
            throw new ArgumentOutOfRangeException(nameof(action), "Niedozwolona operacja na koncie AD.");

        string? validatedOu = null;
        if (action == "Move")
        {
            validatedOu = InputValidation.ValidateDistinguishedName(targetOu, nameof(targetOu), requireOuPrefix: true);
            if (!validatedOu.Contains(",DC=", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Nieprawidłowy identyfikator docelowej jednostki OU.", nameof(targetOu));
        }

        if (action == "ResetPassword" && (newPassword is null || newPassword.Length < 1))
            throw new ArgumentException("Wprowadź nowe hasło.", nameof(newPassword));

        return ExecuteCoreAsync(action, cleanSam, validatedOu, newPassword, cancellationToken);
    }

    private async Task ExecuteCoreAsync(
        string action,
        string samAccountName,
        string? targetOu,
        SecureString? newPassword,
        CancellationToken cancellationToken)
    {
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Set-ADUserManagement.ps1");
        var arguments = new List<string> { "-Action", action, "-Identity", samAccountName };
        if (!string.IsNullOrWhiteSpace(targetOu))
        {
            arguments.Add("-TargetOu");
            arguments.Add(targetOu);
        }

        var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        if (!string.IsNullOrWhiteSpace(domainController))
        {
            arguments.Add("-DomainController");
            arguments.Add(domainController);
        }

        string? standardInput = null;
        if (action == "ResetPassword")
        {
            var passwordPointer = IntPtr.Zero;
            var charBuffer = new char[newPassword!.Length];
            byte[]? passwordBytes = null;
            try
            {
                passwordPointer = Marshal.SecureStringToGlobalAllocUnicode(newPassword);
                Marshal.Copy(passwordPointer, charBuffer, 0, charBuffer.Length);
                passwordBytes = Encoding.UTF8.GetBytes(charBuffer);
                standardInput = JsonSerializer.Serialize(new { PasswordBase64 = Convert.ToBase64String(passwordBytes) });
            }
            finally
            {
                Array.Clear(charBuffer, 0, charBuffer.Length);
                if (passwordBytes is not null)
                    CryptographicOperations.ZeroMemory(passwordBytes);
                if (passwordPointer != IntPtr.Zero)
                    Marshal.ZeroFreeGlobalAllocUnicode(passwordPointer);
            }
        }

        try
        {
            var result = await _powerShell.RunScriptFileAsync(
                scriptPath, arguments, cancellationToken, standardInput);

            if (!result.Success)
            {
                var message = string.IsNullOrWhiteSpace(result.StandardError)
                    ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                    : result.StandardError.Trim();

                throw new InvalidOperationException(message);
            }

            var response = JsonSerializer.Deserialize<AdUserActionResponse>(
                result.StandardOutput,
                AdminPanelJson.Options);

            if (response is null || !response.Success)
                throw new InvalidOperationException(response?.Message ?? "Nie udało się potwierdzić wykonania operacji.");

            await _audit.WriteAsync(
                $"Active Directory – {GetActionLabel(action)}",
                samAccountName,
                "Sukces",
                response.Message,
                CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.WriteAsync(
                $"Active Directory – {GetActionLabel(action)}",
                samAccountName,
                "Błąd",
                ex.Message,
                CancellationToken.None);
            throw;
        }
        finally
        {
            standardInput = null;
        }
    }

    public async Task ExecuteAdvancedAsync(
        string action,
        string samAccountName,
        IReadOnlyDictionary<string, string?> payload,
        CancellationToken cancellationToken = default)
    {
        OperationModeGuard.EnsureWriteAllowed(_configuration, "Zaawansowana modyfikacja konta AD");

        var cleanSam = InputValidation.ValidateSamAccountName(samAccountName, nameof(samAccountName));
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "SetProperties", "AddToGroup", "RemoveFromGroup", "SetExpiration",
            "ClearExpiration", "PasswordNeverExpires", "PasswordExpires", "RequirePasswordChange"
        };
        if (!allowed.Contains(action))
            throw new ArgumentOutOfRangeException(nameof(action), "Niedozwolona operacja administracyjna.");

        var isPropertyUpdate = action == "SetProperties";
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts",
            isPropertyUpdate ? "Set-ADUserProperties.ps1" : "Set-ADUserManagement.ps1");
        var arguments = isPropertyUpdate
            ? new List<string> { "-Identity", cleanSam }
            : new List<string> { "-Action", action, "-Identity", cleanSam };
        var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        if (!string.IsNullOrWhiteSpace(domainController))
        {
            arguments.Add("-DomainController");
            arguments.Add(domainController);
        }

        var standardInput = JsonSerializer.Serialize(payload);
        try
        {
            var result = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken, standardInput);
            if (!result.Success)
            {
                var message = string.IsNullOrWhiteSpace(result.StandardError)
                    ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                    : result.StandardError.Trim();
                throw new InvalidOperationException(message);
            }

            var response = JsonSerializer.Deserialize<AdUserActionResponse>(
                result.StandardOutput,
                AdminPanelJson.Options);
            if (response is null || !response.Success)
                throw new InvalidOperationException(response?.Message ?? "Nie udało się potwierdzić operacji.");

            await _audit.WriteAsync(
                $"Active Directory – {GetActionLabel(action)}",
                samAccountName,
                "Sukces",
                response.Message,
                CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.WriteAsync(
                $"Active Directory – {GetActionLabel(action)}",
                samAccountName,
                "Błąd",
                ex.Message,
                CancellationToken.None);
            throw;
        }
    }

    private List<string> GetDirectoryArguments()
    {
        var arguments = new List<string>();
        var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        var searchBase = InputValidation.ValidateOptionalDistinguishedName(_configuration["ActiveDirectory:SearchBase"], "SearchBase");

        if (!string.IsNullOrWhiteSpace(domainController))
        {
            arguments.Add("-DomainController");
            arguments.Add(domainController);
        }
        if (!string.IsNullOrWhiteSpace(searchBase))
        {
            arguments.Add("-SearchBase");
            arguments.Add(searchBase);
        }

        return arguments;
    }

    private static string GetActionLabel(string action) => action switch
    {
        "ResetPassword" => "Reset hasła",
        "Unlock" => "Odblokowanie konta",
        "Enable" => "Włączenie konta",
        "Disable" => "Wyłączenie konta",
        "Move" => "Zmiana jednostki OU",
        "SetProperties" => "Edycja danych użytkownika",
        "AddToGroup" => "Dodanie do grupy",
        "RemoveFromGroup" => "Usunięcie z grupy",
        "SetExpiration" => "Ustawienie wygaśnięcia konta",
        "ClearExpiration" => "Usunięcie wygaśnięcia konta",
        "PasswordNeverExpires" => "Ustawienie hasła bezterminowego",
        "PasswordExpires" => "Przywrócenie wygasania hasła",
        "RequirePasswordChange" => "Wymuszenie zmiany hasła",
        _ => action
    };

    public async Task<AdUserOffboardingResult> OffboardUserAsync(
        AdUserOffboardingRequest request,
        CancellationToken cancellationToken = default)
    {
        OperationModeGuard.EnsureWriteAllowed(_configuration, "Offboarding użytkownika AD");

        ArgumentNullException.ThrowIfNull(request);
        var cleanSam = InputValidation.ValidateSamAccountName(request.SamAccountName, nameof(request));
        var validatedOu = InputValidation.ValidateOptionalDistinguishedName(request.TargetOu, nameof(request), requireOuPrefix: true);

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Invoke-ADUserOffboarding.ps1");
        var arguments = new List<string> { "-Identity", cleanSam };
        var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        if (!string.IsNullOrWhiteSpace(domainController))
        {
            arguments.Add("-DomainController");
            arguments.Add(domainController);
        }

        var payload = JsonSerializer.Serialize(new
        {
            request.DisableAccount,
            request.ScramblePassword,
            request.RemoveFromAllGroups,
            request.HideFromAddressList,
            TargetOu = validatedOu,
            DescriptionNote = InputValidation.ValidateSingleLineText(request.DescriptionNote, 500, nameof(request))
        });

        try
        {
            var result = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken, payload);
            if (!result.Success)
            {
                var err = string.IsNullOrWhiteSpace(result.StandardError)
                    ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                    : result.StandardError.Trim();
                throw new InvalidOperationException(err);
            }

            var parsed = JsonSerializer.Deserialize<AdUserOffboardingResult>(
                result.StandardOutput,
                AdminPanelJson.Options)
                ?? throw new InvalidOperationException("Nie udało się potwierdzić operacji offboardingu.");

            var groupsInfo = parsed.RemovedGroups.Count > 0
                ? $" Usunięto z grup: {string.Join(", ", parsed.RemovedGroups)}."
                : string.Empty;

            await _audit.WriteAsync(
                "Active Directory – Offboarding użytkownika",
                request.SamAccountName,
                "Sukces",
                parsed.Message + groupsInfo,
                CancellationToken.None);

            return parsed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.WriteAsync(
                "Active Directory – Offboarding użytkownika",
                request.SamAccountName,
                "Błąd",
                ex.Message,
                CancellationToken.None);
            throw;
        }
    }

    private sealed class AdUserActionResponse
    {
        public bool Success { get; init; }
        public bool Warning { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    public async Task<AdGroupMembersResult> GetGroupMembersAsync(
        string groupIdentity,
        bool recursive,
        CancellationToken cancellationToken = default)
    {
        var cleanIdentity = InputValidation.ValidateSingleLineText(groupIdentity, 512, nameof(groupIdentity));
        if (string.IsNullOrWhiteSpace(cleanIdentity))
            throw new ArgumentException("Identyfikator grupy nie może być pusty.", nameof(groupIdentity));

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Get-ADGroupMembers.ps1");
        var arguments = new List<string> { "-Identity", cleanIdentity };
        if (recursive)
            arguments.Add("-Recursive");

        var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        if (!string.IsNullOrWhiteSpace(domainController))
        {
            arguments.Add("-DomainController");
            arguments.Add(domainController);
        }

        var result = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken);
        if (!result.Success || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            var err = string.IsNullOrWhiteSpace(result.StandardError)
                ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                : result.StandardError.Trim();
            await _audit.WriteAsync("Odczyt członków grupy AD", groupIdentity, "Błąd", err, CancellationToken.None);
            throw new InvalidOperationException(err);
        }

        var parsed = JsonSerializer.Deserialize<AdGroupMembersResult>(
            result.StandardOutput,
            AdminPanelJson.Options)
            ?? throw new InvalidOperationException("Nie udało się odczytać listy członków grupy.");

        await _audit.WriteAsync(
            "Odczyt członków grupy AD",
            parsed.GroupName,
            "Sukces",
            $"Członków ({(recursive ? "rekurencyjnie" : "bezpośrednio")}): {parsed.Members.Count}.",
            CancellationToken.None);
        return parsed;
    }

    public async Task<string> RemoveDirectGroupMembersAsync(
        string groupDistinguishedName,
        IReadOnlyCollection<string> memberDistinguishedNames,
        CancellationToken cancellationToken = default)
    {
        OperationModeGuard.EnsureWriteAllowed(_configuration, "Usuwanie członków grupy AD");

        var groupDn = InputValidation.ValidateSingleLineText(groupDistinguishedName, 2048, nameof(groupDistinguishedName));
        if (string.IsNullOrWhiteSpace(groupDn))
            throw new ArgumentException("Nie wskazano grupy AD.", nameof(groupDistinguishedName));
        ArgumentNullException.ThrowIfNull(memberDistinguishedNames);
        var memberDns = memberDistinguishedNames
            .Select(x => InputValidation.ValidateSingleLineText(x, 2048, nameof(memberDistinguishedNames)))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (memberDns.Length == 0 || memberDns.Length > 200)
            throw new ArgumentException("Zaznacz od 1 do 200 kont użytkowników.", nameof(memberDistinguishedNames));

        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Scripts", "Remove-ADGroupMembers.ps1");
        var arguments = new List<string> { "-GroupIdentity", groupDn };
        var domainController = InputValidation.ValidateOptionalDomainController(_configuration["ActiveDirectory:DomainController"], "DomainController");
        if (!string.IsNullOrWhiteSpace(domainController))
        {
            arguments.Add("-DomainController");
            arguments.Add(domainController);
        }

        var standardInput = JsonSerializer.Serialize(new { DistinguishedNames = memberDns });
        try
        {
            var result = await _powerShell.RunScriptFileAsync(scriptPath, arguments, cancellationToken, standardInput);
            if (!result.Success)
            {
                var error = string.IsNullOrWhiteSpace(result.StandardError)
                    ? $"PowerShell zakończył działanie kodem {result.ExitCode}."
                    : result.StandardError.Trim();
                throw new InvalidOperationException(error);
            }

            var response = JsonSerializer.Deserialize<GroupMemberRemovalResponse>(
                result.StandardOutput,
                AdminPanelJson.Options)
                ?? throw new InvalidOperationException("Nie udało się potwierdzić usunięcia członków grupy.");

            if (!response.Success)
                throw new InvalidOperationException(response.Message);

            await _audit.WriteAsync(
                "Active Directory – usunięcie członków grupy",
                response.GroupName,
                "Sukces",
                $"Usunięto {response.RemovedCount} kont: {string.Join(", ", response.Removed)}.",
                CancellationToken.None);
            return response.Message;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.WriteAsync(
                "Active Directory – usunięcie członków grupy",
                groupDn,
                "Błąd",
                ex.Message,
                CancellationToken.None);
            throw;
        }
    }

    private sealed class GroupMemberRemovalResponse
    {
        public bool Success { get; init; }
        public string GroupName { get; init; } = string.Empty;
        public int RemovedCount { get; init; }
        public List<string> Removed { get; init; } = [];
        public string Message { get; init; } = string.Empty;
    }
}
