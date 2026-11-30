using System.Windows;
using AdminPanel.ViewModels;

namespace AdminPanel;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
