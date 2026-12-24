#if KITTY_TEST
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;

namespace KittyTaskbar;

/// Opens every window of the program for real, on a Windows desktop of its own that nobody sees, and lets the quick
/// panel read volume, network and music through the real Windows services. Nothing is clicked that changes anything,
/// no key is sent, and there is no bar: a plain window plays its place.
internal static partial class Checks
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO { public int cb; public string? r1, desktop, title; public int x, y, w, h, cw, ch, fill, flags; public short show, r2; public IntPtr r3, i, o, e; }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr process, thread; public int pid, tid; }
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateDesktop(string name, IntPtr dev, IntPtr mode, int flags, uint access, IntPtr sa);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int what, StringBuilder s, int bytes, out int need);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateProcess(string? app, StringBuilder cmd, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct GUITHREADINFO { public int cb, flags; public IntPtr active, focus, capture, menu, move, caret; public int l, t, r, b; }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO i);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, ref Room.Box l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr SetActiveWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);

    public static string DesktopName { get { var s = new StringBuilder(200); GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, s, 400, out _); return s.ToString(); } }

    /// runs this program on an invisible desktop and gives back its exit code (-99: it never ended)
    static int Unseen(int seconds, params string[] args) => UnseenExe(Compat.MyExe, seconds, args);
    static int UnseenExe(string exe, int seconds, params string[] args)
    {
        string name = "KittyCheck" + Compat.MyId;
        var desk = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        if (desk == IntPtr.Zero) throw new InvalidOperationException("no invisible desktop, error " + Marshal.GetLastWin32Error());
        try
        {
            var si = new STARTUPINFO { cb = Marshal.SizeOf(typeof(STARTUPINFO)), desktop = name };
            var cmd = new StringBuilder(string.Join(" ", new[] { exe }.Concat(args).Select(Compat.Quote)));
            if (!CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, Path.GetTempPath(), ref si, out var pi)) throw new InvalidOperationException("no process, error " + Marshal.GetLastWin32Error());
            using var p = Process.GetProcessById(pi.pid);
            _ = p.Handle;
            CloseHandle(pi.thread); CloseHandle(pi.process);
            if (p.WaitForExit(seconds * 1000)) return p.ExitCode;
            p.Kill();
            return -99;
        }
        finally { CloseDesktop(desk); }
    }

    static void RealWindows()
    {
        string home = Path.Combine(_dir, "windows");
        Directory.CreateDirectory(home);
        int code = Unseen(120, "--windows", home, "--home", home);
        var lines = ReadIn(home, "windows.txt");
        foreach (var l in lines.Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0))
            Is(l.Substring(2), l[0] == '+');
        Is("the program on the invisible desktop came to its end", code == 0 && lines.Has("everything closed"), "exit " + code + "\n" + ReadIn(home, "taskbar.log"));
        var log = string.Join("; ", ReadIn(home, "taskbar.log").Split((char)10).Where(x => !x.Has("app icons loaded"))).Trim(' ', ';', (char)13);
        Is("nothing went wrong unnoticed (its log is empty)", log.Length == 0, log);
    }

    // ------------------------------------------------------------------ the other side: runs on the invisible desktop
    static void Pump(double seconds)
    {
        var f = new DispatcherFrame();
        var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (s, e) => { t.Stop(); f.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(f);
    }

    static IEnumerable<T> Under<T>(DependencyObject? o) where T : DependencyObject
    {
        if (o == null) yield break;
        if (o is T t) yield return t;
        int n = o is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetChildrenCount(o) : 0;
        for (int i = 0; i < n; i++) foreach (var x in Under<T>(System.Windows.Media.VisualTreeHelper.GetChild(o, i))) yield return x;
    }
    static bool Reads(DependencyObject o, string words) => Under<TextBlock>(o).Any(t => t.IsVisible && t.Text.Has(words));

    public static int Windows(string dir)
    {
        if (!DesktopName.StartsWith("KittyCheck")) return 7;   // never on a desktop somebody looks at
        var sb = new StringBuilder();
        void Do(string what, Func<bool> f, Func<string>? more = null)
        {
            bool ok = false; string bad = "";
            try { ok = f(); } catch (Exception ex) { bad = "   -> " + ex.ToString().Replace("\r", "").Replace("\n", " | "); }
            sb.AppendLine((ok ? "+ " : "- ") + what + bad + (ok ? "" : more?.Invoke()));
        }
        Application.Current.DispatcherUnhandledException += (s, e) => { e.Handled = true; App.Log("error: " + e.Exception); };
        var S = App.S = Settings.Load();
        Theme.Apply(S.Palette);

        // a plain window at the lower edge of the first screen in place of the bar
        var view = new BarView(S);
        var stand = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent, ShowInTaskbar = false, Left = 0, Width = SystemParameters.PrimaryScreenWidth, Height = S.BarHeight, Top = SystemParameters.PrimaryScreenHeight - S.BarHeight, Content = view };
        Do("the bar's picture stands in a real window and fades in", () => { bool faded = false; stand.Show(); view.ApplyStyle(); view.SetClock(DateTime.Now); view.FadeIn(() => faded = true); Pump(1.2); return faded && view.Pill.ActualWidth > 100; });
        string old = "";
        Do("the glass lies exactly in the pill after a start with a busy program", () =>
        {
            var g = new GlassBehind(stand); Int32Rect put = default; double before = 0;
            view.FadeIn(() => { before = view.Pill.PointToScreen(new Point()).Y; put = GlassBehind.Under(stand, view); g.Place(put, Theme.Panel); });
            Pump(0.05); Thread.Sleep(700); Pump(0.8);   // busy in the middle of the slide, as at the first start
            Point a = view.Pill.PointToScreen(new Point()), b = view.Pill.PointToScreen(new Point(view.Pill.ActualWidth, view.Pill.ActualHeight));
            old = $"the old way was {before - a.Y} px off; pill {a.X},{a.Y} to {b.X},{b.Y}; glass {put}";
            bool there = g.IsAt(put), even = Math.Abs(put.X - a.X - (b.X - put.X - put.Width)) <= 1 && Math.Abs(put.Y - a.Y - (b.Y - put.Y - put.Height)) <= 1 && put.X > a.X && put.Y > a.Y;
            g.Off(); bool gone = !g.IsAt(put); g.Close();
            return there && even && gone;
        });
        sb.AppendLine("+     " + old);

        Launcher l = null!;
        Do("the search is built ahead of time", () => { l = new Launcher(S); l.Prewarm(); return !l.IsVisible; });
        Do("the apps of this computer are found", () => { Pump(0.5); return Until(() => SearchIndex.Apps.Count > 5, 15); });
        Do("the search opens above the bar", () =>
        {
            l.Open(stand, false); Pump(0.1);
            return l.IsVisible && Math.Abs(l.Top + Launcher.H + 6 - stand.Top) < 1 && Math.Abs(l.Left + Launcher.W / 2 - stand.Width / 2) < 1;
        });
        void Again() { if (!l.IsVisible) l.Open(stand, false); }   // nothing has the focus on this desktop, so the panel may close itself
        Do("a sum", () => { Again(); l.Type("12*12"); Pump(0.05); return Reads(l, "144"); });
        Do("a setting", () => { Again(); l.Type("bluetooth"); Pump(0.05); return Reads(l, "Bluetooth"); });
        Do("files through Windows' own index", () => { var r = SearchIndex.FindFiles("a", 3, CancellationToken.None); return r != null; });
        Do("a picture for a file", () => SearchIndex.FileIcon(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) != null);
        Do("the update page", () => { Again(); l.ShowUpdateState(); Pump(0.1); return l.IsVisible; });
        Do("the search closes", () => { l.Hide(); Pump(0.1); return !l.IsVisible; });

        // typing in the field on the bar: a click and keys as window messages, sent to whatever window holds the keys
        var bar = new WindowInteropHelper(stand).Handle;
        IntPtr Keys() { var gi = new GUITHREADINFO { cb = Marshal.SizeOf(typeof(GUITHREADINFO)) }; GetGUIThreadInfo(GetCurrentThreadId(), ref gi); return gi.focus; }
        void Click()
        {
            var p = view.SearchField.TranslatePoint(new Point(70, view.SearchField.ActualHeight / 2), stand);
            var at = (IntPtr)(((int)p.Y << 16) | (int)p.X);
            SetCapture(bar);   // WPF takes a click only if the mouse is really over the window; on this desktop there is no mouse
            PostMessage(bar, 0x0201, (IntPtr)1, at); PostMessage(bar, 0x0202, IntPtr.Zero, at);
        }
        void Press(IntPtr h, params int[] vk) { foreach (int k in vk) { uint sc = MapVirtualKey((uint)k, 0); PostMessage(h, 0x0100, (IntPtr)k, (IntPtr)(1 | (sc << 16))); PostMessage(h, 0x0101, (IntPtr)k, unchecked((IntPtr)(int)(0xC0000001 | (sc << 16)))); } }
        SearchResult? ran = null;
        l.RunInstead = r => ran = r;
        view.OnField = () => l.ToggleField(stand, false, view.Field);
        string State() => $"   [text '{view.Field.Text}', keys go to the bar: {Keys() == bar}, cursor in the field: {view.Field.IsKeyboardFocused}, panel open: {l.IsVisible}, row {l.Selected}]";
        void Typing(string what, Func<bool> f) => Do(what, f, State);
        Typing("a click on the bar's field, and letters typed at once: nothing is lost", () =>
        {
            Click(); Press(bar, 'S', 'E', 'T');   // all of it waits in the queue before the panel is even open
            Pump(0.6);
            return view.Field.Text == "set" && view.Field.IsKeyboardFocused && Keys() == bar && l.IsVisible && Reads(l, "Best match");
        });
        Typing("more letters go on in the bar's field, the panel has no second field", () => { Press(Keys(), 'T', 'I'); Pump(0.3); return view.Field.Text == "setti" && l.IsVisible && !Under<TextBox>(l).Any(b => b.IsVisible); });
        Typing("backspace", () => { Press(Keys(), 0x08, 0x08); Pump(0.3); return view.Field.Text == "set"; });
        Typing("arrows", () => { int a = l.Selected; Press(Keys(), 0x28); Pump(0.1); int b = l.Selected; Press(Keys(), 0x26); Pump(0.1); return a == 0 && b == 1 && l.Selected == 0; });
        Typing("a click in the panel leaves the cursor in the field", () => SendMessage(new WindowInteropHelper(l).Handle, 0x0021, bar, (IntPtr)0x02010001) == (IntPtr)3 && Keys() == bar);
        Typing("Enter starts the best match and closes", () => { string best = SearchIndex.Query("set", S.LaunchCounts)[0].Name; Press(Keys(), 0x0D); Pump(0.2); return ran != null && ran.Name == best && !l.IsVisible && view.Field.Text == "" && !view.Field.Focusable; });
        Typing("Esc empties the field, a second Esc closes", () =>
        {
            Click(); Pump(0.4); Press(Keys(), 'A', 'B'); Pump(0.2); bool typed = view.Field.Text == "ab";
            Press(Keys(), 0x1B); Pump(0.2); bool empty = view.Field.Text == "" && l.IsVisible;
            Press(Keys(), 0x1B); Pump(0.2); return typed && empty && !l.IsVisible && !view.Field.Focusable;
        });
        Typing("a second click closes, a third opens again", () => { Click(); Pump(0.6); bool open = l.IsVisible; Pump(0.4); Click(); Pump(0.3); bool shut = !l.IsVisible; Click(); Pump(0.6); return open && shut && l.IsVisible; });
        Typing("another window takes over: the panel closes and the field is empty", () =>
        {
            Press(Keys(), 'X'); Pump(0.2); bool typed = view.Field.Text == "x";
            var other = new Window { Width = 200, Height = 100, Left = 0, Top = 0, ShowInTaskbar = false }; other.Show(); SetActiveWindow(new WindowInteropHelper(other).Handle); Pump(0.4);
            bool shut = !l.IsVisible && view.Field.Text == ""; other.Close(); return typed && shut;
        });
        l.RunInstead = null;

        QuickPanel q = null!;
        Do("the quick panel opens above the bar", () => { q = new QuickPanel(S); q.ShowAt(stand, false, view.Quick); Pump(0.1); return q.IsVisible && Math.Abs(q.Top + q.ActualHeight + 6 - stand.Top) < 2; });
        Do("speaker volume can be read", () => AudioCtl.GetVolume() is >= -1 and <= 100);
        Do("network, radios and music are read without an error", () => { if (!q.IsVisible) q.ShowAt(stand, false, view.Quick); Pump(0.2); var t = q.Test(); Pump(4); return t.IsCompleted && !t.IsFaulted; });
        Do("the quick panel closes", () => { q.Hide(); Pump(0.1); return !q.IsVisible; });

        SettingsWindow w = null!;
        Do("the settings open", () => { w = new SettingsWindow(S, null); w.Show(); Pump(0.4); return w.IsVisible && Reads(w, "Make it yours"); });
        Do("other colours in the open window", () => { foreach (var p in Theme.All) { S.Palette = p.Name; Theme.Apply(p.Name); w.Restyle(); Pump(0.1); } return Reads(w, "Make it yours"); });
        Do("the switch for start with Windows does what it says", () =>
        {
            var sw = Under<CheckBox>(w).First(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Start together with Windows");
            bool off = sw.IsChecked == false && !Installer.StartsWithWindows;
            sw.IsChecked = true; bool on = Installer.StartsWithWindows && S.StartWithWindows;
            sw.IsChecked = false; return off && on && !Installer.StartsWithWindows && !S.StartWithWindows;
        });
        Do("a changed setting is on the disk", () => { S.UserName = "Test"; S.Save(); return Settings.Load().UserName == "Test"; });
        Do("the settings close", () => { w.Close(); Pump(0.1); return !w.IsVisible; });
        Do("window places", () => { S.Layouts.AddRange(SnapLayouts.Presets()); var e = new LayoutEditor(S); e.Show(); Pump(0.4); bool up = e.IsVisible; e.Close(); return up; });
        Do("a question", () =>
        {
            bool seen = false;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.4) };
            t.Tick += (s, e) => { t.Stop(); foreach (var d in Application.Current.Windows.OfType<KittyDialog>().ToList()) { seen = d.IsVisible; d.Close(); } };
            t.Start();
            return !KittyDialog.Ask("Title", "Text", "Yes", "No") && seen;
        });
        Do("a button keeps its press, so the question under it is not dragged instead", () => { var e = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent }; Theme.Button("Yes", () => { }).RaiseEvent(e); return e.Handled; });
        Do("the arrow is only there when icons are behind it", () => { view.ShowArrow(false); view.ApplyStyle(); bool away = !view.Overflow.IsVisible; view.ShowArrow(true); Pump(0.05); bool there = view.Overflow.IsVisible; S.TrayOverflow = false; view.ApplyStyle(); bool off = !view.Overflow.IsVisible; S.TrayOverflow = true; view.ApplyStyle(); return away && there && off; });
        Do("network, sound and battery are read for the signs, and the bar shows them", () => { var s = Signs.Read(); view.SetSigns(s); return s.Words.Split('\n').Length == (Signs.ReadBattery() == null ? 2 : 3) && (string)view.Quick.ToolTip == s.Words; });

        // A laptop, 1920 x 1080 at 150 %, played: Windows tells a window its new scaling with this message, and it draws larger from then on.
        void Larger(Window x, int left, int top, int right, int bottom)
        {
            var r = new Room.Box { left = left, top = top, right = right, bottom = bottom };
            SendMessage(new WindowInteropHelper(x).EnsureHandle(), 0x02E0, (IntPtr)((144 << 16) | 144), ref r);
            Pump(0.2);
        }
        int sw = (int)SystemParameters.PrimaryScreenWidth, sh = (int)SystemParameters.PrimaryScreenHeight, barTop = sh - 87;
        void BarTo(int y) { SetWindowPos(new WindowInteropHelper(stand).Handle, IntPtr.Zero, 0, y, sw, 87, 0x14); Pump(0.2); }
        string Seen(Window x) { var r = Room.Of(x); return $"   [{r.left},{r.top} to {r.right},{r.bottom}, scaling {Room.Scale(x)}, bar from {Room.Of(stand).top}]"; }
        bool Near(double a, double b) => Math.Abs(a - b) <= 1.5;
        Do("150 %: the bar", () => { Larger(stand, 0, barTop, sw, sh); var r = Room.Of(stand); return Room.Scale(stand) == 1.5 && r.top == barTop && r.right == sw && Near(stand.ActualWidth, sw / 1.5); }, () => Seen(stand));
        Do("150 %: the glass lies in the pill", () =>
        {
            var g = new GlassBehind(stand); var put = GlassBehind.Under(stand, view); g.Place(put, Theme.Panel); Pump(0.2);
            Point a = view.Pill.PointToScreen(new Point()), b = view.Pill.PointToScreen(new Point(view.Pill.ActualWidth, view.Pill.ActualHeight));
            bool good = g.IsAt(put) && Near(put.X - a.X, b.X - put.X - put.Width) && Near(put.Y - a.Y, b.Y - put.Y - put.Height) && put.X > a.X && b.X - a.X > 300;
            g.Close(); return good;
        });
        Launcher l2 = null!;
        Do("150 %: the search fits between bar and upper edge", () =>
        {
            l2 = new Launcher(S); l2.Prewarm(); Larger(l2, 0, 0, 960, 1035);
            l2.Open(stand, false); Pump(0.4);
            var r = Room.Of(l2); return Near(r.bottom, barTop - 9) && r.top >= 0 && r.top < 40 && Near(r.left + r.right, sw) && Near(r.right - r.left, 960);
        }, () => Seen(l2));
        Do("150 %: its last row of buttons can be reached", () => { if (!l2.IsVisible) l2.Open(stand, false); Pump(0.1); var t = Under<TextBlock>(l2).First(x => x.Text == "Update"); var at = t.PointToScreen(new Point(0, t.ActualHeight)); return at.Y < barTop - 9 && at.Y > barTop - 100; });
        QuickPanel q2 = null!;
        Do("150 %: quick settings above their button", () =>
        {
            q2 = new QuickPanel(S); Larger(q2, 0, 0, 552, 700);
            q2.ShowAt(stand, false, view.Quick); Pump(0.4);
            var r = Room.Of(q2); return Near(r.bottom, barTop - 9) && r.top >= 0 && r.right <= sw && r.left >= 0 && Near(r.right - r.left, 552);
        }, () => Seen(q2));
        Do("very little room: both panels get smaller and can be scrolled", () =>
        {
            l2.Hide(); q2.Hide(); BarTo(600);
            l2.Open(stand, false); Pump(0.3); var a = Room.Of(l2); bool search = a.top >= 0 && Near(a.bottom, 591); l2.Hide();
            q2.ShowAt(stand, false, view.Quick); Pump(0.3); var b = Room.Of(q2); bool quick = b.top >= 0 && Near(b.bottom, 591) && Under<ScrollViewer>(q2).Any(s => s.ScrollableHeight > 1); q2.Hide();
            return search && quick;
        }, () => Seen(l2) + Seen(q2));
        Do("the bar at the upper edge: both panels hang below it", () =>
        {
            BarTo(0);
            l2.Open(stand, true); Pump(0.3); var a = Room.Of(l2); l2.Hide();
            q2.ShowAt(stand, true, view.Quick); Pump(0.3); var b = Room.Of(q2); q2.Hide();
            return Near(a.top, 96) && a.bottom <= sh && Near(b.top, 96) && b.bottom <= sh;
        }, () => Seen(l2) + Seen(q2));
        string set = "";
        Do("150 %: the settings are not higher than the screen", () =>
        {
            var x = new SettingsWindow(S, null); Larger(x, 0, 0, 840, 1170); Room.Fit(x); x.Show(); Pump(0.3);
            var r = Room.Of(x); set = Seen(x); x.Close(); return r.top >= 0 && r.bottom <= sh && r.bottom - r.top > 800 && Near(r.left + r.right, sw);
        }, () => set);
        Do("a small screen: the settings open inside of it and stay there", () =>
        {
            Room.Played = new Room.Box { left = 100, top = 0, right = 1380, bottom = 672 };
            var x = new SettingsWindow(S, null); x.Show(); Pump(0.5);
            var r = Room.Of(x); set = Seen(x); x.Close(); Room.Played = null; return r.top >= 0 && r.bottom <= 672 && r.bottom - r.top > 640 && Near(r.left + r.right, 1480);
        }, () => set);
        Do("window previews on a small screen: three as they are, nine smaller in one row, thirty as a list that scrolls", () =>
        {
            BarTo(barTop); view.UpdateLayout();
            var b = new TaskButton { Key = "x" }; view.Tasks.Children.Add(b); b.Look(S, view.ItemHeight, false, null, 3, true, false); Pump(0.2);
            var p = new ThumbPreview(stand, S); Larger(p, 0, 0, 300, 200);
            Room.Played = new Room.Box { left = 0, top = barTop - 990, right = 1920, bottom = barTop };   // 1280 x 660 units
            var seen = new List<string>(); bool good = true;
            foreach (int n in new[] { 3, 9, 30 })
            {
                b.Windows = Enumerable.Range(0, n).Select(_ => new ManagedShell.WindowsTasks.ApplicationWindow(null!, new WindowInteropHelper(stand).Handle)).ToList();
                p.ShowNow(b, false); Pump(0.3);
                var r = Room.Of(p); var cards = Under<StackPanel>(p).First(s => s.Children.Count == n);
                bool list = cards.Orientation == Orientation.Vertical, scrolls = Under<ScrollViewer>(p).Any(s => s.ScrollableHeight > 1);
                seen.Add($"{n}: {Seen(p)} {(list ? "list" : "row")}{(scrolls ? ", scrolls" : "")}");
                good &= p.IsVisible && r.left >= 8 && r.right <= 1912 && r.top >= barTop - 990 && r.bottom <= barTop && r.right - r.left > 300 && list == (n == 30) && scrolls == (n == 30);
            }
            p.HideNow(); bool gone = !p.IsVisible; p.Close(); view.Tasks.Children.Remove(b); Room.Played = null; set = string.Join("; ", seen);
            return good && gone;
        }, () => "   " + set);
        Do("window places on a very small screen: drawn smaller, all of it", () =>
        {
            Room.Played = new Room.Box { left = 0, top = 0, right = 1093, bottom = 556 };
            var x = new LayoutEditor(S); x.Show(); Pump(0.4);
            var r = Room.Of(x); double k = Under<Viewbox>(x).First().ActualHeight; set = Seen(x) + " " + k; x.Close(); Room.Played = null;
            return r.bottom - r.top <= 556 && r.right - r.left <= 1093 && r.bottom - r.top > 400 && k > 300;
        }, () => set);
        Do("150 %: closed again", () => { l2.Close(); q2.Close(); Pump(0.1); return true; });

        Do("a menu", () => { var m = Theme.Menu(); m.Items.Add(Theme.Item("One", () => { })); m.PlacementTarget = view.Pill; m.Placement = PlacementMode.Top; m.IsOpen = true; Pump(0.3); bool up = m.IsOpen; m.IsOpen = false; return up; });
        Do("the pinned apps of Windows can be read", () => Pins.FromWindows().All(p => p.Key.StartsWith("exe:") && File.Exists(p.Launch) || (p.Key.StartsWith("aumid:") || p.Key.StartsWith("app:")) && p.Name.Length > 0));
        Do("the library for the real bar loads", () => ManagedShell.ShellManager.DefaultShellConfig.EnableTasksService && ManagedShell.AppBar.AppBarScreen.FromAllScreens().Count == System.Windows.Forms.Screen.AllScreens.Length);
        Do("everything closed", () => { l.Close(); q.Close(); stand.Close(); Pump(0.3); return Application.Current.Windows.Count == 0; });
        File.WriteAllText(Path.Combine(dir, "windows.txt"), sb.ToString());
        return 0;
    }
}
#endif
