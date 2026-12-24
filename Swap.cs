using System.Diagnostics;

namespace KittyTaskbar;

/// Changing over to a new version, with a way back at every step.
///   P       the program folder          P.next  the new version, checked and complete
///   P.old   the version before          P.run   a copy of the new version the helper runs from
/// The helper waits for the bar to end, renames P to P.old and P.next to P, starts the new bar and waits
/// for its "I am up". Without that within 30 seconds the old folder comes back and is started again.
internal static class Swap
{
    public static string Next(string p) => p + ".next";
    public static string Old(string p) => p + ".old";
    public static string Run(string p) => p + ".run";
    static string Up(string p) => p + ".up";
    static string Exe(string p) => Path.Combine(p, Package.Exe);
#if KITTY_TEST
    static readonly int WaitSeconds = int.TryParse(Environment.GetEnvironmentVariable("KITTY_WAIT"), out int s) ? s : 30;
#else
    const int WaitSeconds = 30;
#endif

    public static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static bool Try(Action a, int seconds = 20)
    {
        for (int i = 0; i < seconds * 4; i++) { try { a(); return true; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(250); } }
        return false;
    }

    public static void Remove(string dir) { if (Directory.Exists(dir)) Try(() => Directory.Delete(dir, true), 5); }

    /// from the running bar, after P.next is complete: starts the helper, then the bar ends itself
    public static void Begin(string p)
    {
        Remove(Run(p));
        CopyDir(Next(p), Run(p));
        Installer.RunOnce(p);   // power cut halfway: finished at the next sign-in
        Process.Start(Compat.Command(Exe(Run(p)), "--swap", Compat.MyId.ToString(), p, "--home", Settings.Dir));
    }

    /// the helper itself
    public static int Helper(int barPid, string p)
    {
        Safety.Hold(true);   // if the new version crashes, its guard must not start it again while the old one comes back
        try { return Change(barPid, p); } finally { Safety.Hold(false); }
    }

    static int Change(int barPid, string p)
    {
        App.Log("update: helper waits for the bar");
        try { using var b = Process.GetProcessById(barPid); if (!b.WaitForExit(60000)) { App.Log("update: the bar did not end, nothing changed"); return 1; } } catch (ArgumentException) { }
        Remove(Old(p));
        var set = Path.Combine(Settings.Dir, "settings.json");
        try { if (File.Exists(set)) File.Copy(set, set + ".before-update", true); } catch { }
        if (!Try(() => Directory.Move(p, Old(p)))) { App.Log("update: folder in use, nothing changed"); Start(p, "--update-failed"); return 1; }
#if KITTY_TEST
        if (File.Exists(Path.Combine(Next(p), "test-stop-halfway"))) Environment.Exit(99);
#endif
        if (!Try(() => Directory.Move(Next(p), p))) { App.Log("update: could not put the new version in place"); return Back(p, null); }
        try { File.Delete(Up(p)); } catch { }
        var np = Start(p, "--up", Up(p));
        for (int i = 0; i < WaitSeconds * 4; i++)
        {
            if (File.Exists(Up(p)))
            {
                try { File.Delete(Up(p)); } catch { }
                Remove(Old(p));
                Installer.RunOnce(null); Installer.Refresh(p);
                App.Log("update: the new version is up");
                return 0;
            }
            if (np == null || np.HasExited) break;
            Thread.Sleep(250);
        }
        App.Log("update: the new version did not start, going back");
        return Back(p, np);
    }

    static int Back(string p, Process? np)
    {
        try { if (np is { HasExited: false }) { np.Kill(); np.WaitForExit(5000); } } catch { }
        Thread.Sleep(1500);   // its guard brings the Windows taskbar back in the meantime
        if (Directory.Exists(p) && !Try(() => Directory.Move(p, Next(p) + ".bad"))) { App.Log("update: cannot clear the folder"); return 2; }
        Try(() => Directory.Move(Old(p), p));
        var set = Path.Combine(Settings.Dir, "settings.json");
        try { if (File.Exists(set + ".before-update")) File.Copy(set + ".before-update", set, true); } catch { }
        Installer.RunOnce(null);
        Remove(Next(p) + ".bad"); Remove(Next(p));
        Start(p, "--update-failed");
        return 1;
    }

    /// after a power cut or a stopped helper: whichever complete version exists is put in place
    public static int Recover(string p)
    {
        App.Log("update: tidying up after an interrupted change");
        if (!File.Exists(Exe(p)))
        {
            Remove(p);
            if (File.Exists(Exe(Old(p)))) Try(() => Directory.Move(Old(p), p));
            else if (File.Exists(Exe(Next(p)))) Try(() => Directory.Move(Next(p), p));
        }
        Start(p);
        return File.Exists(Exe(p)) ? 0 : 1;
    }

    /// the bar tidies the leftovers once it runs well
    public static void Clean(string p) { foreach (var d in new[] { Next(p), Next(p) + ".bad", Old(p), Run(p), p + ".download" }) Remove(d); }

    static Process? Start(string p, params string[] args)
    {
        try
        {
            return Process.Start(Compat.Command(Exe(p), args.Concat(new[] { "--home", Settings.Dir }).ToArray()));
        }
        catch (Exception ex) { App.Log("update: start failed: " + ex.Message); return null; }
    }
}