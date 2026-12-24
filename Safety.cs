using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KittyTaskbar;

/// The safety net. The one rule above all others: the Windows taskbar always comes back.
///   normal end        the bar gives it back itself and leaves a "clean" note
///   crash or kill     a second copy of this program (--guard) waits for the end, gives it back and starts the bar again (twice at most)
///   hang              Ctrl+Alt+Shift+T has its own thread; after 5 seconds without an answer the bar is ended the hard way
///   sign-out          the bar ends itself properly; if the shutdown is cancelled after all, the guard starts it again
///   everything gone   "--restore" (start menu: Bring the Windows taskbar back), and the next start knows the true old state
internal static class Safety
{
    // ------------------------------------------------------------------ log
    public static bool NoLog;
    static readonly object LogLock = new();
    public static void Log(string msg)
    {
        if (NoLog) return;
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Settings.Dir);
                var f = Path.Combine(Settings.Dir, "taskbar.log");
                if (File.Exists(f) && new FileInfo(f).Length > 1 << 20) Compat.Replace(f, f + ".old");
                using var s = new FileStream(f, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);   // bar, guard and helper write into the same file
                var b = System.Text.Encoding.UTF8.GetBytes($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.f} {msg}\r\n");
                s.Write(b, 0, b.Length);
            }
        }
        catch { }
    }

    // ------------------------------------------------------------------ names and notes
    /// names of the mutex and events; a test folder gets its own, so it never meets the installed bar
    public static string Named(string what) => Places.Named(what);

    public class Saved
    {
        public int Pid { get; set; }
        public int TaskbarState { get; set; } = 2;      // 1 = hides itself, 2 = always on top
        public bool Snap { get; set; } = true;          // Windows' own window snapping
        public string Work { get; set; } = "";          // free area of every screen
    }
    static string StateFile => Path.Combine(Settings.Dir, "state.json");
    public static Saved? Read() { try { return File.Exists(StateFile) ? Json.Read<Saved>(File.ReadAllText(StateFile)) : null; } catch { return null; } }

    static string GuardFile => Path.Combine(Settings.Dir, "guard.txt");

    static string Note(string kind, int pid) => Path.Combine(Settings.Dir, $"{kind}.{pid}");
    static void Leave(string kind, int pid) { try { File.WriteAllText(Note(kind, pid), "1"); } catch (Exception ex) { Log("note: " + ex.Message); } }

    static ProcessStartInfo Me(params string[] args) => Compat.Command(Compat.MyExe, args.Concat(new[] { "--home", Settings.Dir }).ToArray());

    // ------------------------------------------------------------------ begin
    /// Right after sign-in the desktop may not be there yet: waits for it. False = she ended the bar meanwhile.
    public static bool WaitForDesktop(WaitHandle quit, int seconds)
    {
        if (WindowsBar.There) return true;
        Log("the desktop is not there yet, waiting");
        for (int i = 0; i < seconds * 4; i++)
        {
            if (quit.WaitOne(250)) return false;
            if (!WindowsBar.There) continue;
            quit.WaitOne(1500);   // let it settle, its screens and free area come a moment later
            return true;
        }
        Log("no desktop after " + seconds + " s, starting anyway");
        return true;
    }

    /// writes down how Windows looks now and starts the guard. Must run before anything is hidden.
    public static void Begin()
    {
        Directory.CreateDirectory(Settings.Dir);
        var now = new Saved { Pid = Compat.MyId, TaskbarState = WindowsBar.State, Snap = WindowsBar.Snap, Work = WindowsBar.WorkAreas() };
        // the run before never tidied up: what it wrote down is the true state, not the hidden one of now
        if (Read() is { } old && old.Pid != 0 && !File.Exists(Note("clean", old.Pid)) && !File.Exists(Note("restored", old.Pid)))
        {
            Log("the last run did not tidy up, using what it wrote down");
            now.TaskbarState = old.TaskbarState; now.Snap = old.Snap; now.Work = old.Work;
        }
        foreach (var kind in new[] { "clean", "restored", "away", "session" })
            foreach (var f in Directory.GetFiles(Settings.Dir, kind + ".*")) { try { File.Delete(f); } catch { } }
        File.WriteAllText(StateFile + ".tmp", Json.Write(now));
        Compat.Replace(StateFile + ".tmp", StateFile);
        using var guard = Process.Start(Me("--guard", Compat.MyId.ToString()))!;   // no guard, no bar: an error here ends the start
        File.WriteAllText(GuardFile, guard.Id.ToString());
    }

    // ------------------------------------------------------------------ the way back
    public static void GiveBack(string why, bool wait = true) { Restore(why, wait); Leave("clean", Compat.MyId); }

    /// wait = false at a sign-out: Windows gives every program only a few seconds then
    public static void Restore(string why, bool wait = true)
    {
        // Explorer may be starting again right now: a taskbar that is not there cannot be put back
        for (int i = 0; wait && i < 60 && !WindowsBar.There; i++) Thread.Sleep(250);
        bool known = File.Exists(StateFile);   // nothing written down at all: nothing was ever changed, only show it
        var st = Read() ?? (known ? new Saved() : new Saved { TaskbarState = WindowsBar.State, Snap = WindowsBar.Snap });
        WindowsBar.State = st.TaskbarState;
        try { if (WindowsBar.Snap != st.Snap) WindowsBar.Snap = st.Snap; } catch (Exception ex) { Log("snap: " + ex.Message); }
        WindowsBar.Show();
        Log($"the Windows taskbar is back (state {st.TaskbarState}) - {why}");
        if (wait) Log("free area of the screens: " + WindowsBar.FreeAreaBack(st));
        if (st.Pid != 0) Leave("restored", st.Pid);
    }

    /// Ctrl+Alt+Shift+T on a thread of its own, so it works even when the bar itself hangs
    public static void StartHotkey(Action end) => new Thread(() =>
    {
#if KITTY_TEST
        // the combination belongs to the real bar of this computer: the tests post the message to this thread instead
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        File.WriteAllText(Path.Combine(Settings.Dir, "hotkey-thread.txt"), GetCurrentThreadId().ToString());
#else
        bool told = false;
        while (!Native.RegisterHotKey(IntPtr.Zero, 1, 0x1 | 0x2 | 0x4 | 0x4000, 0x54))
        {
            if (!told) { told = true; Log("Ctrl+Alt+Shift+T is taken by another program, trying again"); }
            Thread.Sleep(5000);
        }
        Log("Ctrl+Alt+Shift+T is ready");
#endif
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
        {
            if (m.message != 0x0312) continue;
            Log("Ctrl+Alt+Shift+T");
            Leave("away", Compat.MyId);   // she wants the old taskbar: nobody starts this one again
            end();
            Thread.Sleep(5000);
            // Still here: the bar hangs, and so does its own stand-in for the Windows tray. A fresh copy does the rest.
            Log("the bar does not answer, ending it the hard way");
            try { Process.Start(Me("--restore")); } catch (Exception ex) { Log("restore: " + ex.Message); }
            Process.GetCurrentProcess().Kill();
        }
    }) { IsBackground = true, Name = "way back" }.Start();

    /// Ends a running bar from another copy of the program (uninstall, update, --quit). When this returns the bar and its
    /// guard are both gone: the files are free, and nobody is left who could start the bar again.
    public static void QuitRunning()
    {
        static Process? Ours(int pid)
        {
            try { return pid > 0 && pid != Compat.MyId && Process.GetProcessById(pid) is { } x && x.ProcessName.Equals("KittyTaskbar", StringComparison.OrdinalIgnoreCase) ? x : null; }
            catch { return null; }
        }
        Process? guard = null;
        try { guard = Ours(int.Parse(File.ReadAllText(GuardFile))); } catch { }
        QuitBar(Ours(Read()?.Pid ?? 0));
        if (guard == null || guard.WaitForExit(10000)) return;
        Log("the guard did not end by itself");
        try { guard.Kill(); guard.WaitForExit(3000); } catch { }
    }

    static void QuitBar(Process? p)
    {
        if (EventWaitHandle.TryOpenExisting(Named("Quit"), out var ev)) { ev.Set(); ev.Dispose(); }
        if (p == null) return;
        Leave("away", p.Id);
        if (p.WaitForExit(12000)) return;
        Log("the bar did not end by itself, ending it the hard way");
        try { p.Kill(); p.WaitForExit(3000); } catch { }
    }

    // ------------------------------------------------------------------ setup and update at work
    /// While the program folder is being changed no guard starts a bar in between (the setup writes the same file).
    /// Only believed for three minutes, so a power cut cannot switch the guard off for good.
    static string HoldFile => Path.Combine(Settings.Dir, "hold");
    public static void Hold(bool on) { try { if (on) File.WriteAllText(HoldFile, "1"); else File.Delete(HoldFile); } catch (Exception ex) { Log("hold: " + ex.Message); } }
    static bool Held() => File.Exists(HoldFile) && Math.Abs((DateTime.Now - File.GetLastWriteTime(HoldFile)).TotalMinutes) < 3;

    // ------------------------------------------------------------------ the guard: a process without any window, Windows ends it silently at sign-out
    public static void SessionEnds() => Leave("session", Compat.MyId);

    public static void Guard(int pid)
    {
        try { using var p = Process.GetProcessById(pid); p.WaitForExit(); } catch { /* already gone */ }
        Thread.Sleep(300);
        if (!Directory.Exists(Settings.Dir)) { NoLog = true; Restore("removed"); return; }   // uninstalled in the meantime: leave no new trace
        bool clean = File.Exists(Note("clean", pid));
        if (!clean) Restore("the bar ended without tidying up");
        if (File.Exists(Note("away", pid))) return;
        if (clean && !File.Exists(Note("session", pid))) return;
        if (clean) { Thread.Sleep(SessionWait); Log("the sign-out was cancelled, starting again"); }
        else if (Held()) { Log("setup or update is at work, the guard starts nothing"); return; }
        else if (!MayStartAgain()) { Log("it crashed too often, the Windows taskbar stays"); return; }
        else Thread.Sleep(1500);
        if (Held()) return;
        try { Process.Start(Me("--autostart")); } catch (Exception ex) { Log("start again: " + ex.Message); }
    }
#if KITTY_TEST
    const int SessionWait = 3000;
#else
    const int SessionWait = 45000;
#endif

    /// at most two new starts within ten minutes
    static bool MayStartAgain()
    {
        var f = Path.Combine(Settings.Dir, "crashes.txt");
        var times = new List<DateTime>();
        try { if (File.Exists(f)) times = File.ReadAllLines(f).Select(l => DateTime.Parse(l, System.Globalization.CultureInfo.InvariantCulture)).Where(t => Math.Abs((DateTime.Now - t).TotalMinutes) < 10).ToList(); } catch { }
        if (times.Count >= 2) return false;
        times.Add(DateTime.Now);
        try { File.WriteAllLines(f, times.Select(t => t.ToString("s", System.Globalization.CultureInfo.InvariantCulture)).ToArray()); return true; } catch { return false; }
    }

    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr hwnd, uint min, uint max);
#if KITTY_TEST
    [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
#endif
}

/// The taskbar of Windows itself.
internal static class WindowsBar
{
    public struct Area { public string Screen; public int L, T, R, B, WL, WT, WR, WB; }   // a screen and the part of it that windows may use

#if KITTY_TEST
    // In the test build it is made of paper: a small file the tests look at. The real one is never touched.
    public class Paper
    {
        public bool There { get; set; } = true;
        public bool Visible { get; set; } = true;
        public int State { get; set; } = 2;
        public bool Snap { get; set; } = true;
        public string Work { get; set; } = "\\\\.\\DISPLAY1 -901,-1080,1019,0 -901,-1080,1019,-48;\\\\.\\DISPLAY2 0,0,1920,1080 0,0,1920,1032";
        public string Free { get; set; } = "";   // what this paper Explorer gives back when the bar is gone
        public int Stubborn { get; set; }        // 0: by itself, 1: only after the nudge, 2: only set by hand
    }
    public static string PaperFile => Path.Combine(Settings.Dir, "paper.json");
    public static Paper Look() { for (int i = 0; ; i++) try { return File.Exists(PaperFile) ? Json.Read<Paper>(File.ReadAllText(PaperFile)) ?? new() : new(); } catch when (i < 50) { Thread.Sleep(20); } }
    static void Change(Action<Paper> a) { var p = Look(); a(p); for (int i = 0; ; i++) try { File.WriteAllText(PaperFile, Json.Write(p)); return; } catch when (i < 50) { Thread.Sleep(20); } }
    static void Freed(Paper p) { if (p.Free.Length > 0) p.Work = p.Free; }

    public static bool There => Look().There;
    public static int State { get => Look().State; set => Change(p => { if (p.Stubborn == 1 && p.Visible && p.State != value) Freed(p); p.State = value; }); }
    public static bool Snap { get => Look().Snap; set => Change(p => p.Snap = value); }
    public static List<Area> Areas() => Parse(Look().Work);
    static void SetArea(Area a) => Change(p => p.Work = Text(Parse(p.Work).Select(x => x.Screen == a.Screen ? a : x)));
    public static void Show() => Change(p => { p.Visible = true; if (p.Stubborn == 0) Freed(p); });
    /// what the real bar does to Windows: hides the taskbar and takes a strip at the bottom of every screen
    public static void Hide() => Change(p =>
    {
        if (p.Visible) p.Free = p.Work;
        p.Visible = false; p.State = 1; p.Snap = false;
        p.Work = Text(Parse(p.Work).Select(x => { x.WB = x.B - 58; return x; }));
    });
#else
    public static bool There => Native.MainTaskbar() != IntPtr.Zero;
    public static int State { get => Native.GetTaskbarState(); set => Native.SetTaskbarState(value); }
    public static bool Snap { get => SnapManager.GetWindowsDragSnap() != 0; set => SnapManager.SetWindowsDragSnap(value); }
    public static List<Area> Areas() => FromWindows();
    static void SetArea(Area a) => Native.SetWorkArea(a.WL, a.WT, a.WR, a.WB);
    public static void Show()
    {
        foreach (var h in Native.TaskbarWindows()) Native.ShowWindow(h, Native.SW_SHOW);
        // apps put their little icons back into the Windows taskbar
        Native.SendNotifyMessage((IntPtr)0xFFFF, Native.RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
    }
#endif

    public static List<Area> FromWindows() => SnapManager.Monitors().OrderBy(m => m.Device, StringComparer.Ordinal).Select(m => new Area
    {
        Screen = m.Device, L = m.Bounds.left, T = m.Bounds.top, R = m.Bounds.right, B = m.Bounds.bottom, WL = m.Work.left, WT = m.Work.top, WR = m.Work.right, WB = m.Work.bottom,
    }).ToList();
    public static string Text(IEnumerable<Area> all) => string.Join(";", all.Select(a => $"{a.Screen} {a.L},{a.T},{a.R},{a.B} {a.WL},{a.WT},{a.WR},{a.WB}"));
    public static List<Area> Parse(string s)
    {
        var all = new List<Area>();
        foreach (var x in s.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var p = x.Split(' ');
            var n = (p[1] + "," + p[2]).Split(',').Select(int.Parse).ToArray();
            all.Add(new Area { Screen = p[0], L = n[0], T = n[1], R = n[2], B = n[3], WL = n[4], WT = n[5], WR = n[6], WB = n[7] });
        }
        return all;
    }
    public static string WorkAreas() => Text(Areas());

    /// Explorer frees the strip of an ended bar a moment later. If it forgets, it gets a nudge, and at last the old area is set by hand.
    public static string FreeAreaBack(Safety.Saved st)
    {
        List<Area> was;
        try { was = Parse(st.Work); } catch { was = new(); }
        if (was.Count == 0) return "not known";
        string want = Text(was), how = "";
        string Screens(IEnumerable<Area> all) => string.Join(";", all.Select(a => $"{a.Screen} {a.L},{a.T},{a.R},{a.B}"));
        for (int i = 0; i < 24; i++)
        {
            var now = Areas();
            if (Text(now) == want) return "as before" + how;
            if (Screens(now) != Screens(was)) return "other screens than at the start, left to Windows: " + Text(now);
            if (i == 10) { how = " (after a nudge)"; State = st.TaskbarState ^ 1; Thread.Sleep(150); State = st.TaskbarState; }
            if (i == 18) { how = " (set by hand)"; foreach (var a in was) SetArea(a); }
            Thread.Sleep(125);
        }
        return "NOT as before: " + WorkAreas() + " instead of " + want;
    }
}
