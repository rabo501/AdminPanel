using System.Windows.Controls;
using AdminPanel.ViewModels;

namespace AdminPanel.Views;

public partial class AdUsersView : UserControl
{
    public AdUsersView()
    {
        InitializeComponent();
    }

    private async void ResetPassword_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is not AdUsersViewModel viewModel)
            return;

        var securePassword = NewPasswordBox.SecurePassword;
        try
        {
            await viewModel.ResetPasswordAsync(securePassword);
        }
        finally
        {
            securePassword.Dispose();
            NewPasswordBox.Clear();
        }
    }
}
