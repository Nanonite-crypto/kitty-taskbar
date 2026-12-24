using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace KittyTaskbar;

/// The drop-down bar at the top centre of a screen while a window is dragged there (like
/// the Windows 11 snap bar). It never takes the mouse: the snap manager hit-tests the cursor itself
/// (the drag owns the mouse) and tells the bar which layout and zone to light up.
internal class SnapBar : Window
{
    readonly Canvas _canvas = new();
    readonly TranslateTransform _slide = new();
    readonly List<(Border thumb, List<Border> zones, TextBlock name)> _items = new();
    string _key = "";
    IntPtr _hwnd;
    double _sc = 1;

    public SnapBar()
    {
        Title = "Kitty Taskbar places bar";
        AllowsTransparency = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        _canvas.RenderTransform = _slide;
        Content = _canvas;
        SourceInitialized += (o, e) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = GetWindowLongPtr(_hwnd, -20).ToInt64();
            SetWindowLongPtr(_hwnd, -20, (IntPtr)(ex | 0x20 | 0x80000 | 0x80 | 0x08000000));   // transparent, layered, tool window, no activate
        };
        new WindowInteropHelper(this).EnsureHandle();
    }

    public void ShowBar(SnapManager.BarGeo geo, int li, int zi, string current, Settings s)
    {
        _sc = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        var line = Theme.Line;
        var accent = Theme.Accent;
        var p = geo.Panel;
        string key = $"{p.left},{p.top},{p.Width},{p.Height}|" + string.Join(";", geo.Layouts.Select(l => l.Name + ":" + SnapLayouts.Zones(l.Root).Count)) + "|" + current;
        if (key != _key)
        {
            _key = key;
            Build(geo, current, line);
        }
        for (int i = 0; i < _items.Count; i++)
        {
            var (thumb, zones, name) = _items[i];
            bool onLayout = i == li;
            thumb.BorderBrush = Theme.Brush(onLayout ? accent : line, onLayout ? 0.75 : 0.25);
            for (int z = 0; z < zones.Count; z++)
            {
                bool on = onLayout && z == zi;
                zones[z].Background = on ? Theme.Brush(accent, 0.6) : Theme.Brush(line, onLayout ? 0.2 : 0.12);
                zones[z].BorderBrush = on ? Theme.Brush(accent, 1) : Theme.Brush(line, onLayout ? 0.75 : 0.5);
            }
            bool cur = geo.Layouts[i].Name == current;
            name.Foreground = onLayout ? Theme.Brush(accent) : Theme.Brush(cur ? Theme.Accent : Theme.Text, cur ? 0.9 : 0.75);
        }
        if (!IsVisible)
        {
            Show();
            // drop down: slide in from above and fade in
            var dur = TimeSpan.FromMilliseconds(150);
            _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-18, 0, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            _canvas.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur));
        }
        SetWindowPos(_hwnd, (IntPtr)(-1), p.left, p.top, p.Width, p.Height, 0x10);
    }

    public void HideBar()
    {
        if (IsVisible) Hide();
    }

    void Build(SnapManager.BarGeo geo, string current, Color line)
    {
        var p = geo.Panel;
        _canvas.Children.Clear();
        _items.Clear();
        Width = p.Width / _sc; Height = p.Height / _sc;
        _canvas.Width = Width; _canvas.Height = Height;

        var panel = new Border
        {
            Width = Width, Height = Height, CornerRadius = Theme.R(14), BorderThickness = new Thickness(1),
            Background = Theme.Brush(Theme.Panel, 0.94), BorderBrush = Theme.Brush(line, 0.45),
        };
        _canvas.Children.Add(panel);
        var head = new TextBlock
        {
            Text = "Drop the window on a place", FontFamily = Theme.Ui, FontSize = 11.5, Foreground = Theme.Brush(Theme.Dim, 0.85),
        };
        Canvas.SetLeft(head, 14); Canvas.SetTop(head, 8);
        _canvas.Children.Add(head);

        for (int i = 0; i < geo.Layouts.Count; i++)
        {
            var t = geo.Thumbs[i];
            var thumb = new Border
            {
                Width = t.Width / _sc + 4, Height = t.Height / _sc + 4, CornerRadius = Theme.R(7), BorderThickness = new Thickness(1.2),
                Background = Theme.Brush(Theme.Panel, 0.6),
            };
            Canvas.SetLeft(thumb, (t.left - p.left) / _sc - 2);
            Canvas.SetTop(thumb, (t.top - p.top) / _sc - 2);
            _canvas.Children.Add(thumb);
            var zones = new List<Border>();
            foreach (var z in geo.Zones[i])
            {
                var zb = new Border { Width = Math.Max(2, z.Width / _sc), Height = Math.Max(2, z.Height / _sc), CornerRadius = Theme.R(3), BorderThickness = new Thickness(1) };
                Canvas.SetLeft(zb, (z.left - p.left) / _sc);
                Canvas.SetTop(zb, (z.top - p.top) / _sc);
                _canvas.Children.Add(zb);
                zones.Add(zb);
            }
            bool cur = geo.Layouts[i].Name == current;
            var name = new TextBlock
            {
                Text = (cur ? "● " : "") + geo.Layouts[i].Name, FontFamily = Theme.Ui, FontSize = 11.5, Width = t.Width / _sc,
                TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Canvas.SetLeft(name, (t.left - p.left) / _sc);
            Canvas.SetTop(name, (t.bottom - p.top) / _sc + 4);
            _canvas.Children.Add(name);
            _items.Add((thumb, zones, name));
        }
    }

    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
