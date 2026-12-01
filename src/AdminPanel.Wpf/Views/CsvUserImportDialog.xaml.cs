using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using AdminPanel.Models;
using AdminPanel.ViewModels;
using Microsoft.Win32;

namespace AdminPanel.Views;

public partial class CsvUserImportDialog : Window
{
    private readonly AdUsersViewModel _viewModel;
    private readonly List<CsvUserImportRow> _rows = [];

    public CsvUserImportDialog(AdUsersViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        TargetOuCombo.ItemsSource = _viewModel.OrganizationalUnits;
        TargetOuCombo.SelectedItem = _viewModel.SelectedOrganizationalUnit ?? _viewModel.OrganizationalUnits.FirstOrDefault();
        TemplateSamBox.Text = _viewModel.TemplateSamAccountName;
        CopyGroupsCheck.IsChecked = _viewModel.CopyTemplateGroups;
    }

    private async void SaveSample_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Zapisz przykładowy szablon CSV",
            Filter = "Plik CSV (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            FileName = "Szablon_importu_AD.csv"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        var sample = "Name;SamAccountName;UserPrincipalName;EmailAddress;Department;Title\r\n" +
                     "Jan Kowalski;j.kowalski;j.kowalski@domena.local;j.kowalski@domena.pl;IT;Administrator\r\n" +
                     "Anna Nowak;a.nowak;a.nowak@domena.local;a.nowak@domena.pl;Finanse;Specjalista\r\n";
        await File.WriteAllTextAsync(dialog.FileName, sample, new UTF8Encoding(true));
        StatusText.Text = $"Zapisano przykładowy plik CSV: {dialog.FileName}";
    }

    private async void LoadCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Wybierz plik CSV z użytkownikami",
            Filter = "Pliki CSV (*.csv)|*.csv|Wszystkie pliki (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
            return;

        var lines = await File.ReadAllLinesAsync(dialog.FileName, Encoding.UTF8);
        if (lines.Length < 2)
        {
            StatusText.Text = "Plik CSV jest pusty lub zawiera tylko nagłówek.";
            return;
        }

        var separator = lines[0].Contains(';') ? ';' : ',';
        var headers = SplitCsvLine(lines[0], separator).Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Idx(params string[] names) => headers.FindIndex(h => names.Contains(h));

        var iName = Idx("name", "nazwa", "imie i nazwisko");
        var iSam = Idx("samaccountname", "sam", "login");
        var iUpn = Idx("userprincipalname", "upn");
        var iMail = Idx("emailaddress", "email", "mail", "e-mail");
        var iDept = Idx("department", "dzial", "dział");
        var iTitle = Idx("title", "stanowisko");

        if (iName < 0 || iSam < 0)
        {
            StatusText.Text = "Nagłówek CSV musi zawierać przynajmniej kolumny Name (Nazwa) oraz SamAccountName (Login).";
            return;
        }

        var existingSams = new HashSet<string>(_viewModel.Users.Select(u => u.SamAccountName), StringComparer.OrdinalIgnoreCase);
        var existingUpns = new HashSet<string>(_viewModel.Users.Where(u => !string.IsNullOrWhiteSpace(u.UserPrincipalName)).Select(u => u.UserPrincipalName), StringComparer.OrdinalIgnoreCase);
        var seenInFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        _rows.Clear();
        for (var r = 1; r < lines.Length; r++)
        {
            if (string.IsNullOrWhiteSpace(lines[r]))
                continue;

            var cols = SplitCsvLine(lines[r], separator);
            string Get(int idx) => idx >= 0 && idx < cols.Count ? cols[idx].Trim() : string.Empty;

            var row = new CsvUserImportRow
            {
                Name = Get(iName),
                SamAccountName = Get(iSam),
                UserPrincipalName = Get(iUpn),
                EmailAddress = Get(iMail),
                Department = Get(iDept),
                Title = Get(iTitle)
            };

            if (string.IsNullOrWhiteSpace(row.Name) || string.IsNullOrWhiteSpace(row.SamAccountName))
            {
                row.CanImport = false;
                row.ValidationStatus = "Błąd: brak nazwy lub loginu";
            }
            else if (!Regex.IsMatch(row.SamAccountName, @"^[a-zA-Z0-9._-]{1,20}$"))
            {
                row.CanImport = false;
                row.ValidationStatus = "Błąd: nieprawidłowy login (1-20 zn.)";
            }
            else if (existingSams.Contains(row.SamAccountName))
            {
                row.CanImport = false;
                row.ValidationStatus = "Kolizja: login już istnieje w AD";
            }
            else if (!string.IsNullOrWhiteSpace(row.UserPrincipalName) && existingUpns.Contains(row.UserPrincipalName))
            {
                row.CanImport = false;
                row.ValidationStatus = "Kolizja: UPN już istnieje w AD";
            }
            else if (!seenInFile.Add(row.SamAccountName))
            {
                row.CanImport = false;
                row.ValidationStatus = "Duplikat loginu w pliku CSV";
            }
            else
            {
                row.CanImport = true;
                row.ValidationStatus = "Gotowy do utworzenia";
            }

            _rows.Add(row);
        }

        PreviewGrid.ItemsSource = null;
        PreviewGrid.ItemsSource = _rows;
        var ready = _rows.Count(x => x.CanImport);
        StatusText.Text = $"Wczytano {_rows.Count} wierszy z CSV. Gotowych do utworzenia: {ready}, kolizji/błędów: {_rows.Count - ready}.";
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var ready = _rows.Count(x => x.CanImport);
        if (ready == 0)
        {
            MessageBox.Show(this, "Brak poprawnych rekordów do zaimportowania.", "Import CSV",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (TargetOuCombo.SelectedItem is not AdOrganizationalUnit ou)
        {
            MessageBox.Show(this, "Wybierz docelową jednostkę organizacyjną (OU).", "Import CSV",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"Utworzyć {ready} nowych (wyłączonych) kont w OU:\n{ou.DistinguishedName}?",
            "Potwierdzenie importu CSV",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes)
            return;

        ImportButton.IsEnabled = false;
        try
        {
            var (_, _, summary) = await _viewModel.ImportCsvUsersAsync(
                _rows,
                ou.DistinguishedName,
                string.IsNullOrWhiteSpace(TemplateSamBox.Text) ? null : TemplateSamBox.Text.Trim(),
                CopyGroupsCheck.IsChecked == true);
            StatusText.Text = summary;
            MessageBox.Show(this, summary, "Wynik importu CSV", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        finally
        {
            ImportButton.IsEnabled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static List<string> SplitCsvLine(string line, char delimiter)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == delimiter && !inQuotes)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        result.Add(current.ToString());
        return result;
    }
}
