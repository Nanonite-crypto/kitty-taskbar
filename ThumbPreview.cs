using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.WindowsTasks;

namespace KittyTaskbar;

/// Live window previews (DWM thumbnails, the same mechanism Windows uses) shown when hovering
/// a running app on the bar. One card per window: icon, title, close button, live picture.
/// Click a card to switch to that window, middle-click or X to close it.
internal class ThumbPreview : Window
{
    const double ThumbH = 116, MinThumbW = 80, MaxThumbW = 232, Gap = 10;

    class Card { public ApplicationWindow Win = null!; public Border Slot = null!; public IntPtr Thumb; }

    readonly Window _bar;
    readonly Settings _s;
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    readonly Border _frame;
    readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    readonly List<Card> _cards = new();
    readonly DispatcherTimer _showTimer = new() { Interval = TimeSpan.FromMilliseconds(380) };
    readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    IntPtr _hwnd;
    TaskButton? _target, _pending;
    bool _top;   // the bar sits at the top of the screen

    public TaskButton? Target => IsVisible ? _target : null;

    public ThumbPreview(Window bar, Settings s)
    {
        _bar = bar; _s = s;
        Owner = bar;
        Title = "Kitty Taskbar preview";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        FontFamily = Theme.Ui;
        Foreground = Theme.Brush(Theme.Text);
        _scroll.Content = _row;
        _frame = new Border { Padding = new Thickness(6), Child = _scroll };
        Content = _frame;

        _showTimer.Tick += (o, e) => { _showTimer.Stop(); if (_pending != null) ShowFor(_pending); };
        _hideTimer.Tick += (o, e) => { _hideTimer.Stop(); HideNow(); };
        MouseEnter += (o, e) => _hideTimer.Stop();
        MouseLeave += (o, e) => _hideTimer.Start();
        SourceInitialized += (o, e) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            int round = 2; DwmSetWindowAttribute(_hwnd, 33, ref round, 4);          // rounded corners (Win11)
            ApplyColors();
        };
        Closed += (o, e) => { _showTimer.Stop(); _hideTimer.Stop(); ClearCards(); };
        new WindowInteropHelper(this).EnsureHandle();
    }

    void ApplyColors()
    {
        var line = Theme.Line;
        Background = Theme.Brush(Theme.Panel);
        if (_hwnd == IntPtr.Zero) return;
        int border = line.R | (line.G << 8) | (line.B << 16);                       // COLORREF
        DwmSetWindowAttribute(_hwnd, 34, ref border, 4);
    }

    // ---------------------------------------------------------------- hover logic
    public void HoverEnter(TaskButton b, bool top)
    {
        _top = top;
        _hideTimer.Stop();
        if (!_s.ShowPreviews || b.Windows.Count == 0) { _pending = null; _showTimer.Stop(); if (IsVisible) HideNow(); return; }
        if (IsVisible) { if (_target != b) ShowFor(b); return; }
        _pending = b;
        _showTimer.Stop(); _showTimer.Start();
    }

    public void HoverLeave()
    {
        _showTimer.Stop();
        _pending = null;
        if (IsVisible) { _hideTimer.Stop(); _hideTimer.Start(); }
    }

    public void ShowNow(TaskButton b, bool top) { _top = top; _showTimer.Stop(); _hideTimer.Stop(); ShowFor(b); }

    public void HideNow()
    {
        _showTimer.Stop(); _hideTimer.Stop();
        _pending = null;
        if (!IsVisible) return;
        ClearCards();
        Hide();
        _target = null;
    }

    /// called by the bar after its window list changed
    public void RefreshIfShowing()
    {
        if (!IsVisible || _target == null) return;
        if (_target.Windows.Count == 0 || !_target.IsLoaded) { HideNow(); return; }
        var now = _target.Windows.Select(w => w.Handle).ToList();
        var shown = _cards.Select(c => c.Win.Handle).ToList();
        if (now.SequenceEqual(shown))
        {
            foreach (var c in _cards) if (c.Slot.Tag is TextBlock t) t.Text = c.Win.Title;
            return;
        }
        ShowFor(_target);
    }

    // ---------------------------------------------------------------- building
    void ShowFor(TaskButton b)
    {
        try
        {
            if (b.Windows.Count == 0 || !b.IsLoaded) { HideNow(); return; }
            _target = b;
            ApplyColors();
            ClearCards();
            _row.Children.Clear();

            var free = Room.Free(_bar);
            double scale = Room.Scale(b), maxW = (free.right - free.left) / scale - 24;
            var wins = b.Windows.ToList();
            var (wide, high) = Sizes(wins.Select(w => Aspect(w.Handle)), maxW);
            bool listMode = high == 0;
            for (int i = 0; i < wins.Count; i++) _row.Children.Add(MakeCard(wins[i], wide[i], high));
            _row.Orientation = listMode ? Orientation.Vertical : Orientation.Horizontal;
            _scroll.VerticalScrollBarVisibility = listMode ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            _scroll.MaxHeight = listMode ? Math.Max(120, Room.Beside(_bar, _top) - 12) : double.PositiveInfinity;

            if (!IsVisible) { Left = -32000; Top = -32000; Show(); }
            UpdateLayout();
            Place(b, free, scale);
            UpdateLayout();
            if (!listMode) RegisterThumbs();
        }
        catch (Exception ex) { App.Log("preview: " + ex.Message); HideNow(); }
    }

    /// How wide the picture of each window may be so that all of them fit into one row, and how high they are.
    /// Far too many windows for one row: a list of titles, without pictures (height 0).
    internal static (double[] wide, double high) Sizes(IEnumerable<double> aspects, double room)
    {
        var w = aspects.Select(a => Compat.Clamp(ThumbH * a, MinThumbW, MaxThumbW)).ToArray();
        double frames = w.Length * (16 + 4) + 12, k = Math.Min(1, (room - frames) / w.Sum());
        return k < 0.4 ? (w.Select(_ => 250.0).ToArray(), 0) : (w.Select(x => Math.Floor(x * k)).ToArray(), Math.Floor(ThumbH * k));
    }

    FrameworkElement MakeCard(ApplicationWindow w, double tw, double th)
    {
        var (card, slot) = Draw(w.Title, w.Icon, tw, th, () => w.Close(), () => { HideNow(); w.BringToFront(); });
        _cards.Add(new Card { Win = w, Slot = slot });
        return card;
    }

    /// one card: icon, title, close button and the place for the live picture
    internal static (Border card, Border slot) Draw(string text, ImageSource? pic, double tw, double th, Action closeIt, Action open, bool hover = false)
    {
        var card = new Border { CornerRadius = Theme.R(12), Padding = new Thickness(8, 6, 8, 8), Margin = new Thickness(2), Background = Brushes.Transparent, Width = tw + 16, Cursor = Cursors.Hand };
        var cross = Theme.Glyph("\uE8BB", 9, Theme.Text);
        var close = new Border { Width = 22, Height = 22, CornerRadius = Theme.R(11), Background = Brushes.Transparent, Child = cross, Visibility = Visibility.Hidden, ToolTip = "Close window" };
        close.MouseEnter += (o, e) => { close.Background = Theme.Brush(Theme.Accent); cross.Foreground = Theme.Brush(Theme.OnAccent); };
        close.MouseLeave += (o, e) => { close.Background = Brushes.Transparent; cross.Foreground = Theme.Brush(Theme.Text); };
        close.MouseLeftButtonUp += (o, e) => { e.Handled = true; closeIt(); };
        close.MouseLeftButtonDown += (o, e) => e.Handled = true;
        var icon = new Image { Source = pic, Width = 16, Height = 16, Margin = new Thickness(2, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { Text = text, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Brush(Theme.Text) };
        DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(icon, Dock.Left);
        var slot = new Border
        {
            Width = tw, Height = th, Margin = new Thickness(0, th > 0 ? 6 : 0, 0, 0), CornerRadius = Theme.R(8), Background = Theme.Brush(Theme.Soft, 0.6), Tag = title,
            Child = th > 0 ? new Image { Source = pic, Width = 32, Height = 32, Opacity = 0.6 } : null,
        };
        card.Child = new StackPanel { Children = { new DockPanel { Height = 24, Children = { close, icon, title } }, slot } };
        void Hover(bool on) { card.Background = on ? Theme.Brush(Theme.Soft) : Brushes.Transparent; close.Visibility = on ? Visibility.Visible : Visibility.Hidden; }
        card.MouseEnter += (o, e) => Hover(true);
        card.MouseLeave += (o, e) => Hover(false);
        card.MouseLeftButtonUp += (o, e) => { e.Handled = true; open(); };
        card.MouseUp += (o, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; closeIt(); } };
        if (hover) Hover(true);
        return (card, slot);
    }

    void Place(TaskButton b, Room.Box free, double scale)
    {
        var p = b.PointToScreen(new Point(0, 0));                 // physical pixels
        double bw = b.ActualWidth * scale, bh = b.ActualHeight * scale;
        double ww = ActualWidth * scale, wh = ActualHeight * scale;
        double x, y;
        x = Math.Max(free.left + 8, Math.Min(p.X + bw / 2 - ww / 2, free.right - ww - 8));
        y = _top ? p.Y + bh + Gap * scale : p.Y - wh - Gap * scale;
        SetWindowPos(_hwnd, (IntPtr)(-1), (int)Math.Round(x), (int)Math.Round(y), 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    void RegisterThumbs()
    {
        double sc = Room.Scale(this);
        foreach (var c in _cards)
        {
            if (DwmRegisterThumbnail(_hwnd, c.Win.Handle, out c.Thumb) != 0) { c.Thumb = IntPtr.Zero; continue; }
            var pt = c.Slot.TransformToAncestor(this).Transform(new Point(0, 0));
            double sw = c.Slot.ActualWidth, sh = c.Slot.ActualHeight;
            // keep the window's own aspect inside the slot
            int srcW = 0, srcH = 0;
            if (DwmQueryThumbnailSourceSize(c.Thumb, out var sz) == 0) { srcW = sz.cx; srcH = sz.cy; }
            double dw = sw, dh = sh;
            if (srcW > 0 && srcH > 0 && !IsIconic(c.Win.Handle))
            {
                double f = Math.Min(sw / srcW, sh / srcH);
                dw = srcW * f; dh = srcH * f;
            }
            double dx = pt.X + (sw - dw) / 2, dy = pt.Y + (sh - dh) / 2;
            var props = new DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE | DWM_TNP_OPACITY | DWM_TNP_SOURCECLIENTAREAONLY,
                rcDestination = new RECT { left = (int)Math.Round(dx * sc), top = (int)Math.Round(dy * sc), right = (int)Math.Round((dx + dw) * sc), bottom = (int)Math.Round((dy + dh) * sc) },
                opacity = 255, fVisible = 1, fSourceClientAreaOnly = 0,
            };
            DwmUpdateThumbnailProperties(c.Thumb, ref props);
        }
    }

    void ClearCards()
    {
        foreach (var c in _cards) if (c.Thumb != IntPtr.Zero) DwmUnregisterThumbnail(c.Thumb);
        _cards.Clear();
    }

    static double Aspect(IntPtr h)
    {
        RECT r;
        if (IsIconic(h))
        {
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(h, ref wp)) return 16.0 / 10;
            r = wp.rcNormalPosition;
        }
        else if (!GetWindowRect(h, out r)) return 16.0 / 10;
        double w = r.right - r.left, hh = r.bottom - r.top;
        return w > 10 && hh > 10 ? w / hh : 16.0 / 10;
    }

    // ---------------------------------------------------------------- native
    const int GWL_EXSTYLE = -20;
    const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_NOSIZE = 0x1, SWP_NOACTIVATE = 0x10;
    const uint DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_OPACITY = 0x4, DWM_TNP_VISIBLE = 0x8, DWM_TNP_SOURCECLIENTAREAONLY = 0x10;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT min, max; public RECT rcNormalPosition; }
    [StructLayout(LayoutKind.Sequential)]
    struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint dwFlags; public RECT rcDestination, rcSource; public byte opacity; public int fVisible, fSourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT wp);
}
