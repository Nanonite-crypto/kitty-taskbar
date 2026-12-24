using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;

namespace KittyTaskbar;

/// The start and search panel: opens above the bar.
public class Launcher : Window
{
    readonly Settings S;
    readonly Border _panel = new() { SnapsToDevicePixels = true };
    readonly TextBox _box = new();
    readonly Border _boxFrame;
    TextBox? _field;                         // the field on the bar while she types there; the panel then hides its own
    Window? _fieldBar;
    IntPtr _before;                          // the window that had the keys before
    TextBox Input => _field ?? _box;
    readonly TextBlock _placeholder = new() { Text = "Search anything", IsHitTestVisible = false };
    readonly StackPanel _list = new(), _home = new(), _freqHost = new(), _allHost = new();
    readonly TextBlock _hello = new() { FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = 21 }, _day = new() { FontSize = 12.5, Margin = new Thickness(1, 2, 0, 0) };
    readonly UpdateView _update;
    internal readonly Updater Up = new();
    StackPanel _target;                       // where Header / Letter / AddRow write
    List<(Border row, SearchResult r)> _homeRows = new(), _rows = new();
    string? _freqKey, _allKey;
    readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    int _sel = -1;
    CancellationTokenSource? _fileCts;
    readonly DispatcherTimer _fileTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    DateTime _shownAt;
    public DateTime HiddenAt = DateTime.MinValue;

    public const double W = 640, H = 690;

    public Launcher(Settings s)
    {
        S = s;
        Title = "Kitty Taskbar search";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        // acrylic and round corners come from Windows 11 itself (a layered window cannot shape its blur)
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
        Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true; Width = W; Height = H;
        FontFamily = Theme.Ui; Foreground = Theme.Brush(Theme.Text); UseLayoutRounding = true;

        // ---- greeting
        _hello.Foreground = Theme.Brush(Theme.Text); _day.Foreground = Theme.Brush(Theme.Dim);
        var face = OwnPicture.Face(S, 60);
        face.MouseEnter += (o, e) => (face as Kitten)?.Sway();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(26, 18, 20, 0) };
        head.Children.Add(face);
        head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 3, 0, 0), Children = { _hello, _day } });
        var whisper = new Border { Background = Kitten.Gingham(Theme.Bloom, Theme.P.Dark ? 0.10 : 0.075), Height = 96, VerticalAlignment = VerticalAlignment.Top, OpacityMask = new LinearGradientBrush(Colors.Black, Colors.Transparent, 90) };
        var headHost = new Grid { Children = { whisper, head } };

        // ---- search box
        _box.BorderThickness = new Thickness(0); _box.Background = Brushes.Transparent; _box.Foreground = Theme.Brush(Theme.Text);
        _box.CaretBrush = Theme.Brush(Theme.Accent); _box.SelectionBrush = Theme.Brush(Theme.Bloom, 0.5); _box.FontSize = 16;
        _box.VerticalContentAlignment = VerticalAlignment.Center; _box.Padding = new Thickness(0);
        _placeholder.FontSize = 16; _placeholder.VerticalAlignment = VerticalAlignment.Center; _placeholder.Margin = new Thickness(2, 0, 0, 1); _placeholder.Foreground = Theme.Brush(Theme.Dim);
        var lens = Theme.Glyph("", 16, Theme.Accent); lens.Margin = new Thickness(18, 0, 12, 0);
        var bloom = Kitten.Flower(24, Theme.Bloom, true); bloom.Margin = new Thickness(10, 0, 14, 0);
        DockPanel.SetDock(lens, Dock.Left); DockPanel.SetDock(bloom, Dock.Right);
        _boxFrame = new Border
        {
            Child = new DockPanel { Height = 46, Children = { lens, bloom, new Grid { Children = { _placeholder, _box } } } },
            CornerRadius = Theme.R(24), BorderThickness = new Thickness(1.4), Margin = new Thickness(22, 14, 22, 8), BorderBrush = Theme.Brush(Theme.Line), Background = Theme.Brush(Theme.Card),
        };

        // ---- footer
        var update = Pill(Kitten.Flower(17, Theme.Bloom), "Update", "Look for a new version", ShowUpdate);
        var logo = new UniformGrid { Rows = 2, Columns = 2, Width = 13, Height = 13 };
        for (int i = 0; i < 4; i++) logo.Children.Add(new System.Windows.Shapes.Rectangle { Fill = Theme.Brush(Theme.Text), Margin = new Thickness(0.7) });
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(Round(logo, "Windows Start menu", () => { Hide(); ShellHelper.ShowStartMenu(); }));
        right.Children.Add(Round(Theme.Glyph("", 15, Theme.Text), "Settings", () => { Hide(); ((App)Application.Current).ShowSettings(); }));
        Border power = null!;
        power = Round(Theme.Glyph("", 15, Theme.Text), "Power", () => { var m = PowerMenu(); m.PlacementTarget = power; m.Placement = PlacementMode.Top; m.IsOpen = true; });
        right.Children.Add(power);
        var footer = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Theme.Brush(Theme.Line, 0.5), Background = Theme.Brush(Theme.Soft, Theme.P.Dark ? 0.3 : 0.45),
            Child = new Grid { Height = 58, Margin = new Thickness(22, 0, 18, 0), Children = { update, right } },
        };

        _update = new UpdateView(Up, () => { Input.Text = ""; ShowList(null); Input.Focus(); });
        _list.Margin = _home.Margin = new Thickness(18, 0, 14, 10);
        _home.Children.Add(_freqHost); _home.Children.Add(_allHost);
        _target = _list;
        _scroll.Content = _home;
        DockPanel.SetDock(headHost, Dock.Top); DockPanel.SetDock(_boxFrame, Dock.Top); DockPanel.SetDock(footer, Dock.Bottom);
        var all = new Grid();
        if (OwnPicture.Load(S.Backdrop) is { } back)
        {
            var im = new Image { Source = back, Stretch = Stretch.UniformToFill, Opacity = OwnPicture.Strength(Theme.P), IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
            all.Children.Add(im);
        }
        all.Children.Add(new DockPanel { Children = { headHost, _boxFrame, footer, _scroll } });
        _panel.Child = all;
        Content = _panel;
        ApplyLook();

        _box.TextChanged += (o, e) => { _placeholder.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Search(); };
        PreviewKeyDown += OnKey;
        Deactivated += (o, e) => { if (DateTime.Now - _shownAt > TimeSpan.FromMilliseconds(250)) Hide(); };
        _fileTimer.Tick += (o, e) => { _fileTimer.Stop(); FindFilesAsync(Input.Text); };
        SourceInitialized += (o, e) =>
        {
            ApplyLook();
            // while she types in the field on the bar, a click in here must not take the cursor away from it
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg != 0x0021 || _field == null) return IntPtr.Zero;
                handled = true;
                return (IntPtr)3;
            });
        };
        IsVisibleChanged += (o, e) => { if (!IsVisible) { HiddenAt = DateTime.Now; _fileTimer.Stop(); _fileCts?.Cancel(); DwmBorder(false); Leave(); } };
        Closed += (o, e) => { _fileTimer.Stop(); _fileCts?.Cancel(); Leave(); };
    }

    // ------------------------------------------------------------------ typing in the field on the bar
    /// a click on the field: opens the panel above it, the next click closes it (a double click counts as one)
    public void ToggleField(Window bar, bool top, TextBox field)
    {
        if (IsVisible && _field == field)
        {
            if (DateTime.Now - _shownAt < TimeSpan.FromMilliseconds(300)) return;
            Close(true);
            return;
        }
        Open(bar, top, field);
    }

    void Join(Window bar, TextBox field)
    {
        _field = field; _fieldBar = bar;
        field.TextChanged += OnFieldText; field.PreviewKeyDown += OnKey;
        bar.Deactivated += OnBarLeft; bar.Closed += OnBarClosed;
    }

    /// the field on the bar becomes an empty picture again and gives the keys back
    void Leave()
    {
        if (_field is not { } f) return;
        f.TextChanged -= OnFieldText; f.PreviewKeyDown -= OnKey;
        _fieldBar!.Deactivated -= OnBarLeft; _fieldBar.Closed -= OnBarClosed;
        _field = null; _fieldBar = null;
        f.Text = "";
        f.Focusable = false;
        Keyboard.ClearFocus();
    }

    void OnFieldText(object s, TextChangedEventArgs e) => Search();
    void OnBarClosed(object? s, EventArgs e) => Hide();
    void OnBarLeft(object? s, EventArgs e) => Dispatcher.BeginInvoke(() => { if (_fieldBar == s && _fieldBar is { IsActive: false } && !IsActive) Hide(); }, DispatcherPriority.Input);

    /// closes the panel; back = the window she worked in before gets the keys again
    void Close(bool back)
    {
        bool field = _field != null;
        Hide();
        if (back && field && _before != IntPtr.Zero) Native.SetForegroundWindow(_before);
    }

    static Border Round(UIElement child, string tip, Action click)
    {
        var b = new Border { Width = 38, Height = 38, CornerRadius = Theme.R(19), Background = Brushes.Transparent, ToolTip = tip, Margin = new Thickness(3, 0, 0, 0), Child = child, Cursor = Cursors.Hand };
        b.MouseEnter += (o, e) => b.Background = Theme.Brush(Theme.Card);
        b.MouseLeave += (o, e) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (o, e) => click();
        return b;
    }

    static Border Pill(FrameworkElement icon, string text, string tip, Action click)
    {
        icon.VerticalAlignment = VerticalAlignment.Center;
        var words = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Theme.Brush(Theme.Text), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 1) };
        var b = new Border
        {
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, words } }, Height = 34, CornerRadius = Theme.R(17), Padding = new Thickness(12, 0, 16, 0),
            Background = Theme.Brush(Theme.Card), BorderBrush = Theme.Brush(Theme.Line, 0.8), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip, Cursor = Cursors.Hand,
        };
        b.MouseEnter += (o, e) => b.Background = Theme.Brush(Theme.Soft);
        b.MouseLeave += (o, e) => b.Background = Theme.Brush(Theme.Card);
        b.MouseLeftButtonUp += (o, e) => click();
        return b;
    }

    // ------------------------------------------------------------------ look
    void ApplyLook()
    {
        double solid = Dwm.Panel(new WindowInteropHelper(this).Handle, S);
        _panel.Background = Theme.Brush(Theme.Panel, solid);
        // Windows 10 gives no outline and no round corners: the panel brings its own fine line
        _panel.BorderBrush = Theme.Brush(Theme.Line); _panel.BorderThickness = new Thickness(Os.RoundCorners ? 0 : 1);
        SetGreeting(DateTime.Now, S.ShownName);
        DwmBorder(IsVisible && Opacity >= 0.99);
    }

    internal void SetGreeting(DateTime now, string name)
    {
        string part = now.Hour switch { >= 5 and < 11 => "Good morning", >= 11 and < 18 => "Hello", >= 18 and < 23 => "Good evening", _ => "Still awake" };
        _hello.Text = $"{part}, {name}";
        _day.Text = now.ToString("dddd, d MMMM", System.Globalization.CultureInfo.CurrentCulture);
    }

    /// Windows draws the outline before the content has faded in, so it only comes on once the panel is fully there
    void DwmBorder(bool on)
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h != IntPtr.Zero) Dwm.Set(h, Dwm.BorderColor, on ? Dwm.Ref(Theme.Line) : Dwm.None);
    }

    /// builds the app list ahead of time so the first open is instant too
    public void Prewarm()
    {
        SearchIndex.LoadApps();
        if (_box.Text.Length == 0) ShowList(null);
        double l = Left, t = Top;
        Left = -32000; Top = -32000; Opacity = 0; ShowActivated = false;
        Show(); UpdateLayout(); Hide();
        ShowActivated = true; Left = l; Top = t;
        HiddenAt = DateTime.MinValue;
    }

    // ------------------------------------------------------------------ open
    void Place(Window bar, bool top)
    {
        double k = Room.Scale(bar);
        var b = Room.Of(bar);
        Room.Put(this, bar, S.Center ? (b.left + b.right - W * k) / 2 : b.left + 10 * k, Room.Y(bar, top, Height));
    }

    /// top: the bar sits at the upper edge of the screen
    public void Open(Window? bar, bool top, TextBox? field = null)
    {
        Leave();
        if (field != null) { _before = Native.LastOther; Join(bar!, field); }
        _boxFrame.Visibility = field == null ? Visibility.Visible : Visibility.Collapsed;
        ShowActivated = field == null;
        if (SearchIndex.Apps.Count == 0) SearchIndex.LoadApps(); else SearchIndex.RefreshAppsInBackground();
        if (bar != null) { Height = Math.Max(300, Math.Min(H, Room.Beside(bar, top))); Place(bar, top); }
        _box.Text = "";
        if (Input.Text.Length > 0) Search(); else ShowList(null);
        _shownAt = DateTime.Now;
        bool move = Os.Motion(S);
        BeginAnimation(OpacityProperty, null);
        Opacity = move ? 0 : 1;
        Show();
        if (bar != null) Place(bar, top);   // on a screen with other scaling the first place was only near
        ApplyLook();
        if (field == null)
        {
            Activate();
            Native.ForceForeground(new WindowInteropHelper(this).Handle);
            _box.Focus(); Keyboard.Focus(_box);
        }
        if (!move) { _panel.RenderTransform = null; DwmBorder(true); return; }
        var slide = new TranslateTransform(0, top ? -14 : 14);
        _panel.RenderTransform = slide;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140));
        fade.Completed += (o, e) => DwmBorder(true);
        BeginAnimation(OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    public void ShowUpdate()
    {
        ShowUpdateState();
        if (Up.Step is UpdateStep.Idle or UpdateStep.Newest or UpdateStep.Failed) _ = Up.Look();
    }
    public void ShowUpdateState() { Select(-1); _rows = new(); _scroll.Content = _update; _scroll.ScrollToTop(); }

    internal void Type(string text) => Input.Text = text;   // for the preview pictures

    // ------------------------------------------------------------------ results
    void Search()
    {
        _fileCts?.Cancel();
        _fileTimer.Stop();
        var text = Input.Text;
        if (text.Trim().Length == 0) { ShowList(null); return; }
        ShowList(SearchIndex.Query(text, S.LaunchCounts));
        if (S.SearchFiles && text.Trim().Length >= 2) _fileTimer.Start();
    }

    void FindFilesAsync(string text)
    {
        _fileCts?.Cancel();
        var cts = _fileCts = new CancellationTokenSource();
        Task.Run(() => SearchIndex.FindFiles(text, 6, cts.Token)).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || Input.Text != text || t.IsFaulted || t.Result.Count == 0) return;
            AddFiles(t.Result.Select(f => new SearchResult { Kind = ResultKind.File, Name = f.name, Sub = f.path, Target = f.path, Icon = SearchIndex.FileIcon(f.path), Glyph = f.folder ? "" : "" }).ToList());
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    internal void AddFiles(List<SearchResult> files)
    {
        var current = _rows.Select(r => r.r).Where(r => r.Kind != ResultKind.File).ToList();
        int web = current.FindIndex(r => r.Kind == ResultKind.Web);
        current.InsertRange(web < 0 ? current.Count : web, files);
        int keep = Math.Max(_sel, 0);
        ShowList(current);
        Select(Math.Min(keep, _rows.Count - 1));
    }

    void ShowList(List<SearchResult>? results)
    {
        Select(-1);   // clear the highlight on the page we leave
        if (results == null) { ShowHome(); return; }
        _list.Children.Clear();
        _rows = new();
        _target = _list;
        _scroll.Content = _list;
        if (results.All(r => r.Kind == ResultKind.Web && r.Score < 0)) _list.Children.Add(Nothing());
        // best match first, then one section per kind
        int Order(ResultKind k) => k switch { ResultKind.Calc => 0, ResultKind.App => 1, ResultKind.Setting => 2, ResultKind.File => 3, _ => 4 };
        if (results.Count > 1) results = results.Take(1).Concat(results.Skip(1).OrderBy(r => Order(r.Kind))).ToList();
        ResultKind? group = null;
        bool first = true;
        foreach (var r in results)
        {
            if (first && !(r.Kind == ResultKind.Web && r.Score < 0)) { Header(r.Kind == ResultKind.Calc ? "Result" : "Best match"); AddRow(r, big: true); first = false; continue; }
            first = false;
            if (group != r.Kind) { Header(r.Kind switch { ResultKind.App => "Apps", ResultKind.Setting => "Settings", ResultKind.File => "Files", _ => "On the web" }); group = r.Kind; }
            AddRow(r);
        }
        Select(0);
        _scroll.ScrollToTop();
    }

    static UIElement Nothing()
    {
        var st = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 34, 0, 26) };
        st.Children.Add(new Kitten(112, sleepy: true));
        st.Children.Add(new TextBlock { Text = "Nothing here by that name", FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = 18, Margin = new Thickness(0, 16, 0, 4), HorizontalAlignment = HorizontalAlignment.Center });
        st.Children.Add(new TextBlock { Text = "Try fewer letters, or let the web have a look.", FontSize = 13, Foreground = Theme.Brush(Theme.Dim), HorizontalAlignment = HorizontalAlignment.Center });
        return st;
    }

    void ShowHome()
    {
        _scroll.Content = _home;
        var freq = S.LaunchCounts.OrderByDescending(k => k.Value).Select(k => SearchIndex.Apps.FirstOrDefault(a => a.Target == k.Key)).Where(a => a != null).Take(12).ToList();
        if (freq.Count == 0) freq = S.Pins.Select(p => SearchIndex.Apps.FirstOrDefault(a => string.Equals(a.Name, p.Name, StringComparison.OrdinalIgnoreCase))).Where(a => a != null).Take(12).ToList();
        int withIcons = SearchIndex.Apps.Count(a => a.Icon != null);
        // the tiles are rebuilt only when they change
        var fkey = string.Join(",", freq.Select(a => a!.Target)) + "|" + withIcons;
        if (fkey != _freqKey)
        {
            _freqKey = fkey;
            _freqHost.Children.Clear();
            _target = _freqHost;
            if (freq.Count > 0)
            {
                Header("Your favourites");
                var grid = new UniformGrid { Columns = 6, Margin = new Thickness(4, 0, 0, 4) };
                foreach (var a in freq) grid.Children.Add(Tile(a!));
                _freqHost.Children.Add(grid);
            }
        }
        // all apps: hundreds of rows, built once and reused until the list or its icons change
        var akey = $"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(SearchIndex.Apps)}|{withIcons}";
        if (akey != _allKey)
        {
            _allKey = akey;
            _allHost.Children.Clear();
            _homeRows = _rows = new();
            _target = _allHost;
            Header("All apps");
            char last = '\0';
            foreach (var a in SearchIndex.Apps)
            {
                char c = char.ToUpperInvariant(a.Name.FirstOrDefault(char.IsLetterOrDigit));
                if (!char.IsLetter(c)) c = '#';
                AddRow(a, compact: true, letter: c != last ? c.ToString() : "");
                last = c;
            }
        }
        else foreach (var (row, _) in _homeRows) row.Background = Brushes.Transparent;
        _rows = _homeRows;
        _scroll.ScrollToTop();
    }

    void Header(string t) => _target.Children.Add(new TextBlock { Text = t, FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = 13.5, Foreground = Theme.Brush(Theme.Accent), Margin = new Thickness(10, 12, 0, 7) });

    static FrameworkElement IconFor(SearchResult r, double size)
    {
        if (r.Icon != null)
        {
            var im = new Image { Source = r.Icon, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
            return im;
        }
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Theme.Brush(Theme.Soft), VerticalAlignment = VerticalAlignment.Center, Child = Theme.Glyph(r.Glyph ?? "", size * 0.5, Theme.Accent) };
    }

    void AddRow(SearchResult r, bool big = false, bool compact = false, string? letter = null)
    {
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(13, 0, 8, 0) };
        texts.Children.Add(new TextBlock { Text = r.Name, FontSize = big ? 16 : 13.5, FontWeight = big ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Theme.Brush(Theme.Text) });
        // the heading already says "Settings" or "Apps", so only the best match and files get a second line
        if (!compact && r.Sub.Length > 0 && (big || r.Kind == ResultKind.File)) texts.Children.Add(new TextBlock { Text = r.Sub, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Theme.Brush(Theme.Dim), Margin = new Thickness(0, 1, 0, 0) });
        var mark = Kitten.Flower(18, Theme.Bloom); mark.Visibility = Visibility.Hidden; mark.Margin = new Thickness(0, 0, 8, 0); mark.VerticalAlignment = VerticalAlignment.Center;
        var icon = IconFor(r, big ? 38 : compact ? 24 : 28);
        DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(mark, Dock.Right);
        double pad = compact ? 5 : big ? 10 : 7;
        var row = new Border { Child = new DockPanel { Children = { icon, mark, texts } }, CornerRadius = Theme.R(big ? 18 : 14), Padding = new Thickness(12, pad, 6, pad), Background = Brushes.Transparent, Tag = mark, Cursor = Cursors.Hand };
        int index = _rows.Count;
        row.MouseEnter += (o, e) => { if (_sel != index) row.Background = Theme.Brush(Theme.Soft, 0.55); };
        row.MouseLeave += (o, e) => { if (_sel != index) row.Background = Brushes.Transparent; };
        row.MouseLeftButtonUp += (o, e) => Run(r);
        row.MouseRightButtonUp += (o, e) => { e.Handled = true; RowMenu(r, row); };
        _rows.Add((row, r));
        if (letter == null) { _target.Children.Add(row); return; }
        var mark2 = new TextBlock { Text = letter, Width = 26, TextAlignment = TextAlignment.Center, FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = 14, Foreground = Theme.Brush(Theme.Dim), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
        DockPanel.SetDock(mark2, Dock.Left);
        _target.Children.Add(new DockPanel { Children = { mark2, row }, Margin = new Thickness(0, letter.Length > 0 && index > 0 ? 7 : 0, 0, 0) });
    }

    Border Tile(SearchResult a)
    {
        var ic = IconFor(a, 32);
        ic.HorizontalAlignment = HorizontalAlignment.Center;
        var name = new TextBlock { Text = a.Name, FontSize = 11.5, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6, 8, 6, 0), Foreground = Theme.Brush(Theme.Text) };
        var b = new Border
        {
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { ic, name } }, Height = 84, CornerRadius = Theme.R(18), Background = Theme.Brush(Theme.Card),
            BorderBrush = Theme.Brush(Theme.Line, 0.45), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 8), ToolTip = a.Name, Cursor = Cursors.Hand,
        };
        b.MouseEnter += (o, e) => { b.Background = Theme.Brush(Theme.Soft); b.BorderBrush = Theme.Brush(Theme.Line); };
        b.MouseLeave += (o, e) => { b.Background = Theme.Brush(Theme.Card); b.BorderBrush = Theme.Brush(Theme.Line, 0.45); };
        b.MouseLeftButtonUp += (o, e) => Run(a);
        b.MouseRightButtonUp += (o, e) => { e.Handled = true; RowMenu(a, b); };
        return b;
    }

    void Select(int i)
    {
        if (_sel >= 0 && _sel < _rows.Count) { _rows[_sel].row.Background = Brushes.Transparent; ((UIElement)_rows[_sel].row.Tag).Visibility = Visibility.Hidden; }
        _sel = i;
        if (i < 0 || i >= _rows.Count) return;
        var row = _rows[i].row;
        row.Background = Theme.Brush(Theme.Soft);
        ((UIElement)row.Tag).Visibility = Visibility.Visible;
        row.BringIntoView();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                if (_scroll.Content == _update) { ShowList(null); Input.Focus(); } else if (Input.Text.Length > 0) Input.Text = ""; else Close(true);
                break;
            case Key.Down: e.Handled = true; if (_rows.Count > 0) Select(Math.Min(_sel + 1, _rows.Count - 1)); break;
            case Key.Up: e.Handled = true; if (_rows.Count > 0) Select(Math.Max(_sel - 1, 0)); break;
            case Key.Enter:
                e.Handled = true;
                if (_sel >= 0 && _sel < _rows.Count) Run(_rows[_sel].r);
                break;
            default:
                if (_field != null) e.Handled = e.Key == Key.Tab;   // the cursor stays in the field
                else if (!_box.IsKeyboardFocused && e.Key != Key.Tab) _box.Focus();
                break;
        }
    }

#if KITTY_TEST
    internal Action<SearchResult>? RunInstead;   // the checks start nothing
    internal int Selected => _sel;
#endif

    void Run(SearchResult r)
    {
        Close(r.Kind == ResultKind.Calc);   // a sum is only copied: back to where she was
#if KITTY_TEST
        if (RunInstead != null) { RunInstead(r); return; }
#endif
        if (r.Run != null) { r.Run(); return; }
        if (r.Kind is ResultKind.App or ResultKind.Setting)
        {
            S.LaunchCounts[r.Target] = S.LaunchCounts.Count(r.Target) + 1;
            S.Changed(nameof(Settings.LaunchCounts));
        }
        if (r.Kind == ResultKind.Web) TaskbarWindow.OpenWeb(r.Target); else TaskbarWindow.Launch(r.Target);
    }

    void RowMenu(SearchResult r, FrameworkElement anchor)
    {
        var m = Theme.Menu();
        m.Items.Add(Theme.Item("Open", () => Run(r)));
        if (r.Kind == ResultKind.File)
            m.Items.Add(Theme.Item("Show in folder", () => { Hide(); Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{r.Target}\"") { UseShellExecute = false }); }));
        if (r.Kind == ResultKind.App)
        {
            bool pinned = S.Pins.Any(p => p.Launch == r.Target);
            m.Items.Add(Theme.Item(pinned ? "Take off the bar" : "Keep on the bar", () =>
            {
                if (pinned) S.Pins.RemoveAll(p => p.Launch == r.Target); else S.Pins.Add(Pins.For(r));
                S.Changed(nameof(Settings.Pins));
            }));
        }
        if (r.Kind is ResultKind.File or ResultKind.Web or ResultKind.Calc)
            m.Items.Add(Theme.Item(r.Kind == ResultKind.File ? "Copy path" : "Copy", () => { try { Clipboard.SetText(r.Target); } catch { } }));
        m.PlacementTarget = anchor;
        m.IsOpen = true;
    }

    internal ContextMenu PowerMenu()
    {
        var m = Theme.Menu();
        TextBlock G(string g) => Theme.Glyph(g, 14, Theme.Accent);
        void Shut(string args) => Process.Start(new ProcessStartInfo("shutdown", args) { UseShellExecute = false, CreateNoWindow = true });
        m.Items.Add(Theme.Item("Lock", () => { Hide(); Native.LockWorkStation(); }, true, G("")));
        m.Items.Add(Theme.Item("Sleep", () => { Hide(); var h = new WindowInteropHelper(this).Handle; Task.Delay(700).ContinueWith(_ => Native.Sleep(h)); }, true, G("")));
        m.Items.Add(Theme.Item("Sign out", () => { Hide(); if (TaskbarWindow.Sure("Sign out")) ShellHelper.Logoff(); }, true, G("")));
        m.Items.Add(Theme.Sep());
        m.Items.Add(Theme.Item("Restart", () => { Hide(); if (TaskbarWindow.Sure("Restart")) Shut("/r /t 0"); }, true, G("")));
        m.Items.Add(Theme.Item("Shut down", () => { Hide(); if (TaskbarWindow.Sure("Shut down")) Shut("/s /t 0"); }, true, G("")));
        return m;
    }
}
