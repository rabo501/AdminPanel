using System.Windows;
using AdminPanel.Models;

namespace AdminPanel.Views;

public partial class OffboardingDialog : Window
{
    private readonly string _samAccountName;

    public OffboardingDialog(AdUser user, IEnumerable<AdOrganizationalUnit> organizationalUnits, string defaultDisabledOu)
    {
        InitializeComponent();
        _samAccountName = user.SamAccountName;
        UserHeaderText.Text = $"{user.Name} ({user.SamAccountName}) • Obecne OU: {user.OrganizationalUnit}";

        foreach (var ou in organizationalUnits)
            TargetOuCombo.Items.Add(ou.DistinguishedName);

        TargetOuCombo.Text = string.IsNullOrWhiteSpace(defaultDisabledOu) ? string.Empty : defaultDisabledOu;
        NoteBox.Text = $"Offboarding {DateTime.Now:yyyy-MM-dd} ({Environment.UserName})";
    }

    public AdUserOffboardingRequest BuildRequest() => new()
    {
        SamAccountName = _samAccountName,
        DisableAccount = DisableAccountCheck.IsChecked == true,
        ScramblePassword = ScramblePasswordCheck.IsChecked == true,
        RemoveFromAllGroups = RemoveGroupsCheck.IsChecked == true,
        HideFromAddressList = HideGalCheck.IsChecked == true,
        TargetOu = TargetOuCombo.Text.Trim(),
        DescriptionNote = NoteBox.Text.Trim()
    };

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            this,
            $"Czy na pewno przeprowadzić offboarding konta {_samAccountName}?",
            "Potwierdzenie offboardingu",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes)
            return;

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
