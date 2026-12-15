using System.Windows;
using Microsoft.Win32;

namespace AdminPanel.Services;

public sealed class WpfDialogService : IDialogService
{
    public bool Confirm(string message, string title, bool isWarning = false)
        => MessageBox.Show(
               message,
               title,
               MessageBoxButton.YesNo,
               isWarning ? MessageBoxImage.Warning : MessageBoxImage.Question,
               MessageBoxResult.No) == MessageBoxResult.Yes;

    public void ShowInfo(string message, string title)
        => MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowWarning(string message, string title)
        => MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public void ShowError(string message, string title)
        => MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    public string? ShowSaveFileDialog(string title, string filter, string defaultExt, string fileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = filter,
            DefaultExt = defaultExt,
            AddExtension = true,
            FileName = fileName
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? ShowOpenFileDialog(string title, string filter)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
