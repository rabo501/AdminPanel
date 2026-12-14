using System.ComponentModel;
using System.Security;
using System.Windows.Data;
using AdminPanel.Collections;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class AdUsersViewModel : ObservableObject
{
    private readonly ActiveDirectoryUserService _service;
    private readonly UserTemplateService _templateService;
    private readonly HostInventoryCacheService _hostCache;
    private readonly ApplicationSettingsService _settings;
    private readonly IDialogService _dialogs;
    private CancellationTokenSource? _searchDebounceCts;
    private bool _hasLoaded;

    public RangeObservableCollection<AdUser> Users { get; } = [];
    public RangeObservableCollection<AdOrganizationalUnit> OrganizationalUnits { get; } = [];
    public RangeObservableCollection<AdGroup> GroupSearchResults { get; } = [];
    public RangeObservableCollection<UserTemplate> UserTemplates { get; } = [];
    public ICollectionView FilteredUsers { get; }

    public IReadOnlyList<string> QuickFilters { get; } =
        ["Wszyscy", "Zablokowani", "Wyłączeni", "Hasło wygasłe", "Hasło bezterminowe", "Nieaktywni"];

    [ObservableProperty] private AdUser? selectedUser;
    [ObservableProperty] private AdUser? compareWithUser;
    [ObservableProperty] private string comparisonText = "Wybierz drugie konto i kliknij „Porównaj konta”.";
    [ObservableProperty] private AdOrganizationalUnit? selectedOrganizationalUnit;
    [ObservableProperty] private string domainName = "Niepołączono";
    [ObservableProperty] private string domainController = string.Empty;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusText = "Wybierz „Odśwież”, aby pobrać konta użytkowników z Active Directory.";
    [ObservableProperty] private string lastErrorText = string.Empty;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private int userCount;
    [ObservableProperty] private int enabledCount;
    [ObservableProperty] private int disabledCount;
    [ObservableProperty] private int lockedCount;
    [ObservableProperty] private string editDisplayName = string.Empty;
    [ObservableProperty] private string editEmail = string.Empty;
    [ObservableProperty] private string editDepartment = string.Empty;
    [ObservableProperty] private string editTitle = string.Empty;
    [ObservableProperty] private string editDescription = string.Empty;
    [ObservableProperty] private string editOffice = string.Empty;
    [ObservableProperty] private string editPhone = string.Empty;
    [ObservableProperty] private string editCompany = string.Empty;
    [ObservableProperty] private string groupName = string.Empty;
    [ObservableProperty] private string expirationDateText = string.Empty;
    [ObservableProperty] private string newUserName = string.Empty;
    [ObservableProperty] private string newUserSam = string.Empty;
    [ObservableProperty] private string newUserUpn = string.Empty;
    [ObservableProperty] private string newUserEmail = string.Empty;
    [ObservableProperty] private string newUserDepartment = string.Empty;
    [ObservableProperty] private string newUserTitle = string.Empty;
    [ObservableProperty] private string templateSamAccountName = string.Empty;
    [ObservableProperty] private bool copyTemplateGroups;
    [ObservableProperty] private string templateGroupsSummary = string.Empty;
    [ObservableProperty] private string groupSearchText = string.Empty;
    [ObservableProperty] private AdGroup? selectedGroup;
    [ObservableProperty] private string selectedQuickFilter = "Wszyscy";
    [ObservableProperty] private UserTemplate? selectedUserTemplate;
    [ObservableProperty] private string newTemplateName = string.Empty;
    [ObservableProperty] private string activeSessionLocationsText = "Kliknij „Gdzie zalogowany?”, aby sprawdzić ostatnią znaną sesję użytkownika w pamięci podręcznej.";

    public string DefaultDisabledUsersOu => _settings.DisabledUsersOu;

    partial void OnSelectedGroupChanged(AdGroup? value)
    {
        if (value is not null)
            GroupName = value.DistinguishedName;
    }

    partial void OnSelectedUserChanged(AdUser? value)
    {
        EditDisplayName = value?.AdDisplayName ?? string.Empty;
        EditEmail = value?.EmailAddress ?? string.Empty;
        EditDepartment = value?.Department ?? string.Empty;
        EditTitle = value?.Title ?? string.Empty;
        EditDescription = value?.Description ?? string.Empty;
        EditOffice = value?.Office ?? string.Empty;
        EditPhone = value?.OfficePhone ?? string.Empty;
        EditCompany = value?.Company ?? string.Empty;
        ExpirationDateText = value?.AccountExpirationParsed is { } date
            ? date.ToLocalTime().ToString("yyyy-MM-dd") : string.Empty;
    }

    public AdUsersViewModel(
        ActiveDirectoryUserService service,
        UserTemplateService templateService,
        HostInventoryCacheService hostCache,
        ApplicationSettingsService settings,
        IDialogService dialogs)
    {
        _service = service;
        _templateService = templateService;
        _hostCache = hostCache;
        _settings = settings;
        _dialogs = dialogs;
        FilteredUsers = CollectionViewSource.GetDefaultView(Users);
        FilteredUsers.Filter = FilterUser;
    }

    partial void OnSearchTextChanged(string value)
    {
        _searchDebounceCts?.Cancel();
        _searchDebounceCts?.Dispose();
        var cts = new CancellationTokenSource();
        _searchDebounceCts = cts;
        _ = DebounceFilterAsync(cts.Token);
    }

    private async Task DebounceFilterAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(200, cancellationToken);
            FilteredUsers.Refresh();
        }
        catch (OperationCanceledException)
        {
        }
    }
    partial void OnSelectedQuickFilterChanged(string value) => FilteredUsers.Refresh();

    private bool FilterUser(object item)
    {
        if (item is not AdUser user) return false;

        var inactiveDays = _settings.InactiveAccountDays;
        var passesQuickFilter = SelectedQuickFilter switch
        {
            "Zablokowani" => user.LockedOut,
            "Wyłączeni" => !user.Enabled,
            "Hasło wygasłe" => user.PasswordExpired,
            "Hasło bezterminowe" => user.PasswordNeverExpires,
            "Nieaktywni" => user.Enabled && (user.LastLogonParsed is not { } lastLogon ||
                 (DateTimeOffset.Now - lastLogon).TotalDays >= inactiveDays),
            _ => true
        };
        if (!passesQuickFilter) return false;
        if (string.IsNullOrWhiteSpace(SearchText)) return true;

        var term = SearchText.Trim();
        return user.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.SamAccountName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.UserPrincipalName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.EmailAddress.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.Department.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.Company.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.Office.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.OfficePhone.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.DistinguishedName.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    public async Task LoadIfNeededAsync()
    {
        await LoadTemplatesAsync();
        if (!_hasLoaded)
            await RefreshAsync();
    }

    private async Task LoadTemplatesAsync()
    {
        try
        {
            var templates = await _templateService.GetAllAsync();
            UserTemplates.ReplaceAll(templates);
        }
        catch { }
    }

    [RelayCommand]
    private void CompareUsers()
    {
        if (SelectedUser is null || CompareWithUser is null)
        {
            ComparisonText = "Wybierz dwa konta użytkowników do porównania.";
            return;
        }

        if (string.Equals(SelectedUser.SamAccountName, CompareWithUser.SamAccountName, StringComparison.OrdinalIgnoreCase))
        {
            ComparisonText = "Wybierz dwa różne konta użytkowników.";
            return;
        }

        var left = SelectedUser;
        var right = CompareWithUser;
        var leftGroups = new HashSet<string>(left.Groups, StringComparer.OrdinalIgnoreCase);
        var rightGroups = new HashSet<string>(right.Groups, StringComparer.OrdinalIgnoreCase);
        var onlyLeft = leftGroups.Except(rightGroups, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToArray();
        var onlyRight = rightGroups.Except(leftGroups, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToArray();
        var leftOu = left.ParentDistinguishedName;
        var rightOu = right.ParentDistinguishedName;
        var sameOu = string.Equals(leftOu, rightOu, StringComparison.OrdinalIgnoreCase);

        var lines = new List<string>
        {
            $"Porównanie: {left.SamAccountName}  ↔  {right.SamAccountName}",
            $"OU: {(sameOu ? "zgodna" : "RÓŻNA")}",
            $"  {left.SamAccountName}: {leftOu}",
            $"  {right.SamAccountName}: {rightOu}",
            $"Grupy wspólne: {leftGroups.Intersect(rightGroups, StringComparer.OrdinalIgnoreCase).Count()}",
            $"Grupy tylko {left.SamAccountName}: {onlyLeft.Length}"
        };
        lines.AddRange(onlyLeft.Select(x => $"  + {x}"));
        lines.Add($"Grupy tylko {right.SamAccountName}: {onlyRight.Length}");
        lines.AddRange(onlyRight.Select(x => $"  + {x}"));
        ComparisonText = string.Join(Environment.NewLine, lines);
        StatusText = $"Porównano konta {left.SamAccountName} i {right.SamAccountName}. Różnice grup: {onlyLeft.Length + onlyRight.Length}; OU {(sameOu ? "zgodna" : "różna")}.";
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;

        IsBusy = true;
        StatusText = "Pobieranie kont użytkowników i jednostek organizacyjnych…";
        try
        {
            await RefreshCoreAsync();
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się pobrać danych: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshCoreAsync(string? preferredSam = null)
    {
        var selectedSam = preferredSam ?? SelectedUser?.SamAccountName;
        var snapshot = await _service.GetUsersAsync();
        Users.ReplaceAll(snapshot.Users);
        OrganizationalUnits.ReplaceAll(snapshot.OrganizationalUnits);

        DomainName = snapshot.Domain;
        DomainController = snapshot.DomainController;
        UserCount = Users.Count;
        EnabledCount = Users.Count(x => x.Enabled);
        DisabledCount = UserCount - EnabledCount;
        LockedCount = Users.Count(x => x.LockedOut);

        FilteredUsers.Refresh();
        SelectedUser = string.IsNullOrWhiteSpace(selectedSam)
            ? Users.FirstOrDefault()
            : Users.FirstOrDefault(x => x.SamAccountName.Equals(selectedSam, StringComparison.OrdinalIgnoreCase))
                ?? Users.FirstOrDefault();
        CompareWithUser = Users.FirstOrDefault(x =>
            !string.Equals(x.SamAccountName, SelectedUser?.SamAccountName, StringComparison.OrdinalIgnoreCase));
        ComparisonText = "Wybierz drugie konto i kliknij „Porównaj konta”.";

        _hasLoaded = true;
        StatusText = $"Pobrano {UserCount} kont użytkowników i {OrganizationalUnits.Count} jednostek OU.";
    }


    [RelayCommand]
    private void UseSelectedAsTemplate()
    {
        if (SelectedUser is null) return;
        TemplateSamAccountName = SelectedUser.SamAccountName;
        TemplateGroupsSummary = string.Join(", ", SelectedUser.Groups);
        NewUserDepartment = SelectedUser.Department;
        NewUserTitle = SelectedUser.Title;
        NewUserEmail = string.Empty;
        StatusText = $"Wybrano konto wzorcowe {TemplateSamAccountName}. Nowe konto będzie tworzone jako wyłączone.";
    }

    [RelayCommand]
    private async Task CreateUserAsync()
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(NewUserName) || string.IsNullOrWhiteSpace(NewUserSam) ||
            SelectedOrganizationalUnit is null)
        {
            StatusText = "Podaj nazwę, login i docelową jednostkę OU.";
            return;
        }
        if (CopyTemplateGroups && string.IsNullOrWhiteSpace(TemplateSamAccountName))
        {
            StatusText = "Aby kopiować grupy, najpierw wybierz konto wzorcowe.";
            return;
        }
        if (!System.Text.RegularExpressions.Regex.IsMatch(NewUserSam.Trim(), @"^[a-zA-Z0-9._-]{1,20}$"))
        {
            StatusText = "Login musi mieć 1–20 znaków: litery, cyfry, kropka, podkreślenie lub łącznik.";
            return;
        }

        var groupsText = CopyTemplateGroups && !string.IsNullOrWhiteSpace(TemplateSamAccountName)
            ? "\nSkopiowane zostanie członkostwo w grupach konta wzorcowego: " +
              TemplateGroupsSummary
            : "\nCzłonkostwo w grupach nie będzie kopiowane.";
        if (!_dialogs.Confirm(
                $"Utworzyć konto {NewUserSam.Trim()} w OU {SelectedOrganizationalUnit.Name}?\n" +
                "Konto zostanie utworzone jako WYŁĄCZONE i bez hasła." + groupsText,
                "Potwierdzenie utworzenia konta",
                isWarning: true))
            return;

        IsBusy = true;
        LastErrorText = string.Empty;
        StatusText = "Tworzenie konta w Active Directory…";
        try
        {
            await _service.CreateUserAsync(NewUserName, NewUserSam, NewUserUpn,
                SelectedOrganizationalUnit.DistinguishedName, NewUserEmail, NewUserDepartment,
                NewUserTitle, TemplateSamAccountName, CopyTemplateGroups);
            var createdSam = NewUserSam.Trim();
            NewUserName = NewUserSam = NewUserUpn = NewUserEmail = NewUserDepartment = NewUserTitle = string.Empty;
            TemplateSamAccountName = string.Empty;
            TemplateGroupsSummary = string.Empty;
            CopyTemplateGroups = false;
            try
            {
                await RefreshAfterActionAsync(createdSam);
                StatusText = $"Utworzono konto {createdSam} jako wyłączone. Ustaw hasło i włącz konto po weryfikacji.";
            }
            catch (Exception refreshError)
            {
                StatusText = $"Konto {createdSam} utworzono, ale odświeżenie listy nie powiodło się: {refreshError.Message}";
            }
        }
        catch (Exception ex)
        {
            LastErrorText = $"Akcja: CreateUser\nKonto: {NewUserSam}\n\n{ex}";
            StatusText = "Nie udało się utworzyć konta. Szczegóły znajdują się w panelu błędu.";
        }
        finally { IsBusy = false; }
    }

    public async Task RunBulkActionAsync(string action, IEnumerable<AdUser> selectedUsers)
    {
        var targets = selectedUsers.DistinctBy(x => x.SamAccountName, StringComparer.OrdinalIgnoreCase).ToArray();
        if (IsBusy || targets.Length == 0) return;
        if (action is not ("Enable" or "Disable" or "Unlock"))
            throw new ArgumentOutOfRangeException(nameof(action));

        targets = action switch
        {
            "Enable" => targets.Where(x => !x.Enabled).ToArray(),
            "Disable" => targets.Where(x => x.Enabled).ToArray(),
            "Unlock" => targets.Where(x => x.LockedOut).ToArray(),
            _ => targets
        };
        if (targets.Length == 0)
        {
            StatusText = "W zaznaczeniu nie ma kont wymagających tej operacji.";
            return;
        }

        var label = action switch { "Enable" => "włączyć", "Disable" => "wyłączyć", _ => "odblokować" };
        if (!_dialogs.Confirm(
                $"Czy {label} {targets.Length} zaznaczonych kont?\n\n" +
                string.Join(", ", targets.Select(x => x.SamAccountName)) +
                "\n\nOperacja zostanie wykonana bezpośrednio w Active Directory.",
                "Potwierdzenie operacji zbiorczej",
                isWarning: true))
            return;

        IsBusy = true;
        LastErrorText = string.Empty;
        var successes = new List<string>();
        var failures = new List<string>();
        try
        {
            var current = 0;
            foreach (var user in targets)
            {
                current++;
                StatusText = $"Operacja zbiorcza {action}: {current}/{targets.Length} – {user.SamAccountName}";
                try
                {
                    await _service.ExecuteAsync(action, user.SamAccountName);
                    successes.Add(user.SamAccountName);
                }
                catch (Exception ex) { failures.Add($"{user.SamAccountName}: {ex.Message}"); }
            }

            try { await RefreshAfterActionAsync(SelectedUser?.SamAccountName ?? string.Empty); }
            catch (Exception ex) { failures.Add("Odświeżenie listy: " + ex.Message); }

            StatusText = $"Operacja zbiorcza zakończona. Sukces: {successes.Count}; błędy: {failures.Count}.";
            if (failures.Count > 0)
                LastErrorText = $"Akcja zbiorcza: {action}\nSukces: {string.Join(", ", successes)}\nBłędy:\n{string.Join(Environment.NewLine, failures)}";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task UnlockAsync()
    {
        if (SelectedUser is null || !SelectedUser.LockedOut || IsBusy) return;
        await RunActionAsync("Unlock", null, "Czy odblokować konto użytkownika");
    }

    [RelayCommand]
    private async Task EnableAsync()
    {
        if (SelectedUser is null || SelectedUser.Enabled || IsBusy) return;
        await RunActionAsync("Enable", null, "Czy włączyć konto użytkownika");
    }

    [RelayCommand]
    private async Task DisableAsync()
    {
        if (SelectedUser is null || !SelectedUser.Enabled || IsBusy) return;
        await RunActionAsync("Disable", null, "Czy wyłączyć konto użytkownika");
    }

    [RelayCommand]
    private async Task MoveAsync()
    {
        if (SelectedUser is null || SelectedOrganizationalUnit is null || IsBusy) return;
        if (SelectedUser.ParentDistinguishedName.Equals(SelectedOrganizationalUnit.DistinguishedName, StringComparison.OrdinalIgnoreCase))
        {
            StatusText = "Użytkownik znajduje się już w wybranej jednostce OU.";
            return;
        }

        await RunActionAsync("Move", SelectedOrganizationalUnit.DistinguishedName,
            $"Czy przenieść konto {SelectedUser.SamAccountName} do OU „{SelectedOrganizationalUnit.Name}”");
    }

    public async Task ResetPasswordAsync(SecureString password)
    {
        if (SelectedUser is null || IsBusy) return;
        if (password.Length < 1)
        {
            StatusText = "Wprowadź nowe hasło. Jego wymagania określa polityka haseł domeny.";
            return;
        }

        await RunActionAsync("ResetPassword", null,
            $"Czy zresetować hasło konta {SelectedUser.SamAccountName}", password);
    }

    [RelayCommand]
    private Task SavePropertiesAsync()
    {
        var user = SelectedUser;
        if (user is null)
            return Task.CompletedTask;

        // Przekazujemy wyłącznie pola faktycznie zmienione przez administratora.
        // Pusta wartość jest wysyłana tylko wtedy, gdy użytkownik świadomie wyczyścił pole.
        var changes = new Dictionary<string, string?>();
        AddIfChanged(changes, "DisplayName", user.AdDisplayName, EditDisplayName);
        AddIfChanged(changes, "EmailAddress", user.EmailAddress, EditEmail);
        AddIfChanged(changes, "Department", user.Department, EditDepartment);
        AddIfChanged(changes, "Title", user.Title, EditTitle);
        AddIfChanged(changes, "Description", user.Description, EditDescription);
        AddIfChanged(changes, "Office", user.Office, EditOffice);
        AddIfChanged(changes, "OfficePhone", user.OfficePhone, EditPhone);
        AddIfChanged(changes, "Company", user.Company, EditCompany);

        if (changes.Count == 0)
        {
            StatusText = "Nie wykryto zmian. Nie wykonano żadnej operacji w Active Directory.";
            return Task.CompletedTask;
        }

        return RunAdvancedActionAsync("SetProperties", changes,
            $"Zapisać {changes.Count} zmienionych pól danych użytkownika?");
    }

    private static void AddIfChanged(
        IDictionary<string, string?> changes,
        string key,
        string? original,
        string? edited)
    {
        if (!string.Equals(original ?? string.Empty, edited ?? string.Empty, StringComparison.Ordinal))
            changes[key] = edited ?? string.Empty;
    }


    public Task LogExportAsync(int count, string filePath, CancellationToken cancellationToken = default)
        => _service.LogUserExportAsync(count, filePath, cancellationToken);

    [RelayCommand]
    private async Task SearchGroupsAsync()
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(GroupSearchText))
        {
            StatusText = "Wprowadź fragment nazwy grupy lub loginu grupy.";
            return;
        }
        IsBusy = true;
        try
        {
            var groups = await _service.SearchGroupsAsync(GroupSearchText);
            GroupName = string.Empty;
            SelectedGroup = null;
            GroupSearchResults.ReplaceAll(groups);
            SelectedGroup = GroupSearchResults.FirstOrDefault();
            StatusText = $"Znaleziono {GroupSearchResults.Count} grup. Wybierz grupę, aby użyć jej DN w operacji.";
        }
        catch (Exception ex)
        {
            LastErrorText = $"Wyszukiwanie grup: {GroupSearchText}{Environment.NewLine}{ex}";
            StatusText = "Nie udało się wyszukać grup. Szczegóły znajdują się w panelu błędu.";
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private Task AddToGroupAsync() => RunGroupActionAsync("AddToGroup", "Dodać użytkownika do wskazanej grupy?");
    [RelayCommand]
    private Task RemoveFromGroupAsync() => RunGroupActionAsync("RemoveFromGroup", "Usunąć użytkownika ze wskazanej grupy?");

    private Task RunGroupActionAsync(string action, string confirmation)
    {
        if (string.IsNullOrWhiteSpace(GroupName)) { StatusText = "Wprowadź nazwę (lub DN) grupy AD."; return Task.CompletedTask; }
        return RunAdvancedActionAsync(action, new Dictionary<string, string?> { ["Group"] = GroupName.Trim() }, confirmation);
    }

    [RelayCommand]
    private Task SetExpirationAsync()
    {
        if (!DateOnly.TryParseExact(ExpirationDateText, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
        { StatusText = "Podaj datę wygaśnięcia w formacie RRRR-MM-DD."; return Task.CompletedTask; }
        return RunAdvancedActionAsync("SetExpiration", new Dictionary<string, string?> { ["Date"] = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }, "Ustawić datę wygaśnięcia konta?");
    }

    [RelayCommand] private Task ClearExpirationAsync() => RunAdvancedActionAsync("ClearExpiration", new Dictionary<string, string?>(), "Usunąć datę wygaśnięcia konta?");
    [RelayCommand] private Task SetPasswordNeverExpiresAsync() => RunAdvancedActionAsync("PasswordNeverExpires", new Dictionary<string, string?>(), "Ustawić hasło bezterminowe?");
    [RelayCommand] private Task SetPasswordExpiresAsync() => RunAdvancedActionAsync("PasswordExpires", new Dictionary<string, string?>(), "Przywrócić wygasanie hasła zgodnie z polityką domeny?");
    [RelayCommand] private Task RequirePasswordChangeAsync() => RunAdvancedActionAsync("RequirePasswordChange", new Dictionary<string, string?>(), "Wymusić zmianę hasła przy następnym logowaniu?");

    private async Task RunAdvancedActionAsync(string action, IReadOnlyDictionary<string, string?> payload, string confirmation)
    {
        var user = SelectedUser;
        if (user is null || IsBusy) return;
        if (!_dialogs.Confirm(
                confirmation + "\n\nKonto: " + user.SamAccountName + "\nOperacja zostanie wykonana bezpośrednio w Active Directory.",
                "Potwierdzenie operacji",
                isWarning: true))
            return;
        IsBusy = true; StatusText = "Wykonywanie operacji w Active Directory…";
        LastErrorText = string.Empty;
        try
        {
            await _service.ExecuteAdvancedAsync(action, user.SamAccountName, payload);
            await RefreshAfterActionAsync(user.SamAccountName);
        }
        catch (Exception ex)
        {
            LastErrorText = $"Akcja: {action}{Environment.NewLine}Konto: {user.SamAccountName}{Environment.NewLine}{Environment.NewLine}{ex}";
            StatusText = "Operacja nie powiodła się. Szczegóły znajdują się w panelu błędu poniżej.";
        }
        finally { IsBusy = false; }
    }

    private async Task RunActionAsync(
        string action,
        string? targetOu,
        string confirmation,
        SecureString? password = null)
    {
        var user = SelectedUser;
        if (user is null) return;

        if (!_dialogs.Confirm(
                confirmation + "?\n\nOperacja zostanie wykonana bezpośrednio w Active Directory.",
                "Potwierdzenie operacji",
                isWarning: true))
            return;

        IsBusy = true;
        LastErrorText = string.Empty;
        StatusText = "Wykonywanie operacji w Active Directory…";

        try
        {
            await _service.ExecuteAsync(action, user.SamAccountName, targetOu, password);
        }
        catch (Exception ex)
        {
            LastErrorText = $"Akcja: {action}{Environment.NewLine}Konto: {user.SamAccountName}{Environment.NewLine}{Environment.NewLine}{ex}";
            StatusText = "Operacja nie powiodła się. Szczegóły znajdują się w panelu błędu poniżej.";
            IsBusy = false;
            return;
        }

        StatusText = $"Operacja wykonana dla {user.SamAccountName}. Odświeżanie danych…";
        try
        {
            await RefreshAfterActionAsync(user.SamAccountName);
        }
        catch (Exception ex)
        {
            StatusText = $"Operacja została wykonana, ale nie udało się odświeżyć listy: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshAfterActionAsync(string samAccountName)
    {
        await RefreshCoreAsync(samAccountName);
        StatusText = $"Operacja wykonana. Odświeżono dane konta {samAccountName}.";
    }

    [RelayCommand]
    private async Task SaveTemplateFromSelectedAsync()
    {
        if (SelectedUser is null)
        {
            StatusText = "Wybierz użytkownika, którego profil ma posłużyć jako szablon.";
            return;
        }
        if (string.IsNullOrWhiteSpace(NewTemplateName))
        {
            StatusText = "Podaj nazwę nowego szablonu onboardingu.";
            return;
        }

        try
        {
            var tpl = new UserTemplate
            {
                Name = NewTemplateName.Trim(),
                Department = SelectedUser.Department,
                Title = SelectedUser.Title,
                Office = SelectedUser.Office,
                Company = SelectedUser.Company,
                TargetOu = SelectedUser.ParentDistinguishedName.StartsWith("OU=", StringComparison.OrdinalIgnoreCase)
                    ? SelectedUser.ParentDistinguishedName
                    : SelectedUser.OrganizationalUnit,
                GroupsCsv = string.Join(";", SelectedUser.Groups),
                Description = $"Szablon utworzony z konta {SelectedUser.SamAccountName}"
            };
            await _templateService.SaveAsync(tpl);
            await LoadTemplatesAsync();
            SelectedUserTemplate = UserTemplates.FirstOrDefault(x => x.Name.Equals(tpl.Name, StringComparison.OrdinalIgnoreCase));
            NewTemplateName = string.Empty;
            StatusText = $"Zapisano szablon onboardingu: {tpl.Name}.";
        }
        catch (Exception ex)
        {
            StatusText = $"Nie udało się zapisać szablonu: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ApplySelectedTemplate()
    {
        if (SelectedUserTemplate is null)
        {
            StatusText = "Wybierz szablon z listy.";
            return;
        }

        NewUserDepartment = SelectedUserTemplate.Department;
        NewUserTitle = SelectedUserTemplate.Title;
        TemplateGroupsSummary = SelectedUserTemplate.GroupsCsv.Replace(";", ", ");
        if (!string.IsNullOrWhiteSpace(SelectedUserTemplate.TargetOu))
        {
            SelectedOrganizationalUnit = OrganizationalUnits.FirstOrDefault(
                x => x.DistinguishedName.Equals(SelectedUserTemplate.TargetOu, StringComparison.OrdinalIgnoreCase))
                ?? OrganizationalUnits.FirstOrDefault(
                    x => InputValidation.ExtractOuPathDisplay(x.DistinguishedName).Equals(SelectedUserTemplate.TargetOu, StringComparison.OrdinalIgnoreCase));
        }
        StatusText = $"Zastosowano szablon „{SelectedUserTemplate.Name}” w formularzu tworzenia użytkownika.";
    }

    [RelayCommand]
    private async Task DeleteTemplateAsync()
    {
        if (SelectedUserTemplate is null) return;
        var name = SelectedUserTemplate.Name;
        await _templateService.DeleteAsync(SelectedUserTemplate.Id);
        await LoadTemplatesAsync();
        StatusText = $"Usunięto szablon „{name}”.";
    }

    [RelayCommand]
    private async Task FindUserSessionsAsync()
    {
        if (SelectedUser is null) return;
        try
        {
            var hosts = await _hostCache.FindHostsByUserAsync(SelectedUser.SamAccountName);
            ActiveSessionLocationsText = hosts.Count == 0
                ? $"Nie znaleziono ostatnio aktywnej sesji dla {SelectedUser.SamAccountName} w pamięci podręcznej (zeskanuj stacje/serwery, aby odświeżyć)."
                : $"Ostatnio widziany na: {string.Join("; ", hosts)}";
            StatusText = ActiveSessionLocationsText;
        }
        catch (Exception ex)
        {
            StatusText = $"Błąd wyszukiwania sesji użytkownika: {ex.Message}";
        }
    }

    public async Task OffboardSelectedUserAsync(AdUserOffboardingRequest request)
    {
        if (IsBusy) return;
        IsBusy = true;
        LastErrorText = string.Empty;
        StatusText = $"Wykonywanie offboardingu konta {request.SamAccountName}…";
        try
        {
            var result = await _service.OffboardUserAsync(request);
            await RefreshAfterActionAsync(request.SamAccountName);
            StatusText = result.Message;
        }
        catch (Exception ex)
        {
            LastErrorText = $"Offboarding konta {request.SamAccountName}{Environment.NewLine}{ex}";
            StatusText = "Offboarding nie powiodł się. Szczegóły znajdują się w panelu błędu.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public Task<IReadOnlyList<AdGroup>> SearchGroupsDirectAsync(string searchText, CancellationToken cancellationToken = default)
        => _service.SearchGroupsAsync(searchText, cancellationToken);

    public Task<AdGroupMembersResult> GetGroupMembersDirectAsync(string groupIdentity, bool recursive, CancellationToken cancellationToken = default)
        => _service.GetGroupMembersAsync(groupIdentity, recursive, cancellationToken);

    public Task<string> RemoveDirectGroupMembersAsync(string groupDistinguishedName, IReadOnlyCollection<string> memberDistinguishedNames, CancellationToken cancellationToken = default)
        => _service.RemoveDirectGroupMembersAsync(groupDistinguishedName, memberDistinguishedNames, cancellationToken);

    public async Task<(int Created, int Failed, string Summary)> ImportCsvUsersAsync(
        IReadOnlyList<CsvUserImportRow> rows,
        string targetOu,
        string? templateSam,
        bool copyGroups)
    {
        var ok = 0;
        var fail = 0;
        var errors = new List<string>();
        IsBusy = true;
        try
        {
            foreach (var row in rows.Where(r => r.CanImport))
            {
                try
                {
                    await _service.CreateUserAsync(
                        row.Name,
                        row.SamAccountName,
                        row.UserPrincipalName,
                        targetOu,
                        row.EmailAddress,
                        row.Department,
                        row.Title,
                        templateSam,
                        copyGroups);
                    ok++;
                }
                catch (Exception ex)
                {
                    fail++;
                    errors.Add($"{row.SamAccountName}: {ex.Message}");
                }
            }

            await RefreshCoreAsync();
            var summary = $"Import CSV zakończony: utworzono {ok}, błędy {fail}." +
                          (errors.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, errors.Take(10)) : string.Empty);
            StatusText = $"Import CSV: utworzono {ok} kont, błędy: {fail}.";
            return (ok, fail, summary);
        }
        finally
        {
            IsBusy = false;
        }
    }

}
