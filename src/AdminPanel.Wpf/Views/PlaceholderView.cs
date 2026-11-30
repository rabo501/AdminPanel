using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AdminPanel.Views;

public sealed class PlaceholderView : UserControl
{
    public PlaceholderView(string title, string description)
    {
        var panel = new StackPanel { Margin = new Thickness(4, 8, 4, 4) };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(24, 34, 48))
        });
        panel.Children.Add(new TextBlock
        {
            Text = description,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139))
        });
        Content = panel;
    }
}
