using System.IO;
using System.Windows;
using AdminPanel.Services;
using Microsoft.Win32;

namespace AdminPanel.Views;

public partial class PowerShellConsoleWindow : Window
{
    private readonly PowerShellRunner _runner;
    private CancellationTokenSource? _executionCancellation;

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

        var confirmation = MessageBox.Show(
            this,
            "Uruchomić skrypt PowerShell?\n\nSkrypt otrzyma uprawnienia bieżącego konta Windows. Może modyfikować Active Directory, stacje robocze, pliki i konfigurację systemu. Sprawdź treść przed kontynuowaniem.",
            "Potwierdzenie wykonania skryptu",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (confirmation != MessageBoxResult.Yes)
            return;

        RunButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        ExecutionStatus.Text = "Wykonywanie…";
        OutputBox.Clear();
        _executionCancellation = new CancellationTokenSource(TimeSpan.FromMinutes(15));

        try
        {
            var result = await _runner.RunCustomScriptAsync(script, _executionCancellation.Token);
            OutputBox.Text =
                $"Kod zakończenia: {result.ExitCode}\r\nCzas wykonania: {result.Duration.TotalSeconds:F1} s\r\n" +
                $"Wynik: {(result.Success ? "SUKCES" : "BŁĄD")}\r\n\r\n" +
                (string.IsNullOrWhiteSpace(result.StandardOutput) ? "(brak standardowego wyjścia)" : result.StandardOutput) +
                (string.IsNullOrWhiteSpace(result.StandardError) ? string.Empty : "\r\n--- BŁĘDY / OSTRZEŻENIA ---\r\n" + result.StandardError);
            ExecutionStatus.Text = result.Success ? "Zakończono poprawnie" : $"Błąd (kod {result.ExitCode})";
        }
        catch (OperationCanceledException)
        {
            ExecutionStatus.Text = "Anulowano";
            OutputBox.Text = "Wykonywanie skryptu zostało anulowane lub przekroczyło limit 15 minut.";
        }
        catch (Exception ex)
        {
            ExecutionStatus.Text = "Błąd wykonania";
            OutputBox.Text = ex.ToString();
        }
        finally
        {
            _executionCancellation?.Dispose();
            _executionCancellation = null;
            RunButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _executionCancellation?.Cancel();

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Skrypty PowerShell (*.ps1)|*.ps1|Pliki tekstowe (*.txt)|*.txt|Wszystkie pliki (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
            ScriptEditor.Text = File.ReadAllText(dialog.FileName);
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
        ScriptEditor.Clear();
        OutputBox.Clear();
        ExecutionStatus.Text = "Gotowy";
    }

    protected override void OnClosed(EventArgs e)
    {
        _executionCancellation?.Cancel();
        base.OnClosed(e);
    }
}