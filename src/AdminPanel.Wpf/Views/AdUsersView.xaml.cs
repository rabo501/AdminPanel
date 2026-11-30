using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using AdminPanel.ViewModels;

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
            MessageBox.Show(this, "Nie ma szczegółów błędu do skopiowania.",
                "Zarządzanie użytkownikami", MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
            return;
        }
        try
        {
            Clipboard.SetText(viewModel.LastErrorText);
            MessageBox.Show(this, "Szczegóły błędu skopiowano do schowka.",
                "Zarządzanie użytkownikami", MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Nie udało się skopiować błędu: " + ex.Message,
                "Zarządzanie użytkownikami", MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK);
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
            return string.Equals(
                Marshal.PtrToStringUni(firstPointer),
                Marshal.PtrToStringUni(secondPointer),
                StringComparison.Ordinal);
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
