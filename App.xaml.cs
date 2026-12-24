using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using ManagedShell;
using ManagedShell.AppBar;
using ManagedShell.Common.Enums;

namespace KittyTaskbar;

/// The bar as a windowed program: start, windows, keys and end. The way back to the Windows taskbar is in Safety.cs.
public partial class App : Application
{
    public static Settings S = null!;
    public static ShellManager Shell = null!;

    readonly List<TaskbarWindow> _bars = new();
    Mutex? _mutex;
    EventWaitHandle? _showSettings, _quit;
    DispatcherTimer? _rehide, _rebuild, _signTimer;
    SettingsWindow? _settingsWindow;
    Launcher? _launcher;
    QuickPanel? _quickPanel;
    SnapManager? _snap;
    LayoutEditor? _layoutEditor;
    volatile bool _exiting;
    bool _barsUp;

    public static void Log(string msg) => Safety.Log(msg);
    static string Named(string what) => Safety.Named(what);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var a = e.Args;
#if KITTY_TEST
        if (Program.After(a, "--preview") is { } pics) { Shutdown(PreviewShots.Run(pics)); return; }
        if (Program.After(a, "--windows") is { } win) { Shutdown(Checks.Windows(win)); return; }
        if (Program.After(a, "--check") is { } dir) { Shutdown(Checks.Run(dir, Program.After(a, "--src"), Program.After(a, "--next"), Program.After(a, "--setup"), Program.After(a, "--only"))); return; }
#endif
        if (a.Contains("--uninstall")) { try { Uninstall(a.Contains("--quiet")); Shutdown(); } catch (Exception ex) { Log("uninstall: " + ex); Shutdown(1); } return; }

        _mutex = new Mutex(true, Named("Main"), out bool first);
        _showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, Named("ShowSettings"));
        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, Named("Quit"));
        if (!first)   // already running: a second start by hand opens the settings
        {
            if (!a.Contains("--autostart")) _showSettings.Set();
            Shutdown();
            return;
        }
        try
        {
            if (!Safety.WaitForDesktop(_quit, a.Contains("--autostart") ? 120 : 15)) { Shutdown(); return; }
#if KITTY_TEST
            FakeBar(a);
#else
            StartBar(a);
#endif
        }
        catch (Exception ex)
        {
            Log("start failed: " + ex);
            _exiting = true;
            CleanUp();   // first of all the timer that keeps the Windows taskbar hidden, the message below would keep it running
            Safety.GiveBack("start failed");
#if !KITTY_TEST
            if (Program.After(a, "--up") == null) KittyDialog.Ask("I could not start", "Your normal Windows taskbar is back, nothing is lost. Restarting the computer often helps.", "All right", null);
#endif
            Shutdown(1);
        }
    }

    static void Uninstall(bool quiet)
    {
        S = Settings.Load();
        Theme.Apply(S.Palette);
        if (!quiet && !KittyDialog.Ask("Take Kitty Taskbar off this computer?", "The normal Windows taskbar comes back. Your colours, pins and pictures in this program are removed.", "Remove", "Keep it")) return;
        Installer.Uninstall();
        if (!quiet) KittyDialog.Ask("All gone", "Your Windows taskbar is back. Bye bye!", "Close", null);
    }

#if KITTY_TEST
    /// The test build never shows a bar. For the tests it plays one: fake-bar.txt beside the program says how it behaves.
    ///   ok      runs and says it is up            crash   ends at once with an error code
    ///   hang    runs, but never says it is up     broken  an error in the middle of the start
    ///   freeze  is up and then stops answering
    void FakeBar(string[] a)
    {
        var f = Path.Combine(AppContext.BaseDirectory, "fake-bar.txt");
        if (!File.Exists(f)) { Log("test build: no bar is started"); Shutdown(4); return; }
        var how = File.ReadAllText(f).Trim();
        Log($"fake bar {Updater.Current}: {how} {string.Join(" ", a)}");
        if (how == "crash") { Shutdown(3); return; }
        S = Settings.Load();
        Safety.Begin();
        Safety.StartHotkey(() => Dispatcher.BeginInvoke(ExitAndRestore, DispatcherPriority.Send));
        WindowsBar.Hide();
        if (how == "broken") throw new InvalidOperationException("broken on purpose");
        Listen(_quit!, ExitAndRestore);
        Listen(_showSettings!, () => { if (!JustStarted) Log("fake bar: settings asked for"); });
        After(150, ExitAndRestore);   // never left running after a test
        File.WriteAllText(Path.Combine(Settings.Dir, "running.txt"), Updater.Current + (a.Contains("--update-failed") ? " went back" : ""));
        if (how is "ok" or "freeze") { _barsUp = true; _upAt = DateTime.Now; Log($"up, version {Updater.Current}"); Installer.Keep(S); }
        if (how is "ok" or "freeze" && Program.After(a, "--up") is { } up) File.WriteAllText(up, "up");
        if (how == "freeze") Dispatcher.BeginInvoke(() => Thread.Sleep(Timeout.Infinite), DispatcherPriority.ApplicationIdle);
        var ask = Path.Combine(Settings.Dir, "update-now.txt");   // address and key of the test server
        if (!File.Exists(ask)) return;
        var l = File.ReadAllLines(ask);
        File.Delete(ask);
        Package.TestBase = l[0]; Updater.KeyX = l[1]; Updater.KeyY = l[2];
        Dispatcher.BeginInvoke(async () =>
        {
            var u = new Updater();
            await u.Look();
            if (u.Step == UpdateStep.Found) await u.Install(ExitAndRestore);
            File.WriteAllText(Path.Combine(Settings.Dir, "update-result.txt"), u.Step + "|" + u.Problem);
        });
    }
#endif

    // ------------------------------------------------------------------ the bar
    void StartBar(string[] a)
    {
        DispatcherUnhandledException += (s, ex) => { ex.Handled = true; Trouble("error: " + ex.Exception); };
        AppDomain.CurrentDomain.UnhandledException += (s, ex) => Log("fatal: " + ex.ExceptionObject);

        S = Settings.Load().InUse();
        Theme.Apply(S.Palette);
        Safety.Begin();
        Safety.StartHotkey(() => Dispatcher.BeginInvoke(ExitAndRestore, DispatcherPriority.Send));

        var config = ShellManager.DefaultShellConfig;
        config.AutoStartTrayService = false;
        config.TaskIconSize = IconSize.Large;
        config.PinnedNotifyIcons = S.PinnedTray;
        Shell = new ShellManager(config);
        Shell.ExplorerHelper.HideExplorerTaskbar = true;
        Shell.NotificationArea.Initialize();
        Shell.Tasks.Initialize(true);

        if (!S.PinsTaken)   // the very first start: her own pinned apps are already there
        {
            S.PinsTaken = true;
            if (S.Pins.Count == 0) S.Pins.AddRange(Pins.FromWindows());
            S.SaveSoon();
        }
        if (S.Layouts.Count == 0) { S.Layouts.AddRange(SnapLayouts.Presets()); S.SaveSoon(); }
        CreateBars();
        _snap = new SnapManager(S);
        _snap.Start();
        ApplyWindowsSnap();

        _rebuild = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _rebuild.Tick += (s, ev) => { _rebuild.Stop(); RecreateBars(); };
        S.PropertyChanged += (s, ev) =>
        {
            if (ev.PropertyName is nameof(Settings.SnapEnabled) or nameof(Settings.SnapReplaceWindows)) ApplyWindowsSnap();
            if (ev.PropertyName is nameof(Settings.Palette) or nameof(Settings.Face) or nameof(Settings.Backdrop)) NewLook();
            if (Settings.LayoutProps.Contains(ev.PropertyName ?? "")) { _rebuild.Stop(); _rebuild.Start(); }
        };

        // Explorer sometimes brings its bar back (restart, display change): hide it again
        // After a restart of Explorer the strip for our bar is forgotten too: the bars are registered anew.
        uint explorer = Native.TaskbarOwner();
        _rehide = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _rehide.Tick += (s, ev) =>
        {
            uint owner = Native.TaskbarOwner();
            if (owner != 0 && owner != explorer)
            {
                explorer = owner;
                Log("Explorer was started again");
                Shell.ExplorerHelper.HideExplorerTaskbar = false; Shell.ExplorerHelper.HideExplorerTaskbar = true;
                After(2, RecreateBars);
            }
            foreach (var h in Native.TaskbarWindows())
                if (Native.IsWindowVisible(h)) { Native.ShowWindow(h, Native.SW_HIDE); Log("hid the Windows taskbar again"); }
            // never without any taskbar: when making the bars failed (no screen for a moment), try again; too many failures end in the Windows taskbar
            if (_bars.Count == 0 && !_rebuild.IsEnabled) { Log("no bar on any screen, once more"); RecreateBars(); }
        };
        _rehide.Start();

        Signs.Watch();
        _signTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _signTimer.Tick += (s, ev) => ReadSigns();
        _signTimer.Start();
        ReadSigns();

        Listen(_showSettings!, () => { if (!JustStarted) ShowSettings(); });
        Listen(_quit!, ExitAndRestore);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (s, ev) => Dispatcher.BeginInvoke(() => { _rebuild.Stop(); _rebuild.Start(); });
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (s, ev) => Dispatcher.BeginInvoke(() => { if (Os.RefreshTransparency()) S.Changed(nameof(Settings.Glass)); });
        InstallWinKeyHook();
        Dispatcher.BeginInvoke(() => SearchIndex.LoadApps(), DispatcherPriority.ApplicationIdle);
        // the search panel is built once the icons are in, so the first press of the Windows key is instant
        After(8, () => { _launcher ??= new Launcher(S); if (!_launcher.IsVisible) _launcher.Prewarm(); });
        After(90, () => Task.Run(() => Swap.Clean(Installer.Home)));   // leftovers of an update; its helper is long done by then

        Dispatcher.BeginInvoke(() => IsUp(a), DispatcherPriority.ContextIdle);
        Log($"started, version {Updater.Current}, Windows build {Os.Build}, {_bars.Count} screen(s)");
    }

    /// the bars are drawn and answering: tell the update helper, and tell her how an update went
    void IsUp(string[] a)
    {
        _barsUp = true; _upAt = DateTime.Now;
        Log($"up, version {Updater.Current}");
        if (Program.After(a, "--up") is { } up)
        {
            try { File.WriteAllText(up, "up"); } catch (Exception ex) { Log("up: " + ex.Message); }
            if (!a.Contains("--by-setup")) ShowUpdateResult(UpdateStep.Done);   // the setup has a page of its own
        }
        else if (a.Contains("--update-failed")) ShowUpdateResult(UpdateStep.WentBack);
        Task.Run(() => Installer.Keep(S));
    }

    /// A second start by hand opens the settings. But when she comes back from Windows she may click or press twice
    /// because the bar needs a moment: those extra starts count as the one that is already on its way.
    bool JustStarted => !_barsUp || DateTime.Now - _upAt < TimeSpan.FromSeconds(3);
    DateTime _upAt;

    void ShowUpdateResult(UpdateStep step) => After(1.5, () =>
    {
        _launcher ??= new Launcher(S);
        _launcher.Up.Step = step;
        OpenLauncher(BarUnderCursor());
        _launcher.ShowUpdateState();
    });

    void After(double seconds, Action what)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (s, e) => { t.Stop(); if (_exiting) return; try { what(); } catch (Exception ex) { Log("later: " + ex.Message); } };
        t.Start();
    }

    void Listen(EventWaitHandle ev, Action what) =>
        new Thread(() => { while (ev.WaitOne()) { if (_exiting) return; Dispatcher.BeginInvoke(what); } }) { IsBackground = true }.Start();

    readonly Queue<DateTime> _errors = new();
    /// a single error is written down and life goes on; many in a row mean something is really broken: give the old taskbar back
    void Trouble(string text)
    {
        Log(text);
        var now = DateTime.Now;
        _errors.Enqueue(now);
        while (_errors.Count > 0 && now - _errors.Peek() > TimeSpan.FromSeconds(30)) _errors.Dequeue();
        if (!_exiting && (_errors.Count >= 12 || !_barsUp && _errors.Count >= 3)) { Log("too many errors, giving the Windows taskbar back"); ExitAndRestore(); }
    }

    void CreateBars()
    {
        var screens = S.AllScreens ? AppBarScreen.FromAllScreens() : new List<AppBarScreen> { AppBarScreen.FromPrimaryScreen() };
        foreach (var scr in screens)
        {
            var bar = new TaskbarWindow(Shell, scr, S);
            bar.SetSigns(_signs);
            bar.Show();
            _bars.Add(bar);
        }
    }

    // ------------------------------------------------------------------ network, sound and battery beside the clock
    Signs _signs = Signs.Start;
    bool _signsBusy;
    async void ReadSigns()
    {
        if (_signsBusy || _exiting) return;
        _signsBusy = true;
        try
        {
            var s = await Task.Run(Signs.Read);
            if (s != _signs) { _signs = s; foreach (var b in _bars) b.SetSigns(s); }
        }
        catch (Exception ex) { Log("signs: " + ex.Message); }
        finally { _signsBusy = false; }
    }

    void RecreateBars()
    {
        if (_exiting) return;
        _quickPanel?.Hide();
        foreach (var b in _bars.ToList()) try { b.AllowClose = true; b.Close(); } catch (Exception ex) { Log("closing a bar: " + ex.Message); }
        _bars.Clear();
        CreateBars();
    }

    /// other colours or another picture: every window is built anew (the bars follow through LayoutProps)
    void NewLook()
    {
        Theme.Apply(S.Palette);
        _launcher?.Close(); _launcher = null;
        _quickPanel?.Close(); _quickPanel = null;
        _layoutEditor?.Close(); _layoutEditor = null;
        _snap?.Stop(); _snap = new SnapManager(S); _snap.Start();
        TaskbarWindow.FadeNext = true;
        Dispatcher.BeginInvoke(() => _settingsWindow?.Restyle());   // not from inside the click that changed it
    }

    // ------------------------------------------------------------------ windows
    [DllImport("user32.dll")] static extern bool GetCursorPos(out System.Drawing.Point p);
    TaskbarWindow? BarUnderCursor()
    {
        GetCursorPos(out var p);
        return _bars.FirstOrDefault(b => b.Screen.Bounds.Contains(p)) ?? _bars.FirstOrDefault(b => b.Screen.Primary) ?? _bars.FirstOrDefault();
    }

    public void ToggleLauncher(TaskbarWindow? bar)
    {
        if (_exiting) return;
        _launcher ??= new Launcher(S);
        if (_launcher.IsVisible) { _launcher.Hide(); return; }
        if (DateTime.Now - _launcher.HiddenAt < TimeSpan.FromMilliseconds(300)) return;   // this click just closed it
        OpenLauncher(bar ?? BarUnderCursor());
    }
    public void ToggleField(TaskbarWindow bar, System.Windows.Controls.TextBox field)
    {
        if (_exiting) return;
        _launcher ??= new Launcher(S);
        _launcher.ToggleField(bar, bar.AppBarEdge == AppBarEdge.Top, field);
    }
    void OpenLauncher(TaskbarWindow? bar) => _launcher!.Open(bar, bar?.AppBarEdge == AppBarEdge.Top);

    public void ToggleQuick(TaskbarWindow bar, FrameworkElement anchor)
    {
        if (_exiting) return;
        _quickPanel ??= new QuickPanel(S);
        if (_quickPanel.IsVisible) { _quickPanel.Hide(); return; }
        if (DateTime.Now - _quickPanel.HiddenAt < TimeSpan.FromMilliseconds(300)) return;
        _quickPanel.ShowAt(bar, bar.AppBarEdge == AppBarEdge.Top, anchor);
    }

    public void ShowSettings()
    {
        if (_settingsWindow == null || !_settingsWindow.IsLoaded) { _settingsWindow = new SettingsWindow(S, Shell); _settingsWindow.Show(); }
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    public void ShowLayoutEditor(string? select)
    {
        if (_layoutEditor == null || !_layoutEditor.IsLoaded) { _layoutEditor = new LayoutEditor(S, select); _layoutEditor.Show(); }
        if (_layoutEditor.WindowState == WindowState.Minimized) _layoutEditor.WindowState = WindowState.Normal;
        _layoutEditor.Activate();
    }

    // ------------------------------------------------------------------ the Windows key alone opens the search (Win+E and the like keep working)
    IntPtr _hook;
    static Native.HookProc? _hookProc;   // kept alive for the native hook
    bool _winDown, _winCombo;
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr hwnd, uint min, uint max);

    void InstallWinKeyHook()
    {
        _hookProc = (code, w, l) =>
        {
            if (code >= 0 && S.WinKeyOpensSearch && !_exiting)
            {
                var k = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(l);
                bool injected = (k.flags & 0x10) != 0;
                int msg = w.ToInt32();
                bool down = msg is 0x100 or 0x104, up = msg is 0x101 or 0x105;
                if (!injected && k.vkCode is 0x5B or 0x5C)
                {
                    if (down && !_winDown) { _winDown = true; _winCombo = false; }
                    else if (up)
                    {
                        if (_winDown && !_winCombo)
                        {
                            // an unused key while Win is still down keeps Windows from opening its own Start
                            Native.keybd_event(0xE8, 0, 0, UIntPtr.Zero);
                            Native.keybd_event(0xE8, 0, 2, UIntPtr.Zero);
                            Dispatcher.BeginInvoke(() => ToggleLauncher(null));
                        }
                        _winDown = false;
                    }
                }
                else if (!injected && down && _winDown) _winCombo = true;
            }
            return Native.CallNextHookEx(_hook, code, w, l);
        };
        // its own thread: Windows drops a hook whose thread is busy, and would open its own Start again
        new Thread(() =>
        {
            _hook = Native.SetWindowsHookEx(13, _hookProc, Native.GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero) { Log("Windows key: no hook, error " + Marshal.GetLastWin32Error()); return; }
            while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
        }) { IsBackground = true, Name = "windows key" }.Start();
    }

    // ------------------------------------------------------------------ the end
    public void ExitAndRestore() => End(true);

    /// "back to Windows" in the settings and in the menu of the bar: first says how to come back
    public void BackToWindows()
    {
        if (_exiting || Windows.OfType<KittyDialog>().Any()) return;
        if (KittyDialog.Ask(GoodbyeTitle, GoodbyeWords(), GoodbyeYes, GoodbyeNo)) ExitAndRestore();
    }
    internal const string GoodbyeTitle = "Back to the Windows taskbar?", GoodbyeYes = "Back to Windows", GoodbyeNo = "Stay here";
    internal static string GoodbyeWords() => GoodbyeWords(Installer.HowToComeBack(), Installer.StartsWithWindows);
    internal static string GoodbyeWords(string howToComeBack, bool startsWithWindows) => howToComeBack + (startsWithWindows ? " It also comes by itself the next time you sign in." : "");

    void End(bool wait)
    {
        if (_exiting) return;
        _exiting = true;
        Log("ending");
        CleanUp();
        Safety.GiveBack("end", wait);
        Shutdown();
    }

    /// every step by itself: whatever goes wrong with one, the others still happen
    void CleanUp()
    {
        void Do(Action a) { try { a(); } catch (Exception ex) { Log("ending: " + ex); } }
        Do(() => { _rehide?.Stop(); _rebuild?.Stop(); _signTimer?.Stop(); });
        Do(() => { if (_hook != IntPtr.Zero) Native.UnhookWindowsHookEx(_hook); });
        foreach (var w in new Window?[] { _launcher, _quickPanel, _layoutEditor, _settingsWindow }) Do(() => w?.Close());
        Do(() => _snap?.Stop());
        if (Shell == null) return;
        Do(() => { S.PinnedTray = Shell.NotificationArea.PinnedNotifyIcons ?? S.PinnedTray; S.Save(); });
        foreach (var b in _bars.ToList()) Do(() => { b.AllowClose = true; b.Close(); });
        _bars.Clear();
        Do(() => Shell.AppBarManager.SignalGracefulShutdown());
        Do(() => Shell.ExplorerHelper.HideExplorerTaskbar = false);
        Do(() => Shell.Dispose());
    }

    /// Windows shuts down or she signs out: Explorer must find its taskbar the way it was before
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (_exiting) return;
        Log("Windows is ending the session");
        Safety.SessionEnds();
        End(false);
    }

    /// Windows' own snapping is off only while the window helper takes its place
    void ApplyWindowsSnap()
    {
        bool want = !(S.SnapEnabled && S.SnapReplaceWindows) && (Safety.Read()?.Snap ?? true);
        if (SnapManager.GetWindowsDragSnap() != 0 != want) SnapManager.SetWindowsDragSnap(want);
    }
}
