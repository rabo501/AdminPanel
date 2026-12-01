using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AdminPanel.Models;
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
            MembersGrid.ItemsSource = _currentResult.Members;
            StatusText.Text = $"Grupa {_currentResult.GroupName}: {_currentResult.Members.Count} członków ({(recursive ? "z zagnieżdżonymi" : "bezpośrednio")}).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Nie udało się odczytać członków grupy {identity}: {ex.Message}";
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

        static string Csv(string? v) => "\"" + (v ?? string.Empty).Replace("\"", "\"\"") + "\"";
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
