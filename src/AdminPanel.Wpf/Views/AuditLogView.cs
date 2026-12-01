using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace AdminPanel.Views;

public sealed class AuditLogView : UserControl
{
    public AuditLogView()
    {
        var root = new DockPanel { Margin = new Thickness(4, 8, 4, 4) };

        var header = new DockPanel
        {
            LastChildFill = false,
            Margin = new Thickness(0, 0, 0, 12)
        };

        var title = new TextBlock
        {
            Text = "Historia operacji",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(24, 34, 48)),
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(title, Dock.Left);
        header.Children.Add(title);

        var rightTools = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var searchBox = new TextBox
        {
            Width = 240,
            Height = 32,
            Padding = new Thickness(8, 4, 8, 4),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "Szukaj w operacjach, celach, użytkownikach i szczegółach"
        };
        searchBox.SetBinding(TextBox.TextProperty, new Binding("SearchText")
        {
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        });
        rightTools.Children.Add(searchBox);

        var statusFilter = new ComboBox
        {
            Width = 140,
            Height = 32,
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(0, 0, 8, 0)
        };
        statusFilter.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("StatusFilters"));
        statusFilter.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding("SelectedStatusFilter"));
        rightTools.Children.Add(statusFilter);

        var exportButton = new Button
        {
            Content = "Eksportuj CSV",
            Padding = new Thickness(12, 7, 12, 7),
            Margin = new Thickness(0, 0, 8, 0),
            Background = new SolidColorBrush(Color.FromRgb(15, 118, 110))
        };
        exportButton.SetBinding(Button.CommandProperty, new Binding("ExportCsvCommand"));
        rightTools.Children.Add(exportButton);

        var refresh = new Button
        {
            Content = "Odśwież",
            Padding = new Thickness(14, 7, 14, 7)
        };
        refresh.SetBinding(Button.CommandProperty, new Binding("RefreshCommand"));
        rightTools.Children.Add(refresh);

        DockPanel.SetDock(rightTools, Dock.Right);
        header.Children.Add(rightTools);

        var grid = new DataGrid
        {
            IsReadOnly = true,
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            RowHeaderWidth = 0,
            AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(247, 249, 252))
        };
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = "Czas (UTC)",
            Binding = new Binding("TimestampUtc") { StringFormat = "{0:yyyy-MM-dd HH:mm:ss}" },
            Width = new DataGridLength(155)
        });
        grid.Columns.Add(new DataGridTextColumn { Header = "Użytkownik", Binding = new Binding("UserName"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Operacja", Binding = new Binding("Action"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Cel", Binding = new Binding("Target"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Wynik", Binding = new Binding("Status"), Width = new DataGridLength(110) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Szczegóły", Binding = new Binding("Details"), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        grid.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("FilteredEntries"));

        var footer = new TextBlock
        {
            Margin = new Thickness(0, 10, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
            FontSize = 11
        };
        footer.SetBinding(TextBlock.TextProperty, new Binding("StatusMessage"));

        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(header, Dock.Top);

        root.Children.Add(footer);
        root.Children.Add(header);
        root.Children.Add(grid);
        Content = root;
    }
}
