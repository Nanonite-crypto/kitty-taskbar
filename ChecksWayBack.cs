#if KITTY_TEST
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace KittyTaskbar;

/// Every way a bar can end. The program is the real one with its real guard, helper commands, notes and restore key;
/// only the taskbar of Windows is made of paper (WindowsBar.Paper), so nothing on this computer changes.
internal static partial class Checks
{
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool CreateHardLink(string name, string of, IntPtr zero);

    /// one test program in a folder of its own, with a paper taskbar of its own
    sealed class Desk
    {
        public readonly string Root, Exe, Home;
        public readonly WindowsBar.Paper Before = new();
        public Process Bar = null!;
        public Desk(int no, string how, Action<WindowsBar.Paper>? change)
        {
            Root = Path.Combine(_dir, "back", no.ToString("00"));
            var p = Path.Combine(Root, "KittyTaskbar");
            Exe = Path.Combine(p, Package.Exe); Home = Path.Combine(Root, "home");
            // the same files under another name: a virus scanner does not have to read twenty fresh copies
            Directory.CreateDirectory(p);
            foreach (var f in Directory.GetFiles(Installer.Home)) { var to = Path.Combine(p, Path.GetFileName(f)); if (!CreateHardLink(to, f, IntPtr.Zero)) File.Copy(f, to); }
            File.WriteAllText(Path.Combine(p, "fake-bar.txt"), how);
            Directory.CreateDirectory(Home);
            change?.Invoke(Before);
            Put(Before);
        }
        string File_ => Path.Combine(Home, "paper.json");
        public void Put(WindowsBar.Paper p) => File.WriteAllText(File_, Json.Write(p));
        public WindowsBar.Paper Paper { get { for (int i = 0; ; i++) try { return Json.Read<WindowsBar.Paper>(File.ReadAllText(File_))!; } catch when (i < 50) { Thread.Sleep(20); } } }

        public Process Run(params string[] args) => Process.Start(Compat.Command(Exe, args.Concat(new[] { "--home", Home }).ToArray()))!;
        public int Command(params string[] args) { using var p = Run(args); return p.WaitForExit(25000) ? p.ExitCode : -99; }
        public int BarId => Json.Read<Safety.Saved>(ReadIn(Home, "state.json"))?.Pid ?? 0;
        public List<Process> Alive => Process.GetProcessesByName("KittyTaskbar").Where(x => { try { return x.Id != Compat.MyId && x.MainModule.FileName.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; } }).ToList();
        public void Kill(Func<Process, bool> which) { foreach (var x in Alive.Where(which)) { try { x.Kill(); x.WaitForExit(3000); } catch { } } }

        /// the bar is up and the Windows taskbar is out of the way
        public string Up(int not = 0) => Until(() => ReadIn(Home, "taskbar.log").Has("up, version") && BarId != not && Alive.Any(x => x.Id == BarId) && !Paper.Visible && Paper.State == 1 && Paper.Work != Before.Work, 15) ? "" : "it did not come up";
        public string Back(double seconds)
        {
            bool Same(WindowsBar.Paper p) => p.Visible && p.State == Before.State && p.Snap == Before.Snap && p.Work == Before.Work;
            if (Until(() => Same(Paper), seconds)) return "";
            var q = Paper;
            return $"not as before after {seconds} s: visible {q.Visible}, state {q.State} (was {Before.State}), snapping {q.Snap} (was {Before.Snap}), free area {q.Work}";
        }
        public string NobodyRuns(double after)
        {
            if (!Until(() => Alive.Count == 0, 10)) return Alive.Count + " still running";
            Thread.Sleep((int)(after * 1000));
            return Alive.Count == 0 ? "" : "something was started again";
        }
        public void RestoreKey() => PostThreadMessage(uint.Parse(ReadIn(Home, "hotkey-thread.txt")), 0x0312, (IntPtr)1, IntPtr.Zero);
        /// the question Windows asks every window before a sign-out
        public void SignOut()
        {
            uint me = (uint)BarId;
            EnumWindows((h, l) =>
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (pid != me) return true;
                var c = new StringBuilder(200); GetClassName(h, c, 200);
                if (c.ToString().StartsWith("HwndWrapper[")) SendMessageTimeout(h, 0x0011, IntPtr.Zero, IntPtr.Zero, 2, 5000, out _);
                return true;
            }, IntPtr.Zero);
        }
        public bool Logged(string words) => ReadIn(Home, "taskbar.log").Has(words);
    }

    static double Slowest(string root)
    {
        double worst = 0;
        foreach (var f in Directory.GetFiles(root, "taskbar.log", SearchOption.AllDirectories))
        {
            DateTime? from = null;
            foreach (var l in File.ReadAllLines(f))
            {
                if (l.Length < 23 || !DateTime.TryParseExact(l.Substring(0, 21), "yyyy-MM-dd HH:mm:ss.f", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) continue;
                if (l.EndsWith(" ending")) from = t;
                else if (from != null && l.Has("the Windows taskbar is back")) { worst = Math.Max(worst, (t - from.Value).TotalSeconds); from = null; }
            }
        }
        return worst;
    }

    static void WayBack()
    {
        var todo = new List<(string what, Task<string> run)>();
        using var few = new SemaphoreSlim(4);
        int no = 0;
        void Case(string what, string how, Func<Desk, string> test, Action<WindowsBar.Paper>? change = null, params string[] args)
        {
            int n = ++no;
            todo.Add((what, Task.Factory.StartNew(() =>
            {
                Desk d = null!;
                string bad;
                few.Wait();
                try { d = new Desk(n, how, change); d.Bar = d.Run(args); bad = test(d); } catch (Exception ex) { bad = ex.ToString(); }
                finally { if (d != null) EndAll(d.Root); few.Release(); }
                return bad.Length == 0 ? "" : bad + "\n" + ReadIn(d!.Home, "taskbar.log");
            }, TaskCreationOptions.LongRunning)));
        }
        static string All(params Func<string>[] steps) { foreach (var s in steps) if (s() is { Length: > 0 } bad) return bad; return ""; }
        static string If(bool ok, string bad) => ok ? "" : bad;

        // the two screens as Windows reports them, read by our code and by Windows Forms
        Same("both screens and their free areas are read right",
            string.Join(";", System.Windows.Forms.Screen.AllScreens.OrderBy(s => s.DeviceName, StringComparer.Ordinal).Select(s => $"{s.DeviceName} {s.Bounds.Left},{s.Bounds.Top},{s.Bounds.Right},{s.Bounds.Bottom} {s.WorkingArea.Left},{s.WorkingArea.Top},{s.WorkingArea.Right},{s.WorkingArea.Bottom}")),
            WindowsBar.Text(WindowsBar.FromWindows()));

        Case("ended normally: everything as before, nobody left running", "ok", d => All(
            () => d.Up(),
            () => If(d.Command("--quit") == 0, "--quit failed"),
            () => If(d.Bar.WaitForExit(100), "--quit came back too early"),
            () => d.Back(0.1), () => d.NobodyRuns(2.5)));
        Case("her taskbar hid itself and snapping was off: it is like that again", "ok", d => All(
            () => d.Up(), () => If(d.Command("--quit") == 0, "--quit failed"), () => d.Back(0.1)), p => { p.State = 1; p.Snap = false; });
        Case("killed: the guard gives it back and starts the bar again, twice; the third time the Windows taskbar stays", "ok", d =>
        {
            for (int i = 1; i <= 3; i++)
            {
                if (d.Up() is { Length: > 0 } bad) return bad + " (start " + i + ")";
                int id = d.BarId;
                d.Kill(x => x.Id == id);
                if (d.Back(4) is { Length: > 0 } b) return b + " (kill " + i + ")";
                if (i < 3 && d.Up(id) is { Length: > 0 } u) return u + " (again after kill " + i + ")";
            }
            return All(() => d.NobodyRuns(3), () => d.Back(0.1), () => If(d.Logged("it crashed too often"), "no word in the log"));
        });
        Case("bar and guard both killed: \"bring the Windows taskbar back\" does it", "ok", d => All(
            () => d.Up(), () => { d.Kill(x => x.Id != d.BarId); d.Kill(_ => true); return If(!d.Paper.Visible, "this test is wrong, it is back already"); },
            () => If(d.Command("--restore") == 0, "--restore failed"), () => d.Back(0.1), () => d.NobodyRuns(0)));
        Case("bar and guard both killed: the next start still knows how it was", "ok", d => All(
            () => d.Up(), () => { d.Kill(x => x.Id != d.BarId); d.Kill(_ => true); d.Run("--autostart"); return ""; },
            () => If(Until(() => d.Alive.Count == 2 && d.Logged("the last run did not tidy up"), 10), "the second start did not work"),
            () => d.Up(), () => If(d.Command("--quit") == 0, "--quit failed"), () => d.Back(0.1), () => d.NobodyRuns(2)));
        Case("restore key while all is well", "ok", d => All(
            () => d.Up(), () => { d.RestoreKey(); return ""; }, () => d.Back(3), () => If(d.Bar.WaitForExit(3000), "the bar still runs"), () => d.NobodyRuns(2.5)));
        Case("the bar hangs: restore key", "freeze", d => All(
            () => d.Up(), () => { Thread.Sleep(500); d.RestoreKey(); return ""; }, () => d.Back(9), () => If(d.Bar.WaitForExit(1000), "the bar still runs"), () => d.NobodyRuns(2.5)));
        Case("the bar hangs: ended from outside (update, uninstall)", "freeze", d => All(
            () => d.Up(), () => { Thread.Sleep(500); return If(d.Command("--quit") == 0, "--quit failed"); }, () => d.Back(4), () => d.NobodyRuns(2.5)));
        Case("an error in the middle of the start", "broken", d => All(
            () => If(d.Bar.WaitForExit(10000), "it still runs"), () => If(d.Bar.ExitCode == 1, "exit code " + d.Bar.ExitCode), () => d.Back(0.1), () => d.NobodyRuns(2.5)));
        Case("sign-out: given back at once; if the sign-out is cancelled the bar starts again", "ok", d =>
        {
            if (d.Up() is { Length: > 0 } bad) return bad;
            int id = d.BarId;
            d.SignOut();
            return All(() => d.Back(1.5), () => If(d.Bar.WaitForExit(2000), "the bar still runs"), () => d.Up(id));
        });
        Case("sign-out for real: the guard ends too, the next start is a normal one", "ok", d => All(
            () => d.Up(), () => { d.SignOut(); return ""; }, () => d.Back(1.5), () => { d.Kill(_ => true); d.Run("--autostart"); return ""; },
            () => d.Up(), () => If(!d.Logged("the last run did not tidy up"), "it thought of a crash"), () => If(d.Command("--quit") == 0, "--quit failed"), () => d.Back(0.1)));
        Case("Explorer forgets to free the strip: a nudge helps", "ok", d => All(
            () => d.Up(), () => If(d.Command("--quit") == 0, "--quit failed"), () => d.Back(0.1), () => If(d.Logged("after a nudge"), "no nudge")), p => p.Stubborn = 1);
        Case("not even the nudge helps: the free area of both screens is set by hand", "ok", d => All(
            () => d.Up(), () => If(d.Command("--quit") == 0, "--quit failed"), () => d.Back(0.1), () => If(d.Logged("set by hand"), "not by hand")), p => p.Stubborn = 2);
        Case("another screen was plugged in meanwhile: the free areas are left to Windows", "ok", d => All(
            () => d.Up(), () => { var p = d.Paper; p.Free = p.Work = "\\\\.\\DISPLAY9 0,0,2560,1440 0,0,2560,1392"; d.Put(p); return ""; },
            () => If(d.Command("--quit") == 0, "--quit failed"), () => If(d.Paper.Visible && d.Paper.Work.Has("2560,1392") && d.Logged("other screens"), d.Paper.Work)));
        Case("right after the sign-in the desktop is late: it waits, then starts", "ok", d => All(
            () => { Thread.Sleep(1500); return If(d.Alive.Count == 1 && d.Paper.Visible, "it did not wait"); },
            () => { var p = d.Paper; p.There = true; d.Put(p); return ""; }, () => d.Up(),
            () => If(d.Command("--quit") == 0, "--quit failed"), () => { d.Before.There = true; return d.Back(0.1); }), p => p.There = false, "--autostart");
        Case("ended while it waits for the desktop: nothing was touched", "ok", d => All(
            () => If(Until(() => d.Logged("not there yet"), 8), "it did not wait"), () => If(d.Command("--quit") == 0, "--quit failed"),
            () => If(d.Bar.WaitForExit(4000), "it still waits"), () => d.Back(0.1), () => d.NobodyRuns(1)), p => p.There = false, "--autostart");
        Case("Explorer is just starting again while the bar ends: it waits for the taskbar", "ok", d => All(
            () => d.Up(), () => { var p = d.Paper; p.There = false; d.Put(p); return ""; },
            () => { var q = d.Run("--quit"); Thread.Sleep(1500); if (!d.Paper.Visible) { var p = d.Paper; p.There = true; d.Put(p); return If(q.WaitForExit(12000), "--quit hangs"); } return "it did not wait"; },
            () => d.Back(3), () => d.NobodyRuns(1)));
        Case("a second start opens the settings, a second autostart does nothing", "ok", d => All(
            () => d.Up(), () => If(d.Command("--autostart") == 0, "exit code"), () => { Thread.Sleep(500); return If(!d.Logged("settings asked for"), "autostart opened the settings"); },
            () => { Thread.Sleep(3000); return If(d.Command() == 0, "exit code"); }, () => If(Until(() => d.Logged("settings asked for"), 3), "no settings"), () => If(d.Alive.Count == 2 && d.BarId == d.Bar.Id, "more than one bar"),
            () => If(d.Command("--quit") == 0, "--quit failed"), () => d.Back(0.1)));
        Case("the note of the last run is broken: the taskbar still comes back", "ok", d => All(
            () => d.Up(), () => { d.Kill(x => x.Id != d.BarId); d.Kill(_ => true); File.WriteAllText(Path.Combine(d.Home, "state.json"), "{\"Pid\":12"); return ""; },
            () => If(d.Command("--restore") == 0, "--restore failed"), () => If(d.Paper.Visible && d.Paper.State == 2 && d.Paper.Snap, "it is not back")));

        foreach (var (what, run) in todo) Is(what, run.Result.Length == 0, run.Result);
        Out.AppendLine("        slowest normal end, from the word \"ending\" to the taskbar being back: " + Slowest(Path.Combine(_dir, "back")).ToString("0.0", CultureInfo.InvariantCulture) + " s");
    }
}
#endif
