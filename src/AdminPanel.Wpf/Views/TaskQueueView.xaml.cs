using System.Windows.Controls;
using System.Windows.Threading;
using AdminPanel.ViewModels;

namespace AdminPanel.Views;

public partial class TaskQueueView : UserControl
{
    private DispatcherTimer? _refreshTimer;

    public TaskQueueView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is not TaskQueueViewModel viewModel) return;
        await viewModel.RefreshCommand.ExecuteAsync(null);
        if (_refreshTimer is null)
        {
            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _refreshTimer.Tick += async (_, _) => await viewModel.RefreshCommand.ExecuteAsync(null);
        }
        _refreshTimer.Start();
    }

    private void OnUnloaded(object sender, System.Windows.RoutedEventArgs e) => _refreshTimer?.Stop();
}
