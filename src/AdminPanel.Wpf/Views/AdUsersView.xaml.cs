using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using AdminPanel.Models;
using AdminPanel.Services;
using AdminPanel.ViewModels;
using Microsoft.Win32;

namespace AdminPanel.Views;

public partial class AdUsersView : UserControl
{
    public AdUsersView()
    {
        InitializeComponent();
    }

    private void CopyError_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not AdUsersViewModel viewModel ||
            string.IsNullOrWhiteSpace(viewModel.LastErrorText))
        {
            MessageBox.Show("Nie ma szczegółów błędu do skopiowania.",
                "Zarządzanie użytkownikami", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            Clipboard.SetText(viewModel.LastErrorText);
            MessageBox.Show("Szczegóły błędu skopiowano do schowka.",
                "Zarządzanie użytkownikami", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Nie udało się skopiować błędu: " + ex.Message,
                "Zarządzanie użytkownikami", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenGroupExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not AdUsersViewModel viewModel)
            return;
        var win = new AdGroupExplorerWindow(viewModel) { Owner = Window.GetWindow(this) };
        win.Show();
    }

    private void OpenCsvImport_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not AdUsersViewModel viewModel)
            return;
        var dlg = new CsvUserImportDialog(viewModel) { Owner = Window.GetWindow(this) };
        dlg.ShowDialog();
    }

    private async void OpenOffboarding_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not AdUsersViewModel viewModel || viewModel.SelectedUser is null)
        {
            MessageBox.Show("Wybierz konto użytkownika z listy przed uruchomieniem offboardingu.",
                "Offboarding AD", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new OffboardingDialog(
            viewModel.SelectedUser,
            viewModel.OrganizationalUnits,
            viewModel.DefaultDisabledUsersOu)
        {
            Owner = Window.GetWindow(this)
        };

        if (dialog.ShowDialog() == true)
            await viewModel.OffboardSelectedUserAsync(dialog.BuildRequest());
    }

    private async void BulkEnable_Click(object sender, RoutedEventArgs e) => await RunBulkActionAsync("Enable");
    private async void BulkDisable_Click(object sender, RoutedEventArgs e) => await RunBulkActionAsync("Disable");
    private async void BulkUnlock_Click(object sender, RoutedEventArgs e) => await RunBulkActionAsync("Unlock");

    private async Task RunBulkActionAsync(string action)
    {
        if (DataContext is not AdUsersViewModel viewModel)
            return;
        var selected = UsersGrid.SelectedItems.Cast<AdUser>().ToArray();
        await viewModel.RunBulkActionAsync(action, selected);
        UsersGrid.SelectedItems.Clear();
    }

    private async void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not AdUsersViewModel viewModel)
            return;

        var rows = viewModel.FilteredUsers.Cast<AdUser>().ToArray();
        if (rows.Length == 0)
        {
            MessageBox.Show("Brak użytkowników do wyeksportowania.", "Eksport użytkowników AD",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Zapisz raport użytkowników Active Directory",
            Filter = "Plik CSV (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            FileName = $"Raport_uzytkownikow_AD_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };

        if (dialog.ShowDialog() != true)
            return;

        static string Csv(string? value) => InputValidation.CsvEscape(value);
        var reportDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        var builder = new StringBuilder();
        builder.AppendLine(string.Join(",", new[]
        {
            "Data raportu", "Domena", "Nazwa", "Login", "UPN", "E-mail", "Dział", "Stanowisko",
            "Opis", "Biuro", "Telefon", "Firma", "Ulica", "Miasto", "Województwo", "Kod pocztowy", "Kraj", "OU", "Stan konta", "Zablokowane",
            "Hasło wygasło", "Hasło nigdy nie wygasa", "Ostatnie logowanie",
            "Ostatnie ustawienie hasła", "Wygaśnięcie konta", "Utworzono", "Grupy"
        }.Select(Csv)));

        foreach (var user in rows)
        {
            builder.AppendLine(string.Join(",", new[]
            {
                reportDate, viewModel.DomainName, user.Name, user.SamAccountName, user.UserPrincipalName,
                user.EmailAddress, user.Department, user.Title, user.Description, user.Office, user.OfficePhone,
                user.Company, user.StreetAddress, user.City, user.State, user.PostalCode, user.Country,
                user.OrganizationalUnit, user.AccountStatus, user.LockedOut.ToString(),
                user.PasswordExpired.ToString(), user.PasswordNeverExpires.ToString(), user.LastLogonDateDisplay,
                user.PasswordLastSetDisplay, user.AccountExpirationDateDisplay, user.WhenCreatedDisplay,
                string.Join("; ", user.Groups)
            }.Select(Csv)));
        }

        try
        {
            await File.WriteAllTextAsync(dialog.FileName, builder.ToString(), new UTF8Encoding(true));
        }
        catch (Exception ex)
        {
            MessageBox.Show("Nie udało się zapisać raportu: " + ex.Message,
                "Błąd eksportu", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        try
        {
            await viewModel.LogExportAsync(rows.Length, dialog.FileName);
            MessageBox.Show($"Zapisano raport {rows.Length} użytkowników.\n\n{dialog.FileName}",
                "Eksport zakończony", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Raport został zapisany, ale nie udało się zapisać wpisu audytu: {ex.Message}\n\n{dialog.FileName}",
                "Raport zapisany – błąd audytu", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void ResetPassword_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not AdUsersViewModel viewModel)
            return;

        var securePassword = NewPasswordBox.SecurePassword;
        var secureConfirmation = NewPasswordConfirmationBox.SecurePassword;
        try
        {
            if (!SecureStringsEqual(securePassword, secureConfirmation))
            {
                MessageBox.Show(
                    "Wprowadzone hasła nie są identyczne.",
                    "Reset hasła",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            await viewModel.ResetPasswordAsync(securePassword);
        }
        finally
        {
            securePassword.Dispose();
            secureConfirmation.Dispose();
            NewPasswordBox.Clear();
            NewPasswordConfirmationBox.Clear();
        }
    }

    private static bool SecureStringsEqual(SecureString first, SecureString second)
    {
        if (first.Length != second.Length)
            return false;

        var firstPointer = IntPtr.Zero;
        var secondPointer = IntPtr.Zero;
        try
        {
            firstPointer = Marshal.SecureStringToGlobalAllocUnicode(first);
            secondPointer = Marshal.SecureStringToGlobalAllocUnicode(second);
            var diff = 0;
            for (var i = 0; i < first.Length; i++)
            {
                var c1 = Marshal.ReadInt16(firstPointer, i * 2);
                var c2 = Marshal.ReadInt16(secondPointer, i * 2);
                diff |= c1 ^ c2;
            }
            return diff == 0;
        }
        finally
        {
            if (firstPointer != IntPtr.Zero)
                Marshal.ZeroFreeGlobalAllocUnicode(firstPointer);
            if (secondPointer != IntPtr.Zero)
                Marshal.ZeroFreeGlobalAllocUnicode(secondPointer);
        }
    }
}
