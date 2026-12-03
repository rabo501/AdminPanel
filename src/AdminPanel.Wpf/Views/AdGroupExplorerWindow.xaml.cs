using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AdminPanel.Models;
using AdminPanel.Services;
using AdminPanel.ViewModels;
using Microsoft.Win32;

namespace AdminPanel.Views;

public partial class AdGroupExplorerWindow : Window
{
    private readonly AdUsersViewModel _viewModel;
    private AdGroupMembersResult? _currentResult;

    public AdGroupExplorerWindow(AdUsersViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
    }

    private async void QuickGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string groupName)
            await LoadMembersByIdentityAsync(groupName);
    }

    private async void SearchGroup_Click(object sender, RoutedEventArgs e)
    {
        var term = GroupSearchBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(term))
        {
            StatusText.Text = "Wpisz fragment nazwy grupy.";
            return;
        }

        try
        {
            StatusText.Text = $"Wyszukiwanie grup pasujących do „{term}”…";
            var groups = await _viewModel.SearchGroupsDirectAsync(term);
            GroupsGrid.ItemsSource = groups;
            StatusText.Text = $"Znaleziono {groups.Count} grup. Wybierz grupę i kliknij „Wczytaj członków wybranej”.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Błąd wyszukiwania grup: {ex.Message}";
        }
    }

    private async void LoadMembers_Click(object sender, RoutedEventArgs e)
    {
        if (GroupsGrid.SelectedItem is not AdGroup group)
        {
            StatusText.Text = "Zaznacz grupę na lewej liście.";
            return;
        }
        await LoadMembersByIdentityAsync(group.DistinguishedName);
    }

    private async void GroupsGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GroupsGrid.SelectedItem is AdGroup group)
            await LoadMembersByIdentityAsync(group.DistinguishedName);
    }

    private async Task LoadMembersByIdentityAsync(string identity)
    {
        try
        {
            var recursive = RecursiveCheck.IsChecked == true;
            StatusText.Text = $"Odczytywanie członków grupy {identity}…";
            _currentResult = await _viewModel.GetGroupMembersDirectAsync(identity, recursive);
            MembersGrid.SelectedItems.Clear();
            ApplyMemberFilter();
            StatusText.Text = $"Grupa {_currentResult.GroupName}: {_currentResult.Members.Count} członków ({(recursive ? "z zagnieżdżonymi" : "bezpośrednio")}).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Nie udało się odczytać członków grupy {identity}: {ex.Message}";
        }
    }

    private void MemberFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized)
            ApplyMemberFilter();
    }

    private void ApplyMemberFilter()
    {
        if (_currentResult is null)
        {
            MembersGrid.ItemsSource = null;
            MemberSelectionText.Text = "Zaznaczono: 0";
            return;
        }

        var filter = (MemberFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "All";
        var cutoff = DateTime.Now.AddDays(-90);
        var filtered = _currentResult.Members.Where(member => filter switch
        {
            "Disabled" => member.ObjectClass.Equals("user", StringComparison.OrdinalIgnoreCase) && member.StatusLabel.Equals("Wyłączone", StringComparison.OrdinalIgnoreCase),
            "Locked" => member.ObjectClass.Equals("user", StringComparison.OrdinalIgnoreCase) && member.LockedOut,
            "Inactive" => member.ObjectClass.Equals("user", StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(member.LastLogonDate) ||
                 (DateTime.TryParse(member.LastLogonDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var lastLogon) && lastLogon < cutoff)),
            "Enabled" => member.ObjectClass.Equals("user", StringComparison.OrdinalIgnoreCase) && member.Enabled,
            "Other" => !member.ObjectClass.Equals("user", StringComparison.OrdinalIgnoreCase),
            _ => true
        }).ToList();

        MembersGrid.ItemsSource = filtered;
        MemberSelectionText.Text = $"Wyświetlono: {filtered.Count} / {_currentResult.Members.Count}";
    }

    private void MembersGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        MemberSelectionText.Text = $"Zaznaczono: {MembersGrid.SelectedItems.Count}";
    }

    private async void RemoveSelectedMembers_Click(object sender, RoutedEventArgs e)
    {
        if (_currentResult is null)
        {
            StatusText.Text = "Najpierw wczytaj członków wybranej grupy.";
            return;
        }

        if (RecursiveCheck.IsChecked == true)
        {
            MessageBox.Show(this,
                "Usuwanie jest dostępne wyłącznie dla bezpośrednich członków grupy. Wyłącz opcję „Rozwiń zagnieżdżone (Recursive)” i ponownie wczytaj członków grupy.",
                "Członkowie zagnieżdżeni", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var selected = MembersGrid.SelectedItems.Cast<AdGroupMember>()
            .Where(x => x.ObjectClass.Equals("user", StringComparison.OrdinalIgnoreCase))
            .DistinctBy(x => x.DistinguishedName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (selected.Length == 0)
        {
            MessageBox.Show(this, "Zaznacz co najmniej jedno konto użytkownika. Możesz użyć Ctrl lub Shift, aby zaznaczyć wiele wierszy.",
                "Brak zaznaczonych kont", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (selected.Length > 200)
        {
            MessageBox.Show(this, "Jednorazowo można usunąć maksymalnie 200 kont.",
                "Przekroczono limit", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var preview = string.Join(Environment.NewLine, selected.Take(15).Select(x => $"• {x.Name} ({x.SamAccountName})"));
        if (selected.Length > 15)
            preview += $"{Environment.NewLine}… oraz {selected.Length - 15} kolejnych kont.";

        var answer = MessageBox.Show(this,
            $"Czy na pewno usunąć zaznaczone konta z grupy „{_currentResult.GroupName}”?\n\n" +
            $"Liczba kont: {selected.Length}\n{preview}\n\n" +
            "Konta użytkowników nie zostaną usunięte z Active Directory. Zostanie usunięte wyłącznie członkostwo w tej grupie.",
            "Potwierdzenie usunięcia członków grupy",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            StatusText.Text = $"Usuwanie {selected.Length} członków z grupy {_currentResult.GroupName}…";
            var message = await _viewModel.RemoveDirectGroupMembersAsync(
                _currentResult.DistinguishedName,
                selected.Select(x => x.DistinguishedName).ToArray());

            StatusText.Text = message;
            await LoadMembersByIdentityAsync(_currentResult.DistinguishedName);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Nie udało się usunąć członków grupy: {ex.Message}";
        }
    }

    private async void ExportMembers_Click(object sender, RoutedEventArgs e)
    {
        if (_currentResult is null || _currentResult.Members.Count == 0)
        {
            MessageBox.Show(this, "Brak wczytanych członków grupy do wyeksportowania.", "Eksport grupy AD",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var safeName = string.Join("_", _currentResult.GroupName.Split(Path.GetInvalidFileNameChars()));
        var dialog = new SaveFileDialog
        {
            Title = "Eksportuj skład grupy AD",
            Filter = "Plik CSV (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            FileName = $"Grupa_{safeName}_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };

        if (dialog.ShowDialog(this) != true)
            return;

        static string Csv(string? v) => InputValidation.CsvEscape(v);
        var sb = new StringBuilder();
        sb.AppendLine("Grupa,Nazwa,Login,Typ,Stan,Email,DistinguishedName");
        foreach (var m in _currentResult.Members)
        {
            sb.AppendLine(string.Join(",",
                Csv(_currentResult.GroupName),
                Csv(m.Name),
                Csv(m.SamAccountName),
                Csv(m.ObjectClass),
                Csv(m.StatusLabel),
                Csv(m.EmailAddress),
                Csv(m.DistinguishedName)));
        }

        await File.WriteAllTextAsync(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
        StatusText.Text = $"Wyeksportowano {_currentResult.Members.Count} członków grupy {_currentResult.GroupName} do {dialog.FileName}.";
    }
}
