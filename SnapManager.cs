using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace KittyTaskbar;

/// Window helper: while a window is dragged by its title bar, the zones of the screen's layout appear;
/// dropping the window on a zone sizes it to that zone. Ctrl spans several zones, Shift hides the zones
/// (or shows them, in "Hold Shift" mode). A snapped window gets its old size back when dragged out.
internal class SnapManager
{
    public record Monitor(string Device, RECT Bounds, RECT Work, bool Primary);

    readonly Settings S;
    IntPtr _hook;
    static WinEventProc? _proc;   // kept alive for the native hook
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(20) };
    readonly Dictionary<string, ZoneOverlay> _overlays = new();
    readonly Dictionary<IntPtr, (int w, int h, RECT snapped)> _restore = new();
    IntPtr _win;
    RECT _start;
    POINT _startCursor;
    bool _startMax, _active;
    ZoneOverlay? _shown;
    int _anchor = -1;
    RECT? _target;
    bool _loggedFail;
    // snap bar (drag to the top centre): pick a layout and a zone in one move
    readonly Dictionary<string, SnapBar> _bars = new();
    SnapBar? _barShown;
    bool _barOpen;
    Monitor? _barMon;
    string? _barLayout, _barDevice;

    public SnapManager(Settings s)
    {
        S = s;
        _timer.Tick += (o, e) => Track();
    }

    public void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _proc = OnEvent;
        _hook = SetWinEventHook(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (_hook == IntPtr.Zero) App.Log("snap: win event hook failed");
    }

    public void Stop()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        Cancel();
        foreach (var o in _overlays.Values) o.Close();
        _overlays.Clear();
        foreach (var b in _bars.Values) b.Close();
        _bars.Clear();
    }

    void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || hwnd == IntPtr.Zero) return;
        try
        {
            if (ev == EVENT_SYSTEM_MOVESIZESTART) Begin(hwnd);
            else if (ev == EVENT_SYSTEM_MOVESIZEEND && hwnd == _win) End();
        }
        catch (Exception ex) { App.Log("snap: " + ex.Message); Cancel(); }
    }

    // ---------------------------------------------------------------- drag
    // diagnostics: create %APPDATA%\KittyTaskbar\snapdebug to log every drag decision
    static readonly bool Debug = File.Exists(Path.Combine(Settings.Dir, "snapdebug"));
    static void Dbg(string m) { if (Debug) App.Log("snap debug: " + m); }

    void Begin(IntPtr hwnd)
    {
        Cancel();
        if (!S.SnapEnabled) return;
        long style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        if ((style & WS_CHILD) != 0 || (style & WS_THICKFRAME) == 0) { Dbg($"start {hwnd} skipped, style {style:X}"); return; }   // only resizable top-level windows
        // resize vs move: a hit test here would see where the cursor is now, not where it was pressed,
        // so a fast upward drag looked like a top-border resize. Track() cancels when the size changes instead.
        GetCursorPos(out var p);
        Dbg($"start {hwnd}");
        GetWindowRect(hwnd, out _start);
        _startMax = IsZoomed(hwnd);
        _startCursor = p;
        _win = hwnd;
        _active = false;
        _anchor = -1;
        _target = null;
        _timer.Start();
    }

    void Track()
    {
        if (_win == IntPtr.Zero || !IsWindow(_win)) { Cancel(); return; }
        GetCursorPos(out var p);
        GetWindowRect(_win, out var cur);
        if (!_startMax && (Math.Abs(cur.Width - _start.Width) > 2 || Math.Abs(cur.Height - _start.Height) > 2)) { Dbg($"cancel: size {_start.Width}x{_start.Height} -> {cur.Width}x{cur.Height}"); Cancel(); return; }   // the app resizes itself: not a move
        if (!_active)
        {
            if (Math.Abs(p.x - _startCursor.x) + Math.Abs(p.y - _startCursor.y) < 10) return;
            _active = true;
        }
        bool shift = (GetAsyncKeyState(0x10) & 0x8000) != 0, ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0;
        bool show = S.SnapShow == "Hold Shift" ? shift : !shift;
        var mon = MonitorAt(p);
        if (!show || mon == null) { HideOverlay(); HideBar(); _target = null; _anchor = -1; return; }
        // while the bar is open it stays on its screen, even if the cursor slips onto a screen above
        if (S.SnapBar && TrackBar(_barOpen && _barMon != null ? _barMon : mon, p)) return;

        var zones = ZoneRects(mon);
        if (zones.Count == 0) { HideOverlay(); _target = null; return; }
        int idx = ZoneAt(zones, p);
        var hi = new HashSet<int>();
        RECT target;
        if (ctrl)
        {
            if (_anchor < 0 || _anchor >= zones.Count) _anchor = idx;
            var u = Union(zones[_anchor], zones[idx]);
            for (int i = 0; i < zones.Count; i++) if (Intersects(zones[i], u)) hi.Add(i);
            target = hi.Select(i => zones[i]).Aggregate(Union);
        }
        else { _anchor = -1; hi.Add(idx); target = zones[idx]; }
        _target = target;

        if (!_overlays.TryGetValue(mon.Device, out var ov) || !ov.IsLoaded) _overlays[mon.Device] = ov = new ZoneOverlay();
        if (_shown != null && _shown != ov) _shown.Hide();
        _shown = ov;
        ov.ShowZones(mon.Work, zones, hi, S);
    }

    void End()
    {
        var hwnd = _win;
        Dbg($"end {hwnd} active {_active} target {(_target.HasValue ? $"{_target.Value.left},{_target.Value.top},{_target.Value.right},{_target.Value.bottom}" : "none")}");
        var target = _active ? _target : null;
        bool moved = _active;
        string? barLayout = _barLayout, barDevice = _barDevice;
        Cancel();
        if (hwnd == IntPtr.Zero || !moved) return;
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (target != null) SnapTo(hwnd, target.Value);
                else RestoreSize(hwnd);
                if (target != null && barLayout != null && barDevice != null && S.SnapBarSwitches)
                {
                    S.MonitorLayouts[barDevice] = barLayout;   // the bar's choice becomes this screen's layout
                    S.Changed(nameof(Settings.MonitorLayouts));
                }
            }
            catch (Exception ex) { App.Log("snap apply: " + ex.Message); }
        });
    }

    void Cancel()
    {
        _timer.Stop();
        _win = IntPtr.Zero;
        _active = false;
        _target = null;
        _anchor = -1;
        HideOverlay();
        HideBar();
    }

    void HideOverlay() { _shown?.Hide(); _shown = null; }
    void HideBar() { _barShown?.HideBar(); _barShown = null; _barOpen = false; _barMon = null; _barLayout = null; _barDevice = null; }

    // ---------------------------------------------------------------- snap bar
    public record BarGeo(RECT Panel, List<RECT> Thumbs, List<List<RECT>> Zones, List<SnapLayout> Layouts);

    List<SnapLayout> BarLayouts()
    {
        var list = S.BarLayouts.Select(n => S.Layouts.FirstOrDefault(l => l.Name == n)).Where(l => l != null).Cast<SnapLayout>().Take(5).ToList();
        return list.Count > 0 ? list : S.Layouts.Take(5).ToList();
    }

    static BarGeo BarGeometry(Monitor mon, List<SnapLayout> layouts)
    {
        const int tw = 150, pad = 12, head = 30, name = 24;
        var w = mon.Work;
        int th = (int)Math.Round(tw * w.Height / (double)Math.Max(1, w.Width));
        int width = layouts.Count * tw + (layouts.Count + 1) * pad, height = head + th + name + 4;
        int cx = (mon.Bounds.left + mon.Bounds.right) / 2;
        var panel = new RECT { left = cx - width / 2, top = w.top + 10, right = cx - width / 2 + width, bottom = w.top + 10 + height };
        var thumbs = new List<RECT>();
        var zones = new List<List<RECT>>();
        for (int i = 0; i < layouts.Count; i++)
        {
            var t = new RECT { left = panel.left + pad + i * (tw + pad), top = panel.top + head, right = panel.left + pad + i * (tw + pad) + tw, bottom = panel.top + head + th };
            thumbs.Add(t);
            zones.Add(SnapLayouts.Zones(layouts[i].Root).Select(z => new RECT
            {
                left = (int)Math.Round(t.left + z.X * tw + 2), top = (int)Math.Round(t.top + z.Y * th + 2),
                right = (int)Math.Round(t.left + (z.X + z.Width) * tw - 2), bottom = (int)Math.Round(t.top + (z.Y + z.Height) * th - 2),
            }).ToList());
        }
        return new BarGeo(panel, thumbs, zones, layouts);
    }

    /// true while the bar is open and owns the drag
    bool TrackBar(Monitor mon, POINT p)
    {
        var layouts = BarLayouts();
        if (layouts.Count == 0) return false;
        var geo = BarGeometry(mon, layouts);
        int cx = (mon.Bounds.left + mon.Bounds.right) / 2;
        if (!_barOpen)
        {
            // opens when the cursor reaches the top edge near the centre, like Windows 11's snap bar
            if (p.y < mon.Bounds.top || p.y > mon.Bounds.top + 30 || Math.Abs(p.x - cx) > geo.Panel.Width / 2 + 40) return false;
            _barOpen = true;
            _barMon = mon;
        }
        else if (!Contains(Inflate(geo.Panel, 60), p)) { HideBar(); return false; }

        int li = -1, zi = -1;
        for (int i = 0; i < geo.Thumbs.Count; i++)
            if (Contains(Inflate(geo.Thumbs[i], 6), p)) { li = i; zi = ZoneAt(geo.Zones[i], p); break; }

        if (!_bars.TryGetValue(mon.Device, out var bar) || !bar.IsLoaded) _bars[mon.Device] = bar = new SnapBar();
        if (_barShown != null && _barShown != bar) _barShown.HideBar();
        _barShown = bar;
        _barDevice = mon.Device;
        string current = SnapLayouts.For(S, mon.Device).Name;
        bar.ShowBar(geo, li, zi, current, S);

        if (li >= 0)
        {
            var zones = ZoneRects(mon, layouts[li]);
            _target = zones[zi];
            _barLayout = layouts[li].Name;
            if (!_overlays.TryGetValue(mon.Device, out var ov) || !ov.IsLoaded) _overlays[mon.Device] = ov = new ZoneOverlay();
            if (_shown != null && _shown != ov) _shown.Hide();
            _shown = ov;
            ov.ShowZones(mon.Work, zones, new HashSet<int> { zi }, S);
        }
        else { _target = null; _barLayout = null; HideOverlay(); }
        return true;
    }

    static bool Contains(RECT r, POINT p) => p.x >= r.left && p.x < r.right && p.y >= r.top && p.y < r.bottom;
    static RECT Inflate(RECT r, int d) => new() { left = r.left - d, top = r.top - d, right = r.right + d, bottom = r.bottom + d };

    // ---------------------------------------------------------------- placing
    void SnapTo(IntPtr hwnd, RECT zone)
    {
        if (IsZoomed(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        GetWindowRect(hwnd, out var win);
        if (!_restore.ContainsKey(hwnd)) _restore[hwnd] = (win.Width, win.Height, default);
        var m = FrameMargins(hwnd, win);
        int x = zone.left - m.left, y = zone.top - m.top;
        int w = zone.Width + m.left + m.right, h = zone.Height + m.top + m.bottom;
        bool ok = SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
        if (ok) SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);   // again, for apps that rescale on a monitor change
        if (!ok && !_loggedFail) { _loggedFail = true; App.Log("snap: could not move a window (it may run as admin)"); }
        GetWindowRect(hwnd, out var after);
        var e = _restore[hwnd];
        _restore[hwnd] = (e.w, e.h, after);
        foreach (var dead in _restore.Keys.Where(k => !IsWindow(k)).ToList()) _restore.Remove(dead);
    }

    /// dragged out of a zone: give the window the size it had before it was snapped
    void RestoreSize(IntPtr hwnd)
    {
        if (!_restore.TryGetValue(hwnd, out var e)) return;
        _restore.Remove(hwnd);
        GetWindowRect(hwnd, out var cur);
        if (Math.Abs(cur.Width - e.snapped.Width) > 2 || Math.Abs(cur.Height - e.snapped.Height) > 2) return;   // resized by hand since
        GetCursorPos(out var p);
        double rel = cur.Width > 0 ? (p.x - cur.left) / (double)cur.Width : 0.5;
        int x = p.x - (int)(e.w * rel);
        SetWindowPos(hwnd, IntPtr.Zero, x, cur.top, e.w, e.h, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    static RECT FrameMargins(IntPtr hwnd, RECT win)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT ext, Marshal.SizeOf<RECT>()) != 0) return default;
        return new RECT { left = ext.left - win.left, top = ext.top - win.top, right = win.right - ext.right, bottom = win.bottom - ext.bottom };
    }

    // ---------------------------------------------------------------- zones
    List<RECT> ZoneRects(Monitor mon, SnapLayout? layout = null)
    {
        layout ??= SnapLayouts.For(S, mon.Device);
        int g = (int)Math.Round(S.SnapGap);
        double half = g / 2.0;
        var w = mon.Work;
        double ox = w.left + half, oy = w.top + half, ww = w.Width - g, wh = w.Height - g;
        return SnapLayouts.Zones(layout.Root).Select(z => new RECT
        {
            left = (int)Math.Round(ox + z.X * ww + half), top = (int)Math.Round(oy + z.Y * wh + half),
            right = (int)Math.Round(ox + (z.X + z.Width) * ww - half), bottom = (int)Math.Round(oy + (z.Y + z.Height) * wh - half),
        }).ToList();
    }

    static int ZoneAt(List<RECT> zones, POINT p)
    {
        int best = 0; double bestD = double.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            var z = zones[i];
            double dx = Math.Max(0, Math.Max(z.left - p.x, p.x - z.right)), dy = Math.Max(0, Math.Max(z.top - p.y, p.y - z.bottom));
            double d = dx * dx + dy * dy;
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    static RECT Union(RECT a, RECT b) => new() { left = Math.Min(a.left, b.left), top = Math.Min(a.top, b.top), right = Math.Max(a.right, b.right), bottom = Math.Max(a.bottom, b.bottom) };
    static bool Intersects(RECT a, RECT b) => a.left < b.right && b.left < a.right && a.top < b.bottom && b.top < a.bottom;

    // ---------------------------------------------------------------- monitors
    public static List<Monitor> Monitors()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, dc, r, d) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(h, ref mi)) list.Add(new Monitor(mi.szDevice, mi.rcMonitor, mi.rcWork, (mi.dwFlags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        return list.OrderByDescending(m => m.Primary).ThenBy(m => m.Bounds.left).ToList();
    }

    static Monitor? MonitorAt(POINT p)
    {
        var h = MonitorFromPoint(p, 2);
        var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        return GetMonitorInfo(h, ref mi) ? new Monitor(mi.szDevice, mi.rcMonitor, mi.rcWork, (mi.dwFlags & 1) != 0) : null;
    }

    // ---------------------------------------------------------------- Windows' own drag snap
    public static int GetWindowsDragSnap() { int v = 1; SystemParametersInfo(SPI_GETDOCKMOVING, 0, ref v, 0); return v; }
    public static void SetWindowsDragSnap(bool on)
    {
        if ((GetWindowsDragSnap() != 0) == on) return;
        // no SPIF_SENDCHANGE: that broadcast waits on every window and one hung app blocks it forever
        SystemParametersInfoSet(SPI_SETDOCKMOVING, on ? 1u : 0u, IntPtr.Zero, 0);   // this session only: a reboot never keeps Windows snap off
        SendNotifyMessage((IntPtr)0xFFFF, 0x001A, (IntPtr)SPI_SETDOCKMOVING, IntPtr.Zero);   // tell apps without waiting
        App.Log("Windows drag snap " + (on ? "on" : "off"));
    }

    // ---------------------------------------------------------------- native
    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    delegate bool MonitorEnumProc(IntPtr h, IntPtr dc, IntPtr r, IntPtr d);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int left, top, right, bottom;
        public readonly int Width => right - left;
        public readonly int Height => bottom - top;
    }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }

    const uint EVENT_SYSTEM_MOVESIZESTART = 0x000A, EVENT_SYSTEM_MOVESIZEEND = 0x000B, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    const int GWL_STYLE = -16, SW_RESTORE = 9, DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    const long WS_CHILD = 0x40000000, WS_THICKFRAME = 0x00040000;
    const uint WM_NCHITTEST = 0x84, SMTO_ABORTIFHUNG = 2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    const uint SPI_GETDOCKMOVING = 0x0090, SPI_SETDOCKMOVING = 0x0091, SPIF_UPDATEINIFILE = 1, SPIF_SENDCHANGE = 2;

    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern bool SendNotifyMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFOEX mi);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT value, int size);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint winIni);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SystemParametersInfoSet(uint action, uint param, IntPtr value, uint winIni);
}

/// Click-through window over one screen's work area that draws the zones while a window is dragged.
internal class ZoneOverlay : Window
{
    readonly Canvas _canvas = new();
    readonly List<(Border box, TextBlock num)> _boxes = new();
    string _key = "";
    IntPtr _hwnd;

    public ZoneOverlay()
    {
        Title = "Kitty Taskbar places";
        AllowsTransparency = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        Content = _canvas;
        SourceInitialized += (o, e) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = GetWindowLongPtr(_hwnd, -20).ToInt64();
            SetWindowLongPtr(_hwnd, -20, (IntPtr)(ex | 0x20 | 0x80000 | 0x80 | 0x08000000));   // transparent, layered, tool window, no activate
        };
        new WindowInteropHelper(this).EnsureHandle();
    }

    public void ShowZones(SnapManager.RECT work, List<SnapManager.RECT> zones, HashSet<int> hi, Settings s)
    {
        double sc = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        var line = Theme.Line;
        var accent = Theme.Accent;
        string key = work.left + "," + work.top + "," + work.Width + "," + work.Height + "|" + string.Join(";", zones.Select(z => $"{z.left},{z.top},{z.right},{z.bottom}"));
        if (key != _key)
        {
            _key = key;
            _canvas.Children.Clear();
            _boxes.Clear();
            Width = work.Width / sc; Height = work.Height / sc;
            _canvas.Width = Width; _canvas.Height = Height;
            for (int i = 0; i < zones.Count; i++)
            {
                var z = zones[i];
                var num = new TextBlock
                {
                    Text = (i + 1).ToString(), FontFamily = Theme.Ui, FontSize = Compat.Clamp(Math.Min(z.Width, z.Height) / sc / 6, 18, 64),
                    FontWeight = FontWeights.Light, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                };
                var box = new Border
                {
                    Width = z.Width / sc, Height = z.Height / sc, CornerRadius = Theme.R(12), BorderThickness = new Thickness(2), Child = num,
                };
                Canvas.SetLeft(box, (z.left - work.left) / sc);
                Canvas.SetTop(box, (z.top - work.top) / sc);
                _canvas.Children.Add(box);
                _boxes.Add((box, num));
            }
        }
        for (int i = 0; i < _boxes.Count; i++)
        {
            bool on = hi.Contains(i);
            var (box, num) = _boxes[i];
            box.Background = on ? Theme.Brush(accent, 0.24) : Theme.Brush(Theme.Panel, 0.35);
            box.BorderBrush = on ? Theme.Brush(accent, 0.95) : Theme.Brush(line, 0.55);
            num.Foreground = on ? Theme.Brush(accent, 1) : Theme.Brush(Theme.Text, 0.55);
        }
        if (!IsVisible) Show();
        SetWindowPos(_hwnd, (IntPtr)(-1), work.left, work.top, work.Width, work.Height, 0x10);
    }

    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
