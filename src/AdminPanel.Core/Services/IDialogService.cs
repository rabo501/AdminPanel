namespace AdminPanel.Services;

public interface IDialogService
{
    bool Confirm(string message, string title, bool isWarning = false);
    void ShowInfo(string message, string title);
    void ShowWarning(string message, string title);
    void ShowError(string message, string title);
    string? ShowSaveFileDialog(string title, string filter, string defaultExt, string fileName);
    string? ShowOpenFileDialog(string title, string filter);
}
