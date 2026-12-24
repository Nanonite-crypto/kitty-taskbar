using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace KittyTaskbar;

/// Everything you see of the bar, without any connection to Windows: the real bar (TaskbarWindow) puts it in
/// its window and wires it up, the preview draws the very same thing into a picture.
internal sealed class BarView : Grid
{
    readonly Settings S;
    public readonly Border Pill = new() { SnapsToDevicePixels = true };
    readonly Border _edge = new() { IsHitTestVisible = false };   // frosted rim that covers the gap around the inset blur
    readonly Border _whisper = new() { IsHitTestVisible = false };
    readonly DockPanel _dock = new() { LastChildFill = true };
    readonly DockPanel _left = new() { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    public readonly StackPanel Tasks = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    public readonly StackPanel Tray = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly ScrollViewer _scroll = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        CanContentScroll = false, Focusable = false, Background = Brushes.Transparent,
    };
    readonly TextBlock _time = new() { HorizontalAlignment = HorizontalAlignment.Right, FontFamily = Theme.Title, FontWeight = FontWeights.Bold };
    readonly TextBlock _date = new() { HorizontalAlignment = HorizontalAlignment.Right };
    public readonly Border Start, SearchField, Overflow, Quick, Clock, Corner;
    readonly TextBlock _words = new() { Text = "Search anything", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 1), TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false };
    /// a real text field; it only takes the keys while the search is open, so the bar never holds on to them
    public readonly TextBox Field = new()
    {
        BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), Margin = new Thickness(7, 0, 4, 1), VerticalContentAlignment = VerticalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, MaxLength = 200, Focusable = false, ContextMenu = null, FocusVisualStyle = null,
    };
    readonly TextBlock _net = Sign(14.5), _netPale = Sign(14.5), _sound = Sign(14.5), _soundPale = Sign(14.5), _battery = Sign(17);
    static TextBlock Sign(double size) { var t = Theme.Glyph("", size, Theme.Text); t.HorizontalAlignment = HorizontalAlignment.Left; return t; }
    readonly Border _fieldFrame = new() { BorderThickness = new Thickness(1), Padding = new Thickness(13, 0, 10, 0) };

    public Action? OnStart, OnStartRight, OnField, OnOverflow, OnQuick, OnClock, OnCorner;

    public BarView(Settings s)
    {
        S = s;
        TextElement(this);
        Start = Button("Start", () => OnStart?.Invoke(), () => OnStartRight?.Invoke());
        SearchField = Button("", () => { }, null);
        var lens = Theme.Glyph("\uE721", 13, Theme.Dim); DockPanel.SetDock(lens, Dock.Left);
        var bloom = Kitten.Flower(18, Theme.Bloom); DockPanel.SetDock(bloom, Dock.Right);
        _fieldFrame.Child = new DockPanel { Children = { lens, bloom, new Grid { Children = { _words, Field } } } };
        SearchField.Child = _fieldFrame;
        SearchField.Cursor = System.Windows.Input.Cursors.IBeam;
        System.Windows.Automation.AutomationProperties.SetName(Field, "Search anything");
        Field.Foreground = Theme.Brush(Theme.Text); Field.CaretBrush = Theme.Brush(Theme.Accent); Field.SelectionBrush = Theme.Brush(Theme.Bloom, 0.5);
        Field.TextChanged += (o, e) => _words.Visibility = Field.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        SearchField.PreviewMouseLeftButtonDown += (o, e) => { if (ClickField()) return; e.Handled = true; };
        Overflow = Button("More icons", () => OnOverflow?.Invoke(), null);
        Quick = Button("", () => OnQuick?.Invoke(), null);
        _netPale.Opacity = _soundPale.Opacity = 0.32; _battery.Margin = new Thickness(9, 0, -1, 0);
        Quick.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Grid { Children = { _netPale, _net } }, new Border { Width = 9 }, new Grid { Children = { _soundPale, _sound } }, _battery } };
        SetSigns(Signs.Start);
        Quick.Padding = new Thickness(11, 0, 11, 0);
        Clock = Button("", () => OnClock?.Invoke(), null);
        Clock.Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), Children = { _time, _date } };
        Corner = new Border { Width = 12, Background = Brushes.Transparent, ToolTip = "Show desktop", Margin = new Thickness(2, 0, 0, 0) };
        Corner.MouseEnter += (o, e) => Corner.Background = Theme.Brush(Theme.Soft);
        Corner.MouseLeave += (o, e) => Corner.Background = Brushes.Transparent;
        Corner.MouseLeftButtonUp += (o, e) => OnCorner?.Invoke();

        foreach (var e in new UIElement[] { Start, SearchField }) { DockPanel.SetDock(e, Dock.Left); _left.Children.Add(e); }
        _scroll.Content = Tasks;
        _left.Children.Add(_scroll);
        _scroll.PreviewMouseWheel += (o, e) =>   // many apps: the wheel scrolls them along the bar
        {
            if (_scroll.ScrollableWidth <= 0) return;
            _scroll.ScrollToHorizontalOffset(Compat.Clamp(_scroll.HorizontalOffset - e.Delta * 0.6, 0, _scroll.ScrollableWidth));
            e.Handled = true;
        };
        foreach (var e in new UIElement[] { Tray, Overflow, Quick, Clock, Corner }) _right.Children.Add(e);
        DockPanel.SetDock(_right, Dock.Right);
        _dock.Children.Add(_right); _dock.Children.Add(_left);
        Pill.Child = new Grid { Children = { _whisper, _edge, _dock } };
        Children.Add(Pill);
        ApplyStyle();
    }

    /// The cursor comes first and the panel second: whatever is typed while the panel is still being built already lands here.
    /// False when this click closed the search.
    internal bool ClickField()
    {
        Field.Focusable = true;
        if (Window.GetWindow(this) is { } w)
        {
            if (!w.IsActive) w.Activate();
            Native.ForceForeground(new System.Windows.Interop.WindowInteropHelper(w).Handle);
        }
        Field.Focus(); System.Windows.Input.Keyboard.Focus(Field);
        OnField?.Invoke();
        return Field.Focusable;
    }

    static void TextElement(DependencyObject d)
    {
        System.Windows.Documents.TextElement.SetFontFamily(d, Theme.Ui);
        System.Windows.Documents.TextElement.SetForeground(d, Theme.Brush(Theme.Text));
    }

    static Border Button(string tip, Action click, Action? right)
    {
        var b = new Border { Background = Brushes.Transparent, Margin = new Thickness(1, 0, 1, 0), VerticalAlignment = VerticalAlignment.Center };
        if (tip.Length > 0) b.ToolTip = tip;
        b.MouseEnter += (o, e) => b.Background = Theme.Brush(Theme.Soft);
        b.MouseLeave += (o, e) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (o, e) => { e.Handled = true; click(); };
        if (right != null) b.MouseRightButtonUp += (o, e) => { e.Handled = true; right(); };
        return b;
    }

    public const double GlassSolid = 0.80;   // how much of the colour stays when the wallpaper shines through
    public double PillHeight => S.BarHeight - 12;
    public double ItemHeight => PillHeight - 8;
    bool Top => S.Edge == "Top";
    /// real blur is only used behind a bar on Windows 11 with transparency effects on
    public bool WantsBlur => S.Glass && Os.RoundCorners && Os.Transparency;

    public void ApplyStyle()
    {
        double ih = ItemHeight, h = PillHeight, r = h / 2;
        Pill.Height = h;
        Pill.CornerRadius = new CornerRadius(r);
        Pill.BorderThickness = new Thickness(1.2);
        Pill.BorderBrush = Theme.Brush(Theme.Line);
        Pill.Margin = new Thickness(10, 0, 10, 0);
        Pill.VerticalAlignment = VerticalAlignment.Center;
        Pill.HorizontalAlignment = S.Center ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        _dock.Margin = new Thickness(5, 0, 6, 0);

        // white at the top, a breath of blossom at the bottom; stays readable over a dark window
        double a = WantsBlur ? GlassSolid : 1;
        Color Mix(Color x, Color y, double t, double al) => Color.FromArgb((byte)(al * 255), (byte)(x.R + (y.R - x.R) * t), (byte)(x.G + (y.G - x.G) * t), (byte)(x.B + (y.B - x.B) * t));
        LinearGradientBrush Fill(double al)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop(Mix(Theme.Panel, Theme.Card, 0.9, al), 0));
            g.GradientStops.Add(new GradientStop(Mix(Theme.Panel, Theme.Card, 0.2, al), 0.55));
            g.GradientStops.Add(new GradientStop(Mix(Theme.Panel, Theme.Soft, 0.75, al), 1));
            g.Freeze();
            return g;
        }
        Pill.Background = Fill(a);
        _whisper.CornerRadius = new CornerRadius(r - 1);
        _whisper.Background = Kitten.Gingham(Theme.Bloom, Theme.P.Dark ? 0.10 : 0.075, 5);
        _whisper.OpacityMask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1), GradientStops = { new GradientStop(Colors.Transparent, 0.62), new GradientStop(Colors.Black, 1) } };
        if (WantsBlur)
        {
            double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
            _edge.CornerRadius = new CornerRadius(r - 1.2);
            _edge.BorderThickness = new Thickness(Math.Max(1, GlassBehind.Inset(r * s, s) / s - 1.2));
            _edge.BorderBrush = Theme.Brush(Theme.Panel, 0.9);   // as solid as colour, glass and frost together are inside
            _edge.Visibility = Visibility.Visible;
        }
        else _edge.Visibility = Visibility.Collapsed;

        foreach (var b in new[] { Start, SearchField, Overflow, Quick, Clock }) { b.Height = ih; b.CornerRadius = new CornerRadius(ih / 2); }
        Start.Width = ih + 4;
        Start.Child = OwnPicture.Face(S, ih - 2);
        Start.MouseEnter -= Wiggle; Start.MouseEnter += Wiggle;

        double sh = Math.Min(ih - 2, 38);
        SearchField.Visibility = S.ShowSearch ? Visibility.Visible : Visibility.Collapsed;
        SearchField.Height = sh; SearchField.Width = S.Size == "Large" ? 226 : S.Size == "Small" ? 178 : 204;
        SearchField.Margin = new Thickness(5, 0, 8, 0);
        _words.FontSize = S.Size == "Large" ? 14 : 13;
        _words.Foreground = Theme.Brush(Theme.Dim);
        Field.FontSize = _words.FontSize;
        _fieldFrame.CornerRadius = new CornerRadius(sh / 2);
        _fieldFrame.Background = Theme.Brush(Theme.Card, 0.92);
        _fieldFrame.BorderBrush = Theme.Brush(Theme.Line, 0.75);

        Overflow.Child = Theme.Glyph(Top ? "\uE70D" : "\uE70E", 11, Theme.Text);
        Overflow.Width = 28;
        Tray.Visibility = S.ShowTray ? Visibility.Visible : Visibility.Collapsed;
        ShowArrow(_anyHidden);
        _date.Visibility = S.ShowDate ? Visibility.Visible : Visibility.Collapsed;
        _time.FontSize = S.Size == "Large" ? 17 : S.ShowDate && S.Size == "Small" ? 13 : 15;
        _date.FontSize = S.Size == "Large" ? 12 : 11;
        _time.Foreground = Theme.Brush(Theme.Text);
        _date.Foreground = Theme.Brush(Theme.Dim);
        Corner.Height = h - 14;
        Corner.CornerRadius = new CornerRadius(5);
        SetClock(DateTime.Now);
    }

    bool _anyHidden = true;
    /// the arrow is only there when icons are behind it
    public void ShowArrow(bool anyHidden)
    {
        _anyHidden = anyHidden;
        Overflow.Visibility = S.ShowTray && S.TrayOverflow && anyHidden ? Visibility.Visible : Visibility.Collapsed;
    }

    void Wiggle(object sender, System.Windows.Input.MouseEventArgs e) => (Start.Child as Kitten)?.Sway();

    public void SetClock(DateTime now)
    {
        var c = CultureInfo.CurrentCulture;
        string t = now.ToString("t", c), d = now.ToString("d", c);   // her own time and date style (24 hours or am/pm)
        if (_time.Text != t) _time.Text = t;
        if (_date.Text != d) { _date.Text = d; Clock.ToolTip = now.ToString("D", c); }
    }

    /// network, sound and battery as they are; the words are in the little note under the mouse
    public void SetSigns(Signs s)
    {
        _net.Text = s.Net; _netPale.Text = s.NetPale; _sound.Text = s.Sound; _soundPale.Text = s.SoundPale; _battery.Text = s.Battery;
        _battery.Visibility = s.Battery.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _battery.Foreground = Theme.Brush(s.Low ? Theme.Accent : Theme.Text);
        Quick.ToolTip = s.Words;
        System.Windows.Automation.AutomationProperties.SetName(Quick, s.Words.Replace("\n", ", "));
    }

    /// rises and fades in (new colours, first start)
    public void FadeIn(Action done)
    {
        if (!Os.Motion(S)) { done(); return; }
        var t = new TranslateTransform(0, Top ? -16 : 16);
        RenderTransform = t; Opacity = 0;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var f = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(360)) { EasingFunction = ease };
        f.Completed += (o, e) => { BeginAnimation(OpacityProperty, null); Opacity = 1; RenderTransform = null; done(); };
        BeginAnimation(OpacityProperty, f);
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease });
    }
}