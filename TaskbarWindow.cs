using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using ManagedShell.WindowsTasks;
using ManagedShell.WindowsTray;
using NI = ManagedShell.Interop.NativeMethods;
using TrayIcon = ManagedShell.WindowsTray.NotifyIcon;

namespace KittyTaskbar;

/// The real bar: the window at the screen edge around BarView, fed with the open windows and tray icons.
public class TaskbarWindow : AppBarWindow
{
    readonly ShellManager _sm;
    readonly Settings S;
    readonly BarView V;
    Popup? _overflowPopup;
    readonly ICollectionView _view;
    ICollectionView? _trayView, _hiddenView;
    readonly Dictionary<string, TaskButton> _buttons = new();
    readonly Dictionary<string, long> _firstSeen = new();
    readonly HashSet<ApplicationWindow> _watched = new();
    long _seq;
    readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    GlassBehind? _glass;
    public static bool FadeNext = true;
    bool _faded;

    public TaskbarWindow(ShellManager sm, AppBarScreen screen, Settings s)
        : base(sm.AppBarManager, sm.ExplorerHelper, sm.FullScreenHelper, screen, s.Edge == "Top" ? AppBarEdge.Top : AppBarEdge.Bottom, AppBarMode.Normal, s.BarHeight)
    {
        _sm = sm; S = s;
        Title = "Kitty Taskbar";
        AllowsTransparency = true; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        UseLayoutRounding = true;
        FontFamily = Theme.Ui; Foreground = Theme.Brush(Theme.Text);

        var app = (App)Application.Current;
        V = new BarView(s)
        {
            OnStart = () => app.ToggleLauncher(this), OnStartRight = () => ShellHelper.ShowStartContextMenu(), OnField = () => app.ToggleField(this, V.Field),
            OnOverflow = ToggleOverflow, OnClock = () => ShellHelper.ShowNotificationCenter(), OnCorner = ToggleDesktop,
        };
        V.OnQuick = () => app.ToggleQuick(this, V.Quick);
        var menu = Theme.Menu();
        menu.Items.Add(Theme.Item("Settings", app.ShowSettings));
        menu.Items.Add(Theme.Item("Task Manager", () => ShellHelper.StartTaskManager()));
        menu.Items.Add(Theme.Sep());
        menu.Items.Add(Theme.Item("Back to the Windows taskbar", app.BackToWindows));
        V.Pill.ContextMenu = menu;
        Content = V;

        _view = sm.Tasks.CreateGroupedWindowsCollection();
        ((INotifyCollectionChanged)_view).CollectionChanged += OnTasksChanged;
        _refresh.Tick += (o, e) => { _refresh.Stop(); Refresh(); };
        _clockTimer.Tick += (o, e) =>
        {
            V.SetClock(DateTime.Now);
            if (_glass != null && _faded && IsVisible && V.WantsBlur && !_glass.IsAt(GlassBehind.Under(this, V))) UpdateGlass();   // whatever moved the bar, the glass follows
        };
        _clockTimer.Start();
        S.PropertyChanged += OnSetting;
        Loaded += (o, e) =>
        {
            V.ApplyStyle(); Refresh(); BuildTray();
            if (FadeNext) V.FadeIn(() => { _faded = true; UpdateGlass(); }); else { _faded = true; Dispatcher.BeginInvoke(UpdateGlass, DispatcherPriority.Loaded); }
        };
        V.Pill.SizeChanged += (o, e) => { UpdateTrayHost(); UpdateGlass(); };
        LocationChanged += (o, e) => { UpdateTrayHost(); UpdateGlass(); };
        IsVisibleChanged += (o, e) => UpdateGlass();
        var topmost = DependencyPropertyDescriptor.FromProperty(TopmostProperty, typeof(Window));
        topmost.AddValueChanged(this, OnBarTopmost);
        Closed += (o, e) =>
        {
            S.PropertyChanged -= OnSetting;
            ((INotifyCollectionChanged)_view).CollectionChanged -= OnTasksChanged;
            if (_trayView != null) ((INotifyCollectionChanged)_trayView).CollectionChanged -= OnTrayChanged;
            if (_hiddenView != null) ((INotifyCollectionChanged)_hiddenView).CollectionChanged -= OnTrayChanged;
            topmost.RemoveValueChanged(this, OnBarTopmost);
            _clockTimer.Stop(); _refresh.Stop();
            _preview?.Close(); _glass?.Close(); _glass = null;
            foreach (var w in _watched) w.PropertyChanged -= OnWindowChanged;
            _watched.Clear();
        };
    }

    internal void SetSigns(Signs s) => V.SetSigns(s);
    double ItemHeight => V.ItemHeight;
    bool EdgeTop => AppBarEdge == AppBarEdge.Top;
    PlacementMode PopupSide => EdgeTop ? PlacementMode.Bottom : PlacementMode.Top;
    void OnTasksChanged(object? s, NotifyCollectionChangedEventArgs e) => ScheduleRefresh();

    void OnSetting(object? sender, PropertyChangedEventArgs e)
    {
        if (Settings.LayoutProps.Contains(e.PropertyName ?? "")) return;   // the app rebuilds the bars
        if (e.PropertyName is nameof(Settings.ShowTray) or nameof(Settings.TrayOverflow) or nameof(Settings.PinnedTray)) BuildTray();
        if (e.PropertyName == nameof(Settings.LaunchCounts)) return;
        V.ApplyStyle();
        Refresh();
        Dispatcher.BeginInvoke(UpdateGlass, DispatcherPriority.Loaded);
    }

    // ------------------------------------------------------------------ glass under the pill
    void OnBarTopmost(object? sender, EventArgs e)   // a full-screen app sends the bar down: the glass follows
    {
        if (_glass == null) return;
        _glass.Topmost = Topmost;
        UpdateGlass();
    }

    void UpdateGlass()
    {
        if (!V.WantsBlur || !IsVisible || !IsLoaded || !_faded || V.Pill.ActualWidth <= 0) { _glass?.Off(); return; }
        try
        {
            _glass ??= new GlassBehind(this);
            _glass.Place(GlassBehind.Under(this, V), Theme.Panel);
        }
        catch (Exception ex) { App.Log("glass: " + ex.Message); }
    }

    public static bool Sure(string what) => KittyDialog.Ask($"{what} now?", "Unsaved work in open apps may be lost.", what, "Not now");
    static void ToggleDesktop()
    {
        try
        {
            var t = Type.GetTypeFromProgID("Shell.Application");
            if (t == null) return;
            dynamic shell = Activator.CreateInstance(t)!;
            shell.ToggleDesktop();
        }
        catch (Exception ex) { App.Log("toggle desktop: " + ex.Message); }
    }

    // ------------------------------------------------------------------ tasks
    void ScheduleRefresh() { _refresh.Stop(); _refresh.Start(); }
    void OnWindowChanged(object? sender, PropertyChangedEventArgs e) => ScheduleRefresh();

    /// Apps from the Microsoft Store are known by their address. Many of them (WhatsApp, Spotify, Notepad) run like ordinary
    /// programs, but from a folder that gets a new name with every update: a pin with that path would soon lead nowhere.
    static string? StoreAddress(ApplicationWindow w)
    {
        if (w.IsUWP) return string.IsNullOrEmpty(w.AppUserModelID) ? null : w.AppUserModelID;
        if (w.WinFileName?.Has("\\WindowsApps\\") != true) return null;
        return _addresses.GetValue(w, x => new[] { Native.StoreAddress(x.ProcId ?? 0) ?? "" })[0] is { Length: > 0 } a ? a : null;
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ApplicationWindow, string[]> _addresses = new();

    internal static string? AppName(ApplicationWindow? w) =>
        w == null ? null : StoreAddress(w) is { } a && Pins.NameOf("shell:AppsFolder\\" + a) is { Length: > 0 } n ? n
        : !string.IsNullOrWhiteSpace(w.WinFileDescription) ? w.WinFileDescription : w.Title;

    internal static string KeyOf(ApplicationWindow w)
    {
        if (StoreAddress(w) is { } a) return "aumid:" + a.ToLowerInvariant();
        if (!string.IsNullOrEmpty(w.WinFileName)) return "exe:" + w.WinFileName.ToLowerInvariant();
        return "hwnd:" + w.Handle;
    }

    void Refresh()
    {
        if (!IsLoaded) return;
        var all = _view.SourceCollection.Cast<ApplicationWindow>().ToList();
        foreach (var w in all)
            if (_watched.Add(w)) w.PropertyChanged += OnWindowChanged;
        foreach (var w in _watched.Where(w => !all.Contains(w)).ToList()) { w.PropertyChanged -= OnWindowChanged; _watched.Remove(w); }

        var running = new Dictionary<string, List<ApplicationWindow>>();
        foreach (var w in all.Where(w => w.ShowInTaskbar))
        {
            var k = KeyOf(w);
            var aumid = string.IsNullOrEmpty(w.AppUserModelID) ? null : "app:" + w.AppUserModelID.ToLowerInvariant();
            if (aumid != null && S.Pins.Any(p => p.Key == aumid)) k = aumid;   // pinned from the search by app id
            if (!running.TryGetValue(k, out var list)) running[k] = list = new List<ApplicationWindow>();
            list.Add(w);
            if (!_firstSeen.ContainsKey(k)) _firstSeen[k] = _seq++;
        }

        var order = new List<(string key, Pin? pin)>();
        foreach (var p in S.Pins) order.Add((p.Key, p));
        foreach (var k in SortRunning(running.Keys.Where(k => !S.Pins.Any(p => p.Key == k))))
            order.Add((k, null));

        double ih = ItemHeight;
        var keep = new HashSet<string>();
        int index = 0;
        foreach (var (key, pin) in order)
        {
            keep.Add(key);
            if (!_buttons.TryGetValue(key, out var btn))
            {
                btn = new TaskButton { Key = key };
                WireTask(btn);
                _buttons[key] = btn;
            }
            if (btn.Pin != pin) { btn.Pin = pin; btn.PinIcon = pin != null ? LoadPinIcon(pin) : null; }
            btn.Windows = running.TryGetValue(key, out var ws) ? ws : new List<ApplicationWindow>();
            btn.Update(S, ih, EdgeTop);
            int cur = V.Tasks.Children.IndexOf(btn);
            if (cur != index)
            {
                if (cur >= 0) V.Tasks.Children.RemoveAt(cur);
                V.Tasks.Children.Insert(index, btn);
            }
            index++;
        }
        foreach (var k in _buttons.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            V.Tasks.Children.Remove(_buttons[k]);
            _buttons.Remove(k);
        }
        // when the focused app changes and its button is scrolled out of view, scroll it in
        var act = V.Tasks.Children.OfType<TaskButton>().FirstOrDefault(t => t.IsActive);
        if (act?.Key != _lastActiveKey)
        {
            _lastActiveKey = act?.Key;
            if (act != null) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => act.BringIntoView());
        }
        _preview?.RefreshIfShowing();
    }
    string? _lastActiveKey;

    /// the order she arranged first, new apps behind it as they were opened
    IEnumerable<string> SortRunning(IEnumerable<string> keys) =>
        keys.OrderBy(k => S.TaskOrder.IndexOf(k) is var i && i >= 0 ? i : int.MaxValue).ThenBy(k => _firstSeen[k]);

    void MoveTask(TaskButton b, int dir)
    {
        var free = V.Tasks.Children.OfType<TaskButton>().Where(t => t.Pin == null).Select(t => t.Key).ToList();
        int i = free.IndexOf(b.Key), j = i + dir;
        if (i < 0 || j < 0 || j >= free.Count) return;
        (free[i], free[j]) = (free[j], free[i]);
        S.TaskOrder = free.Concat(S.TaskOrder.Where(k => !free.Contains(k))).Take(200).ToList();
        S.Changed(nameof(Settings.TaskOrder));
    }
    ThumbPreview? _preview;
    ThumbPreview Preview => _preview ??= new ThumbPreview(this, S);

    void WireTask(TaskButton b)
    {
        b.PreviewMouseLeftButtonDown += (o, e) => b.WasActive = b.IsActive;
        b.MouseLeftButtonUp += (o, e) => { e.Handled = true; OnTaskClick(b); };
        b.MouseUp += (o, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; _preview?.HideNow(); LaunchNew(b); } };
        b.MouseRightButtonUp += (o, e) => { e.Handled = true; _preview?.HideNow(); TaskMenu(b); };
        b.MouseEnter += (o, e) => { if (S.ShowPreviews && b.Windows.Count > 0) Preview.HoverEnter(b, EdgeTop); else _preview?.HoverEnter(b, EdgeTop); };
        b.MouseLeave += (o, e) => _preview?.HoverLeave();
    }

    void OnTaskClick(TaskButton b)
    {
        var wins = b.Windows;
        if (wins.Count == 0) { _preview?.HideNow(); if (b.Pin != null) Launch(b.Pin.Launch); return; }
        if (wins.Count > 1 && S.ShowPreviews)
        {
            // several windows: the click opens (or closes) the previews right away, pick one there
            if (_preview?.Target == b) _preview.HideNow(); else Preview.ShowNow(b, EdgeTop);
            return;
        }
        _preview?.HideNow();
        if (wins.Count == 1)
        {
            var w = wins[0];
            if (b.WasActive && !w.IsMinimized) w.Minimize(); else w.BringToFront();
            return;
        }
        var m = Theme.Menu();
        foreach (var w in wins)
        {
            var win = w;
            var icon = new Image { Source = w.Icon, Width = 16, Height = 16 };
            var title = w.Title.Length > 60 ? w.Title[..60] + "..." : w.Title;
            m.Items.Add(Theme.Item(title, () => win.BringToFront(), true, icon));
        }
        m.PlacementTarget = b;
        m.Placement = PopupSide;
        m.IsOpen = true;
    }

    void TaskMenu(TaskButton b)
    {
        var m = Theme.Menu();
        string name = b.Pin?.Name ?? AppName(b.Windows.FirstOrDefault()) ?? b.DisplayName;
        m.Items.Add(Theme.Item(string.IsNullOrEmpty(name) ? "App" : name, null, false));
        m.Items.Add(Theme.Sep());
        string? launch = b.Pin?.Launch ?? LaunchTarget(b.Windows.FirstOrDefault());
        if (launch != null) m.Items.Add(Theme.Item("Open new window", () => Launch(launch)));
        if (b.Pin != null)
            m.Items.Add(Theme.Item("Unpin from taskbar", () => { S.Pins.RemoveAll(p => p.Key == b.Key); S.Changed(nameof(Settings.Pins)); }));
        else if (b.Windows.Count > 0 && launch != null)
            m.Items.Add(Theme.Item("Pin to taskbar", () => { S.Pins.Add(MakePin(b.Windows[0], launch)); S.Changed(nameof(Settings.Pins)); }));
        if (b.Pin != null)
        {
            int i = S.Pins.IndexOf(b.Pin);
            if (i > 0) m.Items.Add(Theme.Item("Move left", () => { S.Pins.RemoveAt(i); S.Pins.Insert(i - 1, b.Pin); S.Changed(nameof(Settings.Pins)); }));
            if (i >= 0 && i < S.Pins.Count - 1) m.Items.Add(Theme.Item("Move right", () => { S.Pins.RemoveAt(i); S.Pins.Insert(i + 1, b.Pin); S.Changed(nameof(Settings.Pins)); }));
        }
        else
        {
            var unpinned = V.Tasks.Children.OfType<TaskButton>().Where(t => t.Pin == null).ToList();
            int i = unpinned.IndexOf(b);
            if (i > 0) m.Items.Add(Theme.Item("Move left", () => MoveTask(b, -1)));
            if (i >= 0 && i < unpinned.Count - 1) m.Items.Add(Theme.Item("Move right", () => MoveTask(b, +1)));
        }
        if (b.Windows.Count > 0)
        {
            m.Items.Add(Theme.Sep());
            var ws = b.Windows.ToList();
            m.Items.Add(Theme.Item(ws.Count == 1 ? "Close window" : $"Close all {ws.Count} windows", () => { foreach (var w in ws) w.Close(); }));
        }
        m.PlacementTarget = b;
        m.Placement = PopupSide;
        m.IsOpen = true;
    }

    internal static string? LaunchTarget(ApplicationWindow? w)
    {
        if (w == null) return null;
        if (StoreAddress(w) is { } a) return "shell:AppsFolder\\" + a;
        return string.IsNullOrEmpty(w.WinFileName) ? null : w.WinFileName;
    }

    void LaunchNew(TaskButton b)
    {
        var t = b.Pin?.Launch ?? LaunchTarget(b.Windows.FirstOrDefault());
        if (t != null) Launch(t);
    }

    /// web pages open in her own default browser
    public static void OpenWeb(string url)
    {
        if (!url.StartsWith("https://") && !url.StartsWith("http://")) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { App.Log("web page: " + ex.Message); }
    }

    public static void Launch(string target)
    {
        try
        {
            // through Explorer, so apps start as the normal (non-admin) user even if the bar is elevated
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + target + "\"") { UseShellExecute = false });
        }
        catch (Exception ex) { App.Log("launch failed: " + target + " " + ex.Message); }
    }

    internal static Pin MakePin(ApplicationWindow w, string launch)
    {
        var pin = new Pin
        {
            Key = KeyOf(w), Launch = launch, Name = AppName(w) ?? "",
        };
        try
        {
            if (w.Icon is BitmapSource bs)
            {
                var dir = Path.Combine(Settings.Dir, "icons");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, Compat.ShortHash(pin.Key) + ".png");
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bs));
                using var fs = File.Create(file);
                enc.Save(fs);
                pin.IconFile = file;
            }
        }
        catch (Exception ex) { App.Log("pin icon: " + ex.Message); }
        return pin;
    }

    internal static ImageSource? LoadPinIcon(Pin p)
    {
        try
        {
            if (p.IconFile != null && File.Exists(p.IconFile))
            {
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(p.IconFile); bi.EndInit(); bi.Freeze();
                return bi;
            }
            return SearchIndex.Picture(p.Launch) ?? (File.Exists(p.Launch) ? IconImageConverter.GetImageFromAssociatedIcon(p.Launch, IconSize.Large) : null);
        }
        catch { }
        return null;
    }

    // ------------------------------------------------------------------ tray
    void BuildTray()
    {
        if (_trayView != null) ((INotifyCollectionChanged)_trayView).CollectionChanged -= OnTrayChanged;
        if (_hiddenView != null) ((INotifyCollectionChanged)_hiddenView).CollectionChanged -= OnTrayChanged;
        var na = _sm.NotificationArea;
        _trayView = S.TrayOverflow ? na.PinnedIcons : na.AllIcons;
        _hiddenView = S.TrayOverflow ? na.UnpinnedIcons : null;
        ((INotifyCollectionChanged)_trayView).CollectionChanged += OnTrayChanged;
        if (_hiddenView != null) ((INotifyCollectionChanged)_hiddenView).CollectionChanged += OnTrayChanged;
        FillTray();
    }
    void OnTrayChanged(object? s, NotifyCollectionChangedEventArgs e) => Dispatcher.BeginInvoke(FillTray);

    void FillTray()
    {
        V.Tray.Children.Clear();
        if (_trayView == null) return;
        foreach (var icon in _trayView.Cast<TrayIcon>().Where(i => !i.IsHidden)) V.Tray.Children.Add(TrayElement(icon));
        V.ShowArrow(_hiddenView != null && _hiddenView.Cast<TrayIcon>().Any(i => !i.IsHidden));
        if (_overflowPopup?.Child is Border pb && pb.Child is WrapPanel wp)
        {
            wp.Children.Clear();
            if (_hiddenView != null) foreach (var icon in _hiddenView.Cast<TrayIcon>().Where(i => !i.IsHidden)) wp.Children.Add(TrayElement(icon));
        }
    }

    FrameworkElement TrayElement(TrayIcon icon)
    {
        var img = new Image { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        img.SetBinding(Image.SourceProperty, new Binding(nameof(TrayIcon.Icon)) { Source = icon });
        var b = new Border
        {
            Child = img, Background = Brushes.Transparent, CornerRadius = Theme.R(9),
            Width = 30, Height = Math.Min(ItemHeight, 32), Margin = new Thickness(0),
        };
        b.SetBinding(ToolTipProperty, new Binding(nameof(TrayIcon.Title)) { Source = icon });
        uint Pos() => MouseHelper.GetCursorPositionParam();
        b.MouseEnter += (o, e) =>
        {
            b.Background = Theme.Brush(Theme.Soft);
            try
            {
                var src = PresentationSource.FromVisual(b);
                if (src?.CompositionTarget != null)
                {
                    var loc = b.PointToScreen(new Point(0, 0));
                    var sc = src.CompositionTarget.TransformToDevice.M11;
                    icon.Placement = new NI.Rect((int)loc.X, (int)loc.Y, (int)(loc.X + b.ActualWidth * sc), (int)(loc.Y + b.ActualHeight * sc));
                }
            }
            catch { }
            icon.IconMouseEnter(Pos());
        };
        b.MouseLeave += (o, e) => { b.Background = Brushes.Transparent; icon.IconMouseLeave(Pos()); };
        b.MouseMove += (o, e) => icon.IconMouseMove(Pos());
        b.MouseDown += (o, e) => { e.Handled = true; icon.IconMouseDown(e.ChangedButton, Pos(), (int)Native.GetDoubleClickTime()); };
        b.MouseUp += (o, e) => { e.Handled = true; icon.IconMouseUp(e.ChangedButton, Pos(), (int)Native.GetDoubleClickTime()); };
        return b;
    }

    DateTime _overflowClosed;
    void ToggleOverflow()
    {
        if (DateTime.Now - _overflowClosed < TimeSpan.FromMilliseconds(300)) return;   // this click just closed it
        if (_overflowPopup == null)
        {
            _overflowPopup = new Popup
            {
                StaysOpen = false, AllowsTransparency = true, PlacementTarget = V.Overflow,
                Child = new Border
                {
                    Background = Theme.Brush(Theme.Panel),
                    BorderBrush = Theme.Brush(Theme.Line, 0.8), BorderThickness = new Thickness(1),
                    CornerRadius = Theme.R(16), Padding = new Thickness(8),
                    Child = new WrapPanel { MaxWidth = 5 * 30 },
                },
            };
            _overflowPopup.Closed += (o, e) => _overflowClosed = DateTime.Now;
        }
        _overflowPopup.Placement = PopupSide;
        FillTray();
        _overflowPopup.IsOpen = !_overflowPopup.IsOpen;
    }

    void UpdateTrayHost()
    {
        if (Handle == IntPtr.Zero || !Screen.Primary) return;
        try
        {
            var r = WindowRect;
            _sm.NotificationArea.SetTrayHostSizeData(new TrayHostSizeData
            {
                edge = (NI.ABEdge)(int)AppBarEdge,
                rc = new NI.Rect((int)r.Left, (int)r.Top, (int)r.Right, (int)r.Bottom),
            });
        }
        catch (Exception ex) { App.Log("tray host: " + ex.Message); }
    }
}
