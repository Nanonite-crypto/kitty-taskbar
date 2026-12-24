using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace KittyTaskbar;

/// A small question in the house style (instead of the grey Windows message box).
internal sealed class KittyDialog : Window
{
    public KittyDialog(string title, string text, string yes, string? no)
    {
        Title = "Kitty Taskbar";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.CenterScreen; Topmost = true; ShowInTaskbar = false;
        FontFamily = Theme.Ui; Foreground = Theme.Brush(Theme.Text); UseLayoutRounding = true;
        var words = new StackPanel { Width = 270, Margin = new Thickness(18, 2, 0, 0) };
        words.Children.Add(new TextBlock { Text = title, FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = 18, TextWrapping = TextWrapping.Wrap });
        words.Children.Add(new TextBlock { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush(Theme.Dim), Margin = new Thickness(0, 6, 0, 16) });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Theme.Button(yes, () => Done(true), true));
        if (no != null) row.Children.Add(Theme.Button(no, () => Done(false)));
        words.Children.Add(row);
        Content = new Border
        {
            Background = Theme.Brush(Theme.Panel), BorderBrush = Theme.Brush(Theme.Line), BorderThickness = new Thickness(1.2), CornerRadius = Theme.R(24), Padding = new Thickness(24, 22, 20, 12),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Kitten(76) { VerticalAlignment = VerticalAlignment.Top }, words } },
        };
        PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape) { e.Handled = true; Done(false); } else if (e.Key == Key.Enter && no == null) { e.Handled = true; Done(true); } };
        MouseLeftButtonDown += (o, e) => { try { DragMove(); } catch { } };
    }
    bool _yes;
    void Done(bool yes) { _yes = yes; Close(); }

    public static bool Ask(string title, string text, string yes, string? no)
    {
        var d = new KittyDialog(title, text, yes, no);
        d.ShowDialog();
        return d._yes;
    }
}