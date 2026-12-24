using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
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
using ManagedShell.AppBar;
using ManagedShell.Common.Helpers;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Windows.Media.Control;

namespace KittyTaskbar;

/// Quick settings: Wi-Fi, Bluetooth, sound, brightness and what is playing. Opens beside the bar's quick button.
public class QuickPanel : Window
{
    readonly Settings S;
    readonly Border _panel = new() { SnapsToDevicePixels = true };
    readonly StackPanel _root = new() { Margin = new Thickness(16, 14, 16, 10) };
    readonly TextBlock _title = new() { FontSize = 17, FontWeight = FontWeights.Bold, FontFamily = Theme.Title, Text = "Quick settings" };
    readonly TextBlock _net = new() { FontSize = 11.5, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _power = new() { FontSize = 11.5, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Visibility = Visibility.Collapsed };   // only with a battery
    readonly Tile _wifi, _bt, _air, _night, _access, _hotspot;
    readonly StackPanel _wifiList = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
    readonly LevelRow _spk, _mic, _sun;
    readonly Border _media = new() { Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(10, 10, 10, 6), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };
    readonly Image _art = new() { Width = 52, Height = 52, Stretch = Stretch.UniformToFill };
    readonly TextBlock _artNote;
    readonly TextBlock _mTitle = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _mArtist = new() { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _mApp = new() { FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _playGlyph;
    readonly TextBlock _date = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    GlobalSystemMediaTransportControlsSessionManager? _mgr;
    Radio? _wifiRadio, _btRadio;
    bool _radiosTried, _netBusy, _mediaBusy;
    string? _artKey;
    Link _link = Link.None;
    int _tick;
    DateTime _shownAt;
    public DateTime HiddenAt = DateTime.MinValue;

    const double W = 368;
    internal Color Line => Theme.Line;
    internal Color Accent => Theme.Accent;

    public QuickPanel(Settings s)
    {
        S = s;
        Title = "Kitty Taskbar quick settings";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
        Background = Brushes.Transparent; ShowInTaskbar = false; Topmost = true; Width = W; SizeToContent = SizeToContent.Height;
        FontFamily = Theme.Ui; Foreground = Theme.Brush(Theme.Text); UseLayoutRounding = true;

        // ---- header
        var head = new StackPanel();
        head.Children.Add(_title); head.Children.Add(_net); head.Children.Add(_power);
        head.VerticalAlignment = VerticalAlignment.Center; head.Margin = new Thickness(12, 0, 0, 0);
        var face = OwnPicture.Face(S, 46); DockPanel.SetDock(face, Dock.Left);
        _root.Children.Add(new DockPanel { Children = { face, head } });

        // ---- tiles (Wi-Fi and Bluetooth are real toggles; the rest open their Windows settings page)
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(-4, 10, -4, 0) };
        _wifi = new Tile(this, "\uE701", "Wi-Fi", () => ToggleRadio(_wifiRadio, "ms-settings:network-wifi"), ToggleWifiList);
        _bt = new Tile(this, "\uE702", "Bluetooth", () => ToggleRadio(_btRadio, "ms-settings:bluetooth"), () => Launch("ms-settings:bluetooth"));
        _air = new Tile(this, "\uE709", "Airplane", () => Launch("ms-settings:network-airplanemode"), null);
        _night = new Tile(this, "\uE708", "Night light", () => Launch("ms-settings:nightlight"), null);
        _access = new Tile(this, "\uE776", "Easy access", () => Launch("ms-settings:easeofaccess"), null);
        _hotspot = new Tile(this, "\uE88A", "Hotspot", () => Launch("ms-settings:network-mobilehotspot"), null);
        foreach (var t in Tiles) grid.Children.Add(t);
        _root.Children.Add(grid);
        _root.Children.Add(_wifiList);

        // ---- speaker and microphone
        _spk = new LevelRow(this, Level.Speaker) { Margin = new Thickness(0, 14, 0, 0) };
        _mic = new LevelRow(this, Level.Microphone) { Margin = new Thickness(0, 6, 0, 0) };
        _sun = new LevelRow(this, Level.Light) { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };   // only when the screen can do it
        _root.Children.Add(_spk); _root.Children.Add(_mic); _root.Children.Add(_sun);

        // ---- now playing
        _artNote = Theme.Glyph("\uE8D6", 20, Theme.Dim);
        var art = new Grid { Width = 52, Height = 52 };
        art.Children.Add(_artNote); art.Children.Add(_art);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        info.Children.Add(_mApp); info.Children.Add(_mTitle); info.Children.Add(_mArtist);
        var top = new DockPanel();
        DockPanel.SetDock(art, Dock.Left);
        top.Children.Add(art); top.Children.Add(info);
        _playGlyph = Theme.Glyph("\uE768", 16, Theme.Text);
        var ctrls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        ctrls.Children.Add(Small(Theme.Glyph("\uE892", 14, Theme.Text), "Previous", () => Media(x => x.TrySkipPreviousAsync())));
        ctrls.Children.Add(Small(_playGlyph, "Play / pause", () => Media(x => x.TryTogglePlayPauseAsync())));
        ctrls.Children.Add(Small(Theme.Glyph("\uE893", 14, Theme.Text), "Next", () => Media(x => x.TrySkipNextAsync())));
        var ms = new StackPanel();
        ms.Children.Add(top); ms.Children.Add(ctrls);
        _media.Child = ms;
        _root.Children.Add(_media);

        // ---- footer
        var logo = new UniformGrid { Rows = 2, Columns = 2, Width = 12, Height = 12 };
        for (int i = 0; i < 4; i++) logo.Children.Add(new System.Windows.Shapes.Rectangle { Fill = Theme.Brush(Theme.Text, 0.85), Margin = new Thickness(0.6) });
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(Small(Theme.Glyph("\uE767", 14, Theme.Text), "Sound settings", () => Launch("ms-settings:sound")));
        right.Children.Add(Small(Theme.Glyph("\uE701", 14, Theme.Text), "Network settings", () => Launch("ms-settings:network")));
        right.Children.Add(Small(logo, "Windows quick settings", () => { Hide(); ShellHelper.ShowActionCenter(); }));
        right.Children.Add(Small(Theme.Glyph("\uE713", 14, Theme.Text), "All settings", () => Launch("ms-settings:")));
        var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(right, Dock.Right);
        foot.Children.Add(right); foot.Children.Add(_date);
        _root.Children.Add(foot);

        _panel.Child = new Grid { Children = { new Border { Background = Kitten.Gingham(Theme.Bloom, Theme.P.Dark ? 0.10 : 0.075), Height = 74, VerticalAlignment = VerticalAlignment.Top, OpacityMask = new LinearGradientBrush(Colors.Black, Colors.Transparent, 90) }, new ScrollViewer { Content = _root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false } } };
        Content = _panel;

        PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape) { e.Handled = true; Hide(); } };
        Deactivated += (o, e) => { if (DateTime.Now - _shownAt > TimeSpan.FromMilliseconds(250)) Hide(); };
        IsVisibleChanged += (o, e) => { if (!IsVisible) { HiddenAt = DateTime.Now; _poll.Stop(); _wifiList.Visibility = Visibility.Collapsed; } };
        SourceInitialized += (o, e) => ApplyLook();
        _poll.Tick += (o, e) => Poll();
        SizeChanged += (o, e) => { if (IsVisible) Place(); };
    }

    Tile[] Tiles => new[] { _wifi, _bt, _air, _night, _access, _hotspot };

    // ------------------------------------------------------------------ open / place
    /// top: the bar sits at the upper edge of the screen
    public void ShowAt(Window bar, bool top, FrameworkElement anchor)
    {
        _shownAt = DateTime.Now;
        _tick = 0;
        _bar = bar; _anchor = anchor; _top = top;
        if (Signs.Now != Link.None) _link = Signs.Now;   // the bar knows it already
        MaxHeight = Math.Max(240, Room.Beside(bar, top));   // a small screen: the rest can be scrolled
        RefreshNow();
        Opacity = 0;
        Place();
        Show();
        ApplyLook();
        UpdateLayout();
        Place();

        Activate();
        Native.ForceForeground(new WindowInteropHelper(this).Handle);
        Focus();
        var slide = new TranslateTransform(0, top ? -14 : 14);
        _panel.RenderTransform = slide;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        _poll.Start();
    }

    Window? _bar;
    FrameworkElement? _anchor;
    bool _top;

    /// position next to the quick button; runs again when the panel grows (media card loads late)
    void Place()
    {
        if (_bar == null || _anchor == null || !_anchor.IsLoaded) return;
        double k = Room.Scale(_bar), right = _anchor.PointToScreen(new Point(_anchor.ActualWidth, 0)).X;
        var b = Room.Of(_bar);
        Room.Put(this, _bar, Compat.Clamp(right - W * k, b.left + 4 * k, Math.Max(b.left + 4 * k, b.right - (W + 4) * k)), Room.Y(_bar, _top, ActualHeight > 0 ? ActualHeight : 480));
    }

    void Launch(string uri)
    {
        Hide();
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception ex) { App.Log("quick panel open " + uri + ": " + ex.Message); }
    }

    // ------------------------------------------------------------------ look
    void ApplyLook()
    {
        var h = new WindowInteropHelper(this).Handle;
        _panel.Background = Theme.Brush(Theme.Panel, Dwm.Panel(h, S));
        _panel.BorderBrush = Theme.Brush(Theme.Line); _panel.BorderThickness = new Thickness(Os.RoundCorners ? 0 : 1);
        if (h != IntPtr.Zero) Dwm.Set(h, Dwm.BorderColor, Dwm.Ref(Theme.Line));
        _title.Foreground = _mTitle.Foreground = Theme.Brush(Theme.Text);
        _net.Foreground = _power.Foreground = _date.Foreground = _mArtist.Foreground = Theme.Brush(Theme.Dim);
        _mApp.Foreground = Theme.Brush(Theme.Accent);
        _media.Background = Theme.Brush(Theme.Card);
        _media.BorderBrush = Theme.Brush(Theme.Line, 0.5);
        _media.CornerRadius = Theme.R(18);
        foreach (var t in Tiles) t.Paint();
        _spk.Paint(); _mic.Paint(); _sun.Paint();
    }
    Border Small(UIElement child, string tip, Action click)
    {
        var b = new Border { Width = 36, Height = 30, CornerRadius = Theme.R(15), Background = Brushes.Transparent, ToolTip = tip, Child = child, Cursor = Cursors.Hand, Margin = new Thickness(1, 0, 1, 0) };
        b.MouseEnter += (o, e) => b.Background = Theme.Brush(Theme.Soft);
        b.MouseLeave += (o, e) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (o, e) => click();
        return b;
    }

    // ------------------------------------------------------------------ live state
    void RefreshNow()
    {
        _spk.Refresh(); _mic.Refresh(); RefreshLight();
        RefreshTiles();
        RefreshHeader();
        _date.Text = DateTime.Now.ToString("dddd d MMMM", System.Globalization.CultureInfo.CurrentCulture);
        _ = InitRadios();
        _ = RefreshMedia();
        RefreshNet();
    }

    void Poll()
    {
        _tick++;
        _spk.Refresh(); _mic.Refresh();
        RefreshTiles();
        _ = RefreshMedia();
        if (_tick % 4 == 0) RefreshNet();
    }

    void RefreshHeader() => Header(_link, Signs.ReadBattery());
    void Header(Link link, Signs.Power? battery)
    {
        _net.Text = link.Words;
        _power.Text = battery is { } b ? Signs.BatteryWords(b) : "";
        _power.Visibility = battery == null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// brightness of a built-in screen; the row hides on monitors that cannot be dimmed from here
    async void RefreshLight()
    {
        int v = await Task.Run(Brightness.Get);
        _sun.Visibility = v >= 0 ? Visibility.Visible : Visibility.Collapsed;
        if (v >= 0) _sun.ShowLevel(v);
    }
    void RefreshTiles()
    {
        _wifi.On = _wifiRadio?.State == RadioState.On;
        _wifi.Sub = _link.Wifi ?? (_wifiRadio == null ? (_link.Cable != null ? "Cable" : "") : _wifi.On ? "Not connected" : "Off");
        _bt.On = _btRadio?.State == RadioState.On;
        _bt.Sub = _btRadio == null ? "" : _bt.On ? "On" : "Off";
        _night.On = NightLightOn();
        _night.Sub = _night.On ? "On" : "";
    }

#if KITTY_TEST
    /// the three ways to Windows' own services, one after the other, with their errors
    internal async Task Test()
    {
        await Radio.RequestAccessAsync(); await Radio.GetRadiosAsync();
        await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        await Task.Run(() => { Net.Connection(); Net.Networks(); Net.Known(); Brightness.Get(); });
    }
#endif

    async Task InitRadios()
    {
        if (_radiosTried) return;
        _radiosTried = true;
        try
        {
            var access = await Radio.RequestAccessAsync();
            if (access != RadioAccessStatus.Allowed) { App.Log("radio access: " + access); return; }
            foreach (var r in await Radio.GetRadiosAsync())
            {
                if (r.Kind == RadioKind.WiFi && _wifiRadio == null) _wifiRadio = r;
                if (r.Kind == RadioKind.Bluetooth && _btRadio == null) _btRadio = r;
            }
        }
        catch (Exception ex) { App.Log("radios: " + ex.Message); }
        RefreshTiles();
    }

    async void ToggleRadio(Radio? r, string fallback)
    {
        if (r == null) { Launch(fallback); return; }
        try
        {
            var res = await r.SetStateAsync(r.State == RadioState.On ? RadioState.Off : RadioState.On);
            if (res != RadioAccessStatus.Allowed) { App.Log($"radio {r.Kind}: {res}"); Launch(fallback); return; }
        }
        catch (Exception ex) { App.Log("radio toggle: " + ex.Message); }
        RefreshTiles();
        await Task.Delay(1500);
        RefreshNet();
    }

    static bool NightLightOn()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate");
            return k?.GetValue("Data") is byte[] d && d.Length > 18 && d[18] == 0x15;
        }
        catch { return false; }
    }

    // ------------------------------------------------------------------ network
    async void RefreshNet()
    {
        if (_netBusy) return;
        _netBusy = true;
        try
        {
            _link = await Task.Run(Net.Connection);
        }
        catch (Exception ex) { App.Log("quick panel net: " + ex.Message); }
        finally { _netBusy = false; }
        RefreshHeader();
        RefreshTiles();
    }

    async void ToggleWifiList()
    {
        if (_wifiList.Visibility == Visibility.Visible) { _wifiList.Visibility = Visibility.Collapsed; return; }
        _wifiList.Children.Clear();
        _wifiList.Children.Add(Note("Looking for networks…"));
        _wifiList.Visibility = Visibility.Visible;
        var (found, known) = await Task.Run(() => (Net.Networks(), Net.Known()));
        FillWifi(found, known);
    }

    static TextBlock Note(string text) => new() { Text = text, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush(Theme.Dim), Margin = new Thickness(6, 4, 6, 4) };

    void FillWifi(List<(string name, int sig)> found, HashSet<string> known)
    {
        _wifiList.Children.Clear();
        foreach (var n in found.GroupBy(f => f.name).Select(g => (name: g.Key, sig: g.Max(x => x.sig))).OrderByDescending(f => f.sig).Take(8))
        {
            bool connected = n.name == _link.Wifi, saved = known.Contains(n.name);
            var name = n.name;
            _wifiList.Children.Add(ListRow(Signs.NetSign(new Link(name, Bars: (n.sig + 19) / 20)), name, connected ? "connected" : saved ? $"saved · {n.sig} %" : $"{n.sig} %", connected, () =>
            {
                if (connected) return;
                if (!saved) { Launch("ms-settings:network-wifi"); return; }
                var q = name.Replace("\"", "");
                _ = Task.Run(() => Net.Run("netsh", $"wlan connect name=\"{q}\""));
                _wifiList.Visibility = Visibility.Collapsed;
                Task.Delay(3500).ContinueWith(_ => Dispatcher.Invoke(RefreshNet));
            }, Signs.Waves));
        }
        if (found.Count == 0)
            _wifiList.Children.Add(Note(_wifiRadio?.State is RadioState.Off or RadioState.Disabled ? "Wi-Fi is switched off." : "Windows only shares this list while Location is switched on. The Wi-Fi settings always show every network."));
        _wifiList.Children.Add(ListRow("\uE713", "More Wi-Fi settings", "", false, () => Launch("ms-settings:network-wifi")));
    }

    Border ListRow(string glyph, string text, string right, bool on, Action click, string pale = "")
    {
        var d = new DockPanel { Margin = new Thickness(8, 5, 8, 5) };
        var g = Theme.Glyph(glyph, 13, on ? Accent : Theme.Text);
        var behind = Theme.Glyph(pale == glyph ? "" : pale, 13, on ? Accent : Theme.Text); behind.Opacity = 0.3;   // the waves a weak network does not reach
        var sign = new Grid { Margin = new Thickness(0, 0, 10, 0), Children = { behind, g } };
        var r = new TextBlock { Text = right, FontSize = 10.5, Foreground = Theme.Brush(on ? Accent : Theme.Dim), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(sign, Dock.Left); DockPanel.SetDock(r, Dock.Right);
        d.Children.Add(sign); d.Children.Add(r);
        d.Children.Add(new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Theme.Brush(Theme.Text) });
        var b = new Border { Child = d, CornerRadius = Theme.R(12), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        b.MouseEnter += (o, e) => b.Background = Theme.Brush(Theme.Soft);
        b.MouseLeave += (o, e) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (o, e) => click();
        return b;
    }

    // ------------------------------------------------------------------ media
    async Task RefreshMedia()
    {
        if (_mediaBusy) return;
        _mediaBusy = true;
        try
        {
            _mgr ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var s = _mgr.GetCurrentSession();
            if (s == null) { _media.Visibility = Visibility.Collapsed; return; }
            var props = await s.TryGetMediaPropertiesAsync();
            var pb = s.GetPlaybackInfo();
            _mTitle.Text = string.IsNullOrWhiteSpace(props?.Title) ? "Unknown title" : props!.Title;
            _mArtist.Text = props?.Artist ?? "";
            _mApp.Text = AppLabel(s.SourceAppUserModelId);
            _playGlyph.Text = pb?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ? "\uE769" : "\uE768";
            string key = s.SourceAppUserModelId + "|" + props?.Title + "|" + props?.Artist;
            if (key != _artKey)
            {
                _artKey = key;
                _art.Source = null;
                if (props?.Thumbnail != null)
                {
                    try
                    {
                        using var rs = await props.Thumbnail.OpenReadAsync();
                        var mem = new MemoryStream();
                        await rs.AsStreamForRead().CopyToAsync(mem);
                        mem.Position = 0;
                        var bi = new BitmapImage();
                        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 104; bi.StreamSource = mem; bi.EndInit(); bi.Freeze();
                        _art.Source = bi;
                    }
                    catch (Exception ex) { App.Log("media art: " + ex.Message); }
                }
            }
            _artNote.Visibility = _art.Source == null ? Visibility.Visible : Visibility.Collapsed;
            _media.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { App.Log("media info: " + ex.Message); _media.Visibility = Visibility.Collapsed; }
        finally { _mediaBusy = false; }
    }

    async void Media(Func<GlobalSystemMediaTransportControlsSession, global::Windows.Foundation.IAsyncOperation<bool>> f)
    {
        try
        {
            var s = _mgr?.GetCurrentSession();
            if (s != null) await f(s);
            await Task.Delay(300);
            await RefreshMedia();
        }
        catch (Exception ex) { App.Log("media control: " + ex.Message); }
    }

    static string AppLabel(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "Media";
        var s = id;
        int bang = s.LastIndexOf('!');
        if (bang >= 0) s = s[(bang + 1)..];
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        int dot = s.LastIndexOf('.');
        if (dot >= 0 && dot < s.Length - 1) s = s[(dot + 1)..];
        if (s.Length >= 12 && s.All(Uri.IsHexDigit)) return "Media";
        s = s.ToLowerInvariant() switch { "msedgewebview2" => "Web app", "msedge" => "Edge", "chrome" => "Chrome", "firefox" => "Firefox", "spotify" => "Spotify", "zunemusic" => "Media Player", _ => s };
        return s;
    }

    /// fills the panel with made-up values for the preview pictures; nothing is read from this PC
    internal void Demo(DateTime now, Link? link = null, Signs.Power? battery = null, List<(string, int)>? networks = null)
    {
        ApplyLook();
        _link = link ?? new Link("Blossom House");
        Header(_link, battery);
        if (networks != null) { FillWifi(networks, new(networks.Take(2).Select(n => n.Item1))); _wifiList.Visibility = Visibility.Visible; }
        _wifi.On = true; _wifi.Sub = _link.Wifi!; _bt.On = true; _bt.Sub = "On";
        _spk.ShowLevel(62, "Headphones"); _mic.ShowLevel(80, "Built-in microphone"); _sun.ShowLevel(74); _sun.Visibility = Visibility.Visible;
        _media.Visibility = Visibility.Visible; _mApp.Text = "Music"; _mTitle.Text = "Rainy afternoon"; _mArtist.Text = "The Paper Lanterns";
        _date.Text = now.ToString("dddd d MMMM", System.Globalization.CultureInfo.CurrentCulture);
    }
    // ================================================================== parts
    sealed class Tile : Border
    {
        readonly QuickPanel P;
        readonly TextBlock _g, _l, _sub;
        readonly TextBlock? _chev;
        bool _on, _hover;

        public Tile(QuickPanel p, string glyph, string label, Action click, Action? more)
        {
            P = p;
            Margin = new Thickness(4); Height = 74; BorderThickness = new Thickness(1); Cursor = Cursors.Hand;
            _g = Theme.Glyph(glyph, 16, Theme.Text);
            _g.HorizontalAlignment = HorizontalAlignment.Left;
            _l = new TextBlock { Text = label, FontSize = 11.5, Margin = new Thickness(0, 7, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            _sub = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Visibility = Visibility.Collapsed };
            var sp = new StackPanel { Margin = new Thickness(13, 10, 8, 6) };
            sp.Children.Add(_g); sp.Children.Add(_l); sp.Children.Add(_sub);
            var g = new Grid();
            g.Children.Add(sp);
            if (more != null)
            {
                _chev = Theme.Glyph("\uE76C", 10, Theme.Text);
                var chev = new Border { Width = 28, Height = 30, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = _chev, ToolTip = "More" };
                chev.MouseLeftButtonUp += (o, e) => { e.Handled = true; more(); };
                g.Children.Add(chev);
            }
            Child = g;
            MouseEnter += (o, e) => { _hover = true; Paint(); };
            MouseLeave += (o, e) => { _hover = false; Paint(); };
            MouseLeftButtonUp += (o, e) => click();
        }

        public bool On { get => _on; set { if (_on == value) return; _on = value; Paint(); } }
        public string Sub { set { _sub.Text = value; _sub.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible; } }

        public void Paint()
        {
            CornerRadius = Theme.R(18);
            Background = _on ? Theme.Brush(Theme.Accent) : Theme.Brush(_hover ? Theme.Soft : Theme.Card);
            BorderBrush = _on ? Theme.Brush(Theme.Accent) : Theme.Brush(Theme.Line, _hover ? 1 : 0.5);
            Opacity = _on && _hover ? 0.92 : 1;
            var fg = Theme.Brush(_on ? Theme.OnAccent : Theme.Text);
            _g.Foreground = _on ? fg : Theme.Brush(Theme.Accent);
            _l.Foreground = fg;
            _sub.Foreground = _on ? fg : Theme.Brush(Theme.Dim);
            if (_chev != null) _chev.Foreground = fg;
        }
    }

    internal enum Level { Speaker, Microphone, Light }

    sealed class LevelRow : StackPanel
    {
        readonly QuickPanel P;
        readonly Level L;
        bool Mic => L == Level.Microphone;
        readonly Border _btn;
        readonly TextBlock _icon, _pct, _dev;
        readonly LevelBar _bar;
        bool _muted;

        public LevelRow(QuickPanel p, Level l)
        {
            P = p; L = l;
            _icon = Theme.Glyph(l switch { Level.Speaker => "\uE995", Level.Microphone => "\uE720", _ => "\uE706" }, 15, Theme.Text);
            _btn = new Border { Width = 32, Height = 28, Background = Brushes.Transparent, Child = _icon, ToolTip = l switch { Level.Speaker => "Sound on or off", Level.Microphone => "Microphone on or off", _ => "Brightness" }, Cursor = Cursors.Hand };
            _btn.MouseEnter += (o, e) => _btn.Background = Theme.Brush(Theme.Soft);
            _btn.MouseLeave += (o, e) => _btn.Background = Brushes.Transparent;
            if (l != Level.Light) _btn.MouseLeftButtonUp += (o, e) => { AudioCtl.SetMute(!AudioCtl.GetMute(Mic), Mic); Refresh(); };
            _bar = new LevelBar(p) { Margin = new Thickness(6, 0, 4, 0) };
            _bar.Changed += v =>
            {
                if (l == Level.Light) { Brightness.SetSoon(v); Show(v, false); return; }
                AudioCtl.SetVolume(v, Mic);
                if (!Mic && v > 0 && AudioCtl.GetMute(false)) AudioCtl.SetMute(false);   // moving the slider also switches the sound on
                Show(v, AudioCtl.GetMute(Mic));
            };
            _pct = new TextBlock { Width = 42, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
            DockPanel.SetDock(_btn, Dock.Left); DockPanel.SetDock(_pct, Dock.Right);
            Children.Add(new DockPanel { Children = { _btn, _pct, _bar } });
            _dev = new TextBlock { FontSize = 11, Margin = new Thickness(45, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Cursor = Cursors.Hand, ToolTip = Mic ? "Choose the microphone" : "Choose where the sound plays" };
            _dev.MouseLeftButtonUp += (o, e) => DeviceMenu();
            Children.Add(_dev);
            if (l == Level.Light) _dev.Visibility = Visibility.Collapsed;
        }

        public void Refresh()
        {
            int v = AudioCtl.GetVolume(Mic);
            if (v < 0) { _bar.IsEnabled = false; _pct.Text = ""; _dev.Text = Mic ? "No microphone" : "No speaker"; return; }
            _bar.IsEnabled = true;
            if (!_bar.Dragging) _bar.Value = v;
            Show(v, AudioCtl.GetMute(Mic));
            _dev.Text = AudioCtl.DefaultName(Mic) + "  ▾";
        }

        public void ShowLevel(int v, string? device = null)
        {
            if (!_bar.Dragging) _bar.Value = v;
            Show(v, false);
            if (device != null) _dev.Text = device + "  ▾";
        }

        void Show(int v, bool muted)
        {
            _muted = muted;
            if (L == Level.Speaker) _icon.Text = muted ? "\uE74F" : v == 0 ? "\uE992" : v < 34 ? "\uE993" : v < 67 ? "\uE994" : "\uE995";
            _pct.Text = muted ? "off" : v + " %";
            Paint();
        }
        public void Paint()
        {
            _btn.CornerRadius = Theme.R(14);
            _icon.Foreground = Theme.Brush(_muted ? Theme.Accent : Theme.Text);
            _pct.Foreground = Theme.Brush(_muted ? Theme.Accent : Theme.Dim);
            _dev.Foreground = Theme.Brush(Theme.Dim);
            _bar.Opacity = _muted ? 0.45 : 1;
            _bar.Layout();
        }

        void DeviceMenu()
        {
            var m = Theme.Menu();
            foreach (var d in AudioCtl.Devices(Mic))
            {
                var id = d.Id;
                m.Items.Add(Theme.Item((d.IsDefault ? "●  " : "     ") + d.Name, () => { AudioCtl.SetDefault(id); Refresh(); }));
            }
            if (m.Items.Count == 0) m.Items.Add(Theme.Item("No devices", null, false));
            m.Items.Add(Theme.Sep());
            m.Items.Add(Theme.Item("Sound settings", () => { P.Launch("ms-settings:sound"); }));
            m.PlacementTarget = _dev;
            m.Placement = PlacementMode.Bottom;
            m.IsOpen = true;
        }
    }

    sealed class LevelBar : Grid
    {
        readonly QuickPanel P;
        readonly Border _track = new() { Height = 6, VerticalAlignment = VerticalAlignment.Center };
        readonly Border _fill = new() { Height = 6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        readonly System.Windows.Shapes.Ellipse _knob = new() { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        double _v;
        public bool Dragging;
        public event Action<int>? Changed;

        public LevelBar(QuickPanel p)
        {
            P = p;
            Height = 26; Background = Brushes.Transparent; Cursor = Cursors.Hand;
            Children.Add(_track); Children.Add(_fill); Children.Add(_knob);
            SizeChanged += (o, e) => Layout();
            MouseLeftButtonDown += (o, e) => { Dragging = true; CaptureMouse(); From(e.GetPosition(this).X); e.Handled = true; };
            MouseMove += (o, e) => { if (Dragging) From(e.GetPosition(this).X); };
            MouseLeftButtonUp += (o, e) => { Dragging = false; ReleaseMouseCapture(); };
            LostMouseCapture += (o, e) => Dragging = false;
            MouseWheel += (o, e) => { Set(_v + (e.Delta > 0 ? 2 : -2)); e.Handled = true; };
        }

        public double Value { get => _v; set { _v = Compat.Clamp(value, 0, 100); Layout(); } }

        void From(double x) => Set((x - 7) / Math.Max(1, ActualWidth - 14) * 100);

        void Set(double v)
        {
            v = Math.Round(Compat.Clamp(v, 0, 100));
            if (v == _v) return;
            _v = v;
            Layout();
            Changed?.Invoke((int)v);
        }

        public void Layout()
        {
            double w = Math.Max(0, ActualWidth - 14), x = w * _v / 100;
            _track.Margin = new Thickness(7, 0, 7, 0);
            _track.CornerRadius = new CornerRadius(3);
            _fill.Margin = new Thickness(7, 0, 0, 0);
            _fill.Width = x;
            _fill.CornerRadius = new CornerRadius(3);
            _knob.Margin = new Thickness(x, 0, 0, 0);
            _track.Background = Theme.Brush(Theme.Line, 0.4);
            _fill.Background = Theme.Brush(P.Accent);
            _knob.Fill = Theme.Brush(P.Accent);
            _knob.Stroke = Theme.Brush(Theme.Card);
            _knob.StrokeThickness = 3;
        }
    }
}
