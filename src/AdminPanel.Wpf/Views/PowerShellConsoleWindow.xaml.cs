using System.IO;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Input;
using AdminPanel.Models;
using AdminPanel.Services;
using Microsoft.Win32;

namespace AdminPanel.Views;

public partial class PowerShellConsoleWindow : Window
{
    private readonly PowerShellRunner _runner;
    private readonly PowerShellSnippetService _snippetService;
    private readonly ApplicationSettingsService _settings;
    private CancellationTokenSource? _executionCancellation;
    private Channel<string>? _interactiveInput;

    public PowerShellConsoleWindow(PowerShellRunner runner, PowerShellSnippetService snippetService, ApplicationSettingsService settings)
    {
        InitializeComponent();
        _runner = runner;
        _snippetService = snippetService;
        _settings = settings;
        ScriptEditor.Text = "# Własny skrypt PowerShell 5.1\n# Wykonywany w kontekście aktualnie zalogowanego konta Windows.\n\n";
        Loaded += async (_, _) => await LoadSnippetsAsync();
    }

    public void PrepopulateTargets(string[] targets)
    {
        var sanitized = targets
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => new string(t.Trim().Where(c => !char.IsControl(c)).ToArray()))
            .Where(t => t.Length > 0)
            .ToArray();

        if (sanitized.Length == 0)
            return;

        var escaped = string.Join(", ", sanitized.Select(t => $"'{t.Replace("'", "''")}'"));
        ScriptEditor.Text =
            $"# Wybrane hosty z bieżącego widoku\n$Targets = @({escaped})\n\n" +
            ScriptEditor.Text;
    }

    private async Task LoadSnippetsAsync()
    {
        try
        {
            var items = await _snippetService.GetAllAsync();
            SnippetsList.ItemsSource = items;
        }
        catch (Exception ex)
        {
            ExecutionStatus.Text = $"Błąd wczytywania biblioteki: {ex.Message}";
        }
    }

    private void LoadSelectedSnippet()
    {
        if (SnippetsList.SelectedItem is not PowerShellSnippet snippet)
            return;

        ScriptEditor.Text = snippet.ScriptBody;
        SnippetNameBox.Text = snippet.IsBuiltIn ? $"{snippet.Name} (kopia)" : snippet.Name;
        ExecutionStatus.Text = $"Wczytano skrypt: {snippet.Name}";
    }

    private void LoadSnippet_Click(object sender, RoutedEventArgs e) => LoadSelectedSnippet();

    private void SnippetsList_DoubleClick(object sender, MouseButtonEventArgs e) => LoadSelectedSnippet();

    private async void SaveSnippet_Click(object sender, RoutedEventArgs e)
    {
        var name = SnippetNameBox.Text.Trim();
        var body = ScriptEditor.Text;
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(body))
        {
            MessageBox.Show(this, "Podaj nazwę skryptu oraz jego treść w edytorze.",
                "Biblioteka skryptów", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            await _snippetService.SaveAsync(new PowerShellSnippet
            {
                Name = name,
                Category = "Własne",
                Description = "Zapisano z konsoli PowerShell",
                ScriptBody = body
            });
            await LoadSnippetsAsync();
            ExecutionStatus.Text = $"Zapisano skrypt „{name}” w bibliotece.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Nie udało się zapisać skryptu: {ex.Message}",
                "Biblioteka skryptów", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void DeleteSnippet_Click(object sender, RoutedEventArgs e)
    {
        if (SnippetsList.SelectedItem is not PowerShellSnippet snippet)
            return;

        if (snippet.IsBuiltIn)
        {
            MessageBox.Show(this, "Wbudowanych skryptów referencyjnych nie można usunąć.",
                "Biblioteka skryptów", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await _snippetService.DeleteAsync(snippet.Id);
        await LoadSnippetsAsync();
        ExecutionStatus.Text = $"Usunięto własny skrypt „{snippet.Name}”.";
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_settings.ReadOnlyMode)
        {
            MessageBox.Show(this, "Tryb „Tylko do odczytu” blokuje wykonywanie własnych skryptów PowerShell.",
                "Tryb bezpieczny", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var script = ScriptEditor.Text;
        if (string.IsNullOrWhiteSpace(script))
        {
            MessageBox.Show(this, "Wprowadź treść skryptu.", "PowerShell", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirmation = MessageBox.Show(this,
            "Uruchomić skrypt PowerShell?\n\nSkrypt otrzyma uprawnienia bieżącego konta Windows. Może modyfikować Active Directory, stacje robocze, pliki i konfigurację systemu. Sprawdź treść przed kontynuowaniem.",
            "Potwierdzenie wykonania skryptu", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirmation != MessageBoxResult.Yes) return;

        RunButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        SendInputButton.IsEnabled = true;
        InputBox.IsEnabled = true;
        ExecutionStatus.Text = "Wykonywanie…";
        OutputBox.Clear();
        _executionCancellation = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        _interactiveInput = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

        try
        {
            var result = await _runner.RunCustomScriptInteractiveAsync(
                script,
                _interactiveInput.Reader,
                (chunk, _) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    OutputBox.AppendText(chunk);
                    OutputBox.ScrollToEnd();
                })),
                _executionCancellation.Token);

            OutputBox.AppendText($"\r\n\r\n[Proces zakończony. Kod: {result.ExitCode}; czas: {result.Duration.TotalSeconds:F1} s]");
            ExecutionStatus.Text = result.Success ? "Zakończono poprawnie" : $"Błąd (kod {result.ExitCode})";
        }
        catch (OperationCanceledException)
        {
            ExecutionStatus.Text = "Anulowano";
            OutputBox.AppendText("\r\n[Wykonywanie skryptu zostało anulowane lub przekroczyło limit 15 minut.]");
        }
        catch (Exception ex)
        {
            ExecutionStatus.Text = "Błąd wykonania";
            OutputBox.AppendText("\r\n" + ex);
        }
        finally
        {
            _interactiveInput?.Writer.TryComplete();
            _interactiveInput = null;
            _executionCancellation?.Dispose();
            _executionCancellation = null;
            RunButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            SendInputButton.IsEnabled = false;
            InputBox.IsEnabled = false;
        }
    }

    private void CopyOutput_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrEmpty(OutputBox.Text))
            {
                ExecutionStatus.Text = "Brak tekstu do skopiowania";
                return;
            }
            Clipboard.SetText(OutputBox.Text);
            ExecutionStatus.Text = "Wynik skopiowano do schowka";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Nie udało się skopiować wyniku: " + ex.Message,
                "Schowek", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SendInput_Click(object sender, RoutedEventArgs e)
    {
        var answer = InputBox.Text;
        if (_interactiveInput is null)
        {
            MessageBox.Show(this, "Aktualnie nie jest uruchomiony skrypt oczekujący na odpowiedź.", "PowerShell",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_interactiveInput.Writer.TryWrite(answer))
        {
            InputBox.Clear();
            InputBox.Focus();
        }
    }

    private void InputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SendInput_Click(sender, e);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _interactiveInput?.Writer.TryComplete();
        _executionCancellation?.Cancel();
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Skrypty PowerShell (*.ps1)|*.ps1|Pliki tekstowe (*.txt)|*.txt|Wszystkie pliki (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) ScriptEditor.Text = File.ReadAllText(dialog.FileName);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Skrypty PowerShell (*.ps1)|*.ps1|Pliki tekstowe (*.txt)|*.txt",
            DefaultExt = ".ps1",
            AddExtension = true
        };
        if (dialog.ShowDialog(this) == true)
            File.WriteAllText(dialog.FileName, ScriptEditor.Text, new System.Text.UTF8Encoding(true));
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_executionCancellation is not null) return;
        ScriptEditor.Clear();
        OutputBox.Clear();
        ExecutionStatus.Text = "Gotowy";
    }

    protected override void OnClosed(EventArgs e)
    {
        _interactiveInput?.Writer.TryComplete();
        _executionCancellation?.Cancel();
        base.OnClosed(e);
    }
}
