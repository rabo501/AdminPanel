using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Security;
using System.Windows;
using System.Windows.Data;
using AdminPanel.Models;
using AdminPanel.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AdminPanel.ViewModels;

public partial class AdUsersViewModel : ObservableObject
{
    private readonly ActiveDirectoryUserService _service;
    private bool _hasLoaded;

    public ObservableCollection<AdUser> Users { get; } = [];
    public ObservableCollection<AdOrganizationalUnit> OrganizationalUnits { get; } = [];
    public ICollectionView FilteredUsers { get; }

    [ObservableProperty] private AdUser? selectedUser;
    [ObservableProperty] private AdOrganizationalUnit? selectedOrganizationalUnit;
    [ObservableProperty] private string domainName = "Niepołączono";
    [ObservableProperty] private string domainController = string.Empty;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusText = "Wybierz „Odśwież”, aby pobrać konta użytkowników z Active Directory.";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private int userCount;
    [ObservableProperty] private int enabledCount;
    [ObservableProperty] private int disabledCount;
    [ObservableProperty] private int lockedCount;

    public AdUsersViewModel(ActiveDirectoryUserService service)
    {
        _service = service;
        FilteredUsers = CollectionViewSource.GetDefaultView(Users);
        FilteredUsers.Filter = FilterUser;
    }

    partial void OnSearchTextChanged(string value) => FilteredUsers.Refresh();

    private bool FilterUser(object item)
    {
        if (item is not AdUser user) return false;
        if (string.IsNullOrWhiteSpace(SearchText)) return true;

        var term = SearchText.Trim();
        return user.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.SamAccountName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.UserPrincipalName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.EmailAddress.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.Department.Contains(term, StringComparison.OrdinalIgnoreCase)
            || user.DistinguishedName.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    public async Task LoadIfNeededAsync()
    {
        if (!_hasLoaded)
            await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;

        IsBusy = true;
        StatusText = "Pobieranie kont użytkowników i jednostek organizacyjnych…";
        var selectedSam = SelectedUser?.SamAccountName;

        try
        {
            var snapshot = await _service.GetUsersAsync();
            Users.Clear();
            foreach (var user in snapshot.Users) Users.Add(user);

            OrganizationalUnits.Clear();
            foreach (var ou in snapshot.OrganizationalUnits) OrganizationalUnits.Add(ou);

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

            _hasLoaded = true;
            StatusText = $"Pobrano {UserCount} kont użytkowników i {OrganizationalUnits.Count} jednostek OU.";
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
        if (SelectedUser.DistinguishedName.EndsWith(SelectedOrganizationalUnit.DistinguishedName, StringComparison.OrdinalIgnoreCase))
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

    private async Task RunActionAsync(
        string action,
        string? targetOu,
        string confirmation,
        SecureString? password = null)
    {
        var user = SelectedUser;
        if (user is null) return;

        var answer = MessageBox.Show(
            confirmation + "?\n\nOperacja zostanie wykonana bezpośrednio w Active Directory.",
            "Potwierdzenie operacji",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes) return;

        IsBusy = true;
        StatusText = "Wykonywanie operacji w Active Directory…";

        try
        {
            await _service.ExecuteAsync(action, user.SamAccountName, targetOu, password);
        }
        catch (Exception ex)
        {
            StatusText = $"Operacja nie powiodła się: {ex.Message}";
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
        var snapshot = await _service.GetUsersAsync();
        Users.Clear();
        foreach (var user in snapshot.Users) Users.Add(user);

        OrganizationalUnits.Clear();
        foreach (var ou in snapshot.OrganizationalUnits) OrganizationalUnits.Add(ou);

        UserCount = Users.Count;
        EnabledCount = Users.Count(x => x.Enabled);
        DisabledCount = UserCount - EnabledCount;
        LockedCount = Users.Count(x => x.LockedOut);
        FilteredUsers.Refresh();
        SelectedUser = Users.FirstOrDefault(x =>
            x.SamAccountName.Equals(samAccountName, StringComparison.OrdinalIgnoreCase));
        StatusText = $"Operacja wykonana. Odświeżono dane konta {samAccountName}.";
    }
}
