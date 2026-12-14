using System.Windows.Controls;
using AdminPanel.ViewModels;

namespace AdminPanel.Views;

public partial class TaskQueueView : UserControl
{
    public TaskQueueView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is TaskQueueViewModel viewModel)
            await viewModel.RefreshCommand.ExecuteAsync(null);
    }
}
