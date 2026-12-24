using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ManagedShell.WindowsTasks;
using static ManagedShell.Interop.NativeMethods;

namespace KittyTaskbar;

/// One app on the bar: a pinned app, a running app, or both. Groups all windows of the app.
/// The app in front carries a small heart, an open app a dot, one that wants attention a blossom.
internal class TaskButton : Border
{
    public string Key = "";
    public Pin? Pin;
    public ImageSource? PinIcon;
    public List<ApplicationWindow> Windows = new();
    public bool WasActive;

    readonly Image _img = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid _mark = new() { Height = 9, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
    readonly Border _progress = new() { Height = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    readonly Border _count = new() { MinWidth = 14, Height = 14, CornerRadius = new CornerRadius(7), Padding = new Thickness(3, 0, 3, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 1, 0), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    bool _hover, _active, _running, _flash;

    public TaskButton()
    {
        Background = Brushes.Transparent;
        Margin = new Thickness(1, 0, 1, 0);
        _img.SetValue(RenderOptions.BitmapScalingModeProperty, BitmapScalingMode.HighQuality);
        Child = new Grid { Children = { _img, _progress, _mark, _count } };
        MouseEnter += (s, e) => { _hover = true; Paint(); };
        MouseLeave += (s, e) => { _hover = false; Paint(); };
        ToolTipService.SetInitialShowDelay(this, 500);
    }

    public bool IsActive => Windows.Any(w => w.State == ApplicationWindow.WindowState.Active);

    public string DisplayName => Windows.Count > 0
        ? (Windows.Count == 1 ? Windows[0].Title : (Pin?.Name ?? Windows[0].WinFileDescription ?? Windows[0].Title))
        : Pin?.Name ?? "";

    public void Update(Settings s, double itemH, bool edgeTop)
    {
        var icon = Windows.Select(w => w.Icon).FirstOrDefault(i => i != null) ?? PinIcon;
        Look(s, itemH, edgeTop, icon, Windows.Count, IsActive, Windows.Any(w => w.State == ApplicationWindow.WindowState.Flashing));
        var w0 = Windows.FirstOrDefault(w => w.ProgressState != TBPFLAG.TBPF_NOPROGRESS);
        if (w0 != null)
        {
            var c = w0.ProgressState == TBPFLAG.TBPF_ERROR ? Color.FromRgb(0xD8, 0x3A, 0x3A) : w0.ProgressState == TBPFLAG.TBPF_PAUSED ? Color.FromRgb(0xE0, 0x9B, 0x2D) : Theme.Accent;
            _progress.Background = Theme.Brush(c);
            double f = w0.ProgressState == TBPFLAG.TBPF_INDETERMINATE ? 1 : Compat.Clamp(w0.ProgressValue / 100.0, 0.05, 1);
            _progress.Width = (Width - 14) * f;
            _progress.Visibility = Visibility.Visible; _mark.Visibility = Visibility.Collapsed;
        }
        else { _progress.Visibility = Visibility.Collapsed; _mark.Visibility = Visibility.Visible; }
        // running apps show live previews instead of a text tooltip
        ToolTip = s.ShowPreviews && Windows.Count > 0 ? null : Windows.Count > 1 ? string.Join("\n", Windows.Select(w => w.Title)) : DisplayName;
    }

    /// how the button looks, from plain facts (also used by the preview pictures)
    public void Look(Settings s, double itemH, bool edgeTop, ImageSource? icon, int windows, bool active, bool flash)
    {
        _active = active; _flash = flash; _running = windows > 0;
        Height = itemH; Width = itemH + 4;
        CornerRadius = new CornerRadius(Math.Min(14, itemH / 2.6));
        _img.Width = _img.Height = Math.Min(s.IconSize, itemH - 12);
        _img.Margin = edgeTop ? new Thickness(0, 6, 0, 0) : new Thickness(0, 0, 0, 6);
        if (_img.Source != icon) _img.Source = icon;
        _mark.VerticalAlignment = _progress.VerticalAlignment = edgeTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        _mark.Margin = new Thickness(0, edgeTop ? 0.5 : 0, 0, edgeTop ? 0 : 0.5);
        _progress.Margin = new Thickness(7, 2, 7, 2);
        _count.Visibility = windows > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (windows > 1)
        {
            _count.Background = Theme.Brush(Theme.Accent);
            _count.Child = new TextBlock { Text = windows.ToString(), FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Theme.Brush(Theme.OnAccent), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        _key = null;
        Paint();
    }

    string? _key;
    void Paint()
    {
        Background = _active ? Theme.Brush(Theme.Soft) : _hover ? Theme.Brush(Theme.Soft, 0.7) : Brushes.Transparent;
        var key = _flash ? "bloom" : _active ? "heart" : _running ? "dot" : "";
        if (key == _key) return;
        _key = key;
        _mark.Children.Clear();
        if (_flash) _mark.Children.Add(Kitten.Flower(11, Theme.Bloom));
        else if (_active) _mark.Children.Add(Kitten.Heart(9, Theme.Accent));
        else if (_running) _mark.Children.Add(new System.Windows.Shapes.Ellipse { Width = 4.5, Height = 4.5, Fill = Theme.Brush(Theme.Dim, 0.8) });
    }
}