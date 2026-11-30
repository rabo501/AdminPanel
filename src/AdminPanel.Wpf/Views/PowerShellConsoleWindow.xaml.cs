using System.IO;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Input;
using AdminPanel.Services;
using Microsoft.Win32;

namespace AdminPanel.Views;

public partial class PowerShellConsoleWindow : Window
{
    private readonly PowerShellRunner _runner;
    private CancellationTokenSource? _executionCancellation;
    private Channel<string>? _interactiveInput;

    public PowerShellConsoleWindow(PowerShellRunner runner)
    {
        InitializeComponent();
        _runner = runner;
        ScriptEditor.Text = "# Własny skrypt PowerShell 5.1\n# Wykonywany w kontekście aktualnie zalogowanego konta Windows.\n\n";
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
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
                (chunk, isError) => Dispatcher.BeginInvoke(new Action(() =>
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
            // Nie wyświetlaj odpowiedzi ponownie — użytkownik może przekazywać dane poufne.
            InputBox.Clear();
            InputBox.Focus();
        }
    }

    private void InputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SendInputButton.IsEnabled)
        {
            SendInput_Click(sender, e);
            e.Handled = true;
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
            File.WriteAllText(dialog.FileName, ScriptEditor.Text, new System.Text.UTF8Encoding(false));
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
