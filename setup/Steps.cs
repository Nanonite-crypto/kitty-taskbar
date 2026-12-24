using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace KittyTaskbar;

internal static partial class Places { static string? Scratch => Steps.Home; }

/// something went wrong and everything was put back: Words is what she reads, the rest goes into the notes
internal sealed class SetupException : Exception
{
    public readonly string Words;
    public SetupException(string words, string detail, Exception? inner = null) : base(detail, inner) { Words = words; }
}

/// What the setup does, with a way back at every step. No window in here, so the tests can run it by itself.
///   P        %LOCALAPPDATA%\Programs\KittyTaskbar, or wherever she moved it
///   P.next   the new files, checked and complete        P.old   the version before, kept until the new one is up
/// Everything outside of P is written and removed by the program itself (--register, --uninstall).
internal static class Steps
{
#if KITTY_TEST
    public static string? Home, To, From;      // settings folder, program folder and package folder of a test
    public static string KeyX = ReleaseKey.X, KeyY = ReleaseKey.Y;
    static readonly int WaitSeconds = int.TryParse(Environment.GetEnvironmentVariable("KITTY_WAIT"), out int s) ? s : 60;
#else
    public const string? Home = null, To = null;
    const string KeyX = ReleaseKey.X, KeyY = ReleaseKey.Y;
    const int WaitSeconds = 60;
#endif
    static string SettingsDir => Home ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Places.Name);
    static string Exe(string p) => Path.Combine(p, Package.Exe);

    // ------------------------------------------------------------------ notes, for whoever helps her from afar
    public static string NotesFile => Path.Combine(Home ?? Path.GetTempPath(), "KittyTaskbarSetup.log");
    public static void Note(string s) { try { File.AppendAllText(NotesFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.f} {s}\r\n"); } catch { } }

    // ------------------------------------------------------------------ the package inside this program
    static Stream Inside(string name)
    {
#if KITTY_TEST
        if (From != null) return File.OpenRead(Path.Combine(From, name));
#endif
        return Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new PackageException(Trouble.BadFile, name + " is missing");
    }
    static byte[] Bytes(string name) { using var s = Inside(name); var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }

    /// signature first, then size and hash
    public static Manifest Check(out MemoryStream zip)
    {
        var m = Package.Read(Bytes(Package.JsonName), Bytes(Package.SigName), KeyX, KeyY);
        zip = new MemoryStream(Bytes(Package.ZipName));
        Package.CheckZip(zip, m);
        return m;
    }
    static Version? _mine;
    public static Version Mine { get { try { return _mine ??= Check(out _).Version; } catch { return Package.Norm(typeof(Steps).Assembly.GetName().Version); } } }

    // ------------------------------------------------------------------ what is there already
    public static string Folder => To ?? (Places.Value(Places.AppKey, "InstallLocation") is string p && File.Exists(Exe(p)) && OurName(p) ? p.TrimEnd('\\') : Places.Standard);
    static bool OurName(string p) => Path.GetFileName(p.TrimEnd('\\')).Equals(Places.Name, StringComparison.OrdinalIgnoreCase);
    /// null = nothing there
    public static Version? Installed
    {
        get
        {
            try { var f = Exe(Folder); return File.Exists(f) && Version.TryParse(FileVersionInfo.GetVersionInfo(f).ProductVersion, out var v) ? Package.Norm(v) : null; }
            catch { return null; }
        }
    }
    /// a first start of the setup suggests "on"; later on it shows what is really set
    public static bool WantsStart { get { try { return Installed == null || Places.StartsWithWindows; } catch { return true; } } }

    /// Somebody unpacked the program by hand before and it runs from that folder: the full name of its exe.
    /// "" = a bar runs, but nobody can say from where. null = no bar runs, or only the installed one.
    static string? RunsElsewhere(string p)
    {
        try
        {
            if (!Mutex.TryOpenExisting(Places.Named("Main"), out var bar)) return null;
            bar.Dispose();
            var id = Regex.Match(File.ReadAllText(Path.Combine(SettingsDir, "state.json")), "\"Pid\":\\s*(\\d+)").Groups[1].Value;
            using var x = Process.GetProcessById(int.Parse(id));
            var exe = x.MainModule.FileName;
            return exe.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase) ? null : exe;
        }
        catch (Exception ex) { Note("a bar runs, but where? " + ex.Message); return ""; }
    }

    // ------------------------------------------------------------------ small tools
    static bool Try(Action a, double seconds)
    {
        for (var t = Stopwatch.StartNew(); ; Thread.Sleep(200))
            try { a(); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { if (t.Elapsed.TotalSeconds > seconds) { Note(ex.Message); return false; } }
    }
    static bool Remove(string dir) => !Directory.Exists(dir) || Try(() => Directory.Delete(dir, true), 6);

    static ProcessStartInfo Command(string p, params string[] args) => CommandOf(Exe(p), args);
    static ProcessStartInfo CommandOf(string exe, params string[] args) => Compat.Command(exe, Home == null ? args : args.Concat(new[] { "--home", Home }).ToArray());
    static int Run(string p, int seconds, params string[] args)
    {
        Note("program: " + string.Join(" ", args));
        using var x = Process.Start(Command(p, args))!;
        if (!x.WaitForExit(seconds * 1000)) { try { x.Kill(); } catch { } Note("did not end"); return -99; }
        if (x.ExitCode != 0) Note("exit code " + x.ExitCode);
        return x.ExitCode;
    }

    /// tells the guard of a running bar that the setup is at work: it gives the Windows taskbar back, but starts nothing
    static void Hold(bool on)
    {
        var f = Path.Combine(SettingsDir, "hold");
        try { if (on) { Directory.CreateDirectory(SettingsDir); File.WriteAllText(f, "1"); } else File.Delete(f); } catch (Exception ex) { if (on || ex is not DirectoryNotFoundException) Note("hold: " + ex.Message); }
    }

    static string Words(Exception ex) => ex switch
    {
        SetupException s => s.Words,
        PackageException { Kind: Trouble.Disk } => "I could not write to the disk. Maybe it is full?",
        PackageException => "This setup file arrived damaged, so I did not use it. Please download it once more.",
        Win32Exception { NativeErrorCode: 225 or 226 } => "A virus scanner stopped the program before it could start.",
        Win32Exception { NativeErrorCode: 1260 or 4551 or 4556 } => "Windows does not let this program start. The reason is usually \"Smart App Control\" in Windows Security.",
        UnauthorizedAccessException or IOException => "Windows did not let me write into the program folder.",
        _ => "Something unexpected happened.",
    };
    const string InUse = "A file of the version you have is still in use. Please restart the computer and open this setup once more.";

    // ------------------------------------------------------------------ install, update, install again
    public static void Install(bool withWindows, Action<double, string> tell)
    {
        try { DoInstall(withWindows, tell); Note("done"); }
        catch (Exception ex) { Note("FAILED: " + ex); throw ex as SetupException ?? new SetupException(Words(ex), ex.Message, ex); }
    }

    static void DoInstall(bool withWindows, Action<double, string> tell)
    {
        tell(0.02, "Looking whether everything is here");
        var m = Check(out var zip);
        string p = Folder, next = p + ".next", old = p + ".old", settings = Path.Combine(SettingsDir, "settings.json"), aside = settings + ".before-update";
        var was = Installed;
        bool had = File.Exists(Exe(p)), hers = File.Exists(settings), started = false;
        var loose = RunsElsewhere(p);
        Note($"setup {m.Version}, there is {was?.ToString() ?? "nothing"} in {p}, start with Windows {withWindows}, Windows {Environment.OSVersion.Version}{(loose != null ? ", a bar runs from " + loose : "")}{(hers ? ", settings are there" : "")}");
        if (was != null && was > m.Version) throw new SetupException($"You already have a newer version ({was}), so I left it alone.", "newer one installed");
        bool wasStarting = had && Places.StartsWithWindows;

        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        Package.Unpack(zip, next, x => tell(0.05 + 0.3 * x, "Unpacking"));
        Hold(true);
        try
        {
            if (had || loose != null)
            {
                tell(0.38, "Asking the bar that runs now to make room");
                if (Run(had ? p : next, 40, "--quit") == -99) throw new SetupException(InUse, "the running bar did not end");
                started = true;   // whatever happens now, a bar has to run again at the end
            }
            if (hers) Try(() => File.Copy(settings, aside, true), 3);
            Remove(old);
            tell(0.5, "Putting everything in its place");
            if (Directory.Exists(p) && !Try(() => Directory.Move(p, old), 15)) throw new SetupException(InUse, "the program folder is in use");
            if (!Try(() => Directory.Move(next, p), 15)) throw new SetupException(Words(new IOException()), "the new folder could not be put in place");
            if (Run(p, 40, withWindows ? new[] { "--register" } : new[] { "--register", "--no-autostart" }) is not 0 and var code) throw new SetupException("Something unexpected happened.", "register: " + code);
            tell(0.62, "Waking Mirabelle up");
            started = true;
            Start(p, x => tell(0.62 + 0.36 * x, "Waking Mirabelle up"));
        }
        catch (Exception ex)
        {
            Note("going back: " + ex.Message);
            tell(0.9, "Putting everything back as it was");
            try { Back(p, next, old, had, started, wasStarting, settings, aside, hers, loose); } catch (Exception e) { Note("going back: " + e); }
            throw;
        }
        finally { Hold(false); }
        Remove(old); Remove(next);
        try { File.Delete(aside); } catch { }
        tell(1, "Done");
    }

    /// starts the bar and waits until it says that it stands on the screen
    static void Start(string p, Action<double> tell)
    {
        var up = p + ".up";
        try { File.Delete(up); } catch { }
        try
        {
            using var bar = Process.Start(Command(p, "--up", up, "--by-setup"))!;
            for (var t = Stopwatch.StartNew(); t.Elapsed.TotalSeconds < WaitSeconds; Thread.Sleep(150))
            {
                if (File.Exists(up)) { Note($"the bar is up after {t.Elapsed.TotalSeconds:0.0} s"); return; }
                if (bar.HasExited) throw new SetupException("The new bar did not want to start on this computer.", "the bar ended with code " + bar.ExitCode);
                tell(1 - Math.Exp(-t.Elapsed.TotalSeconds / 4));
            }
            throw new SetupException("The new bar did not want to start on this computer.", $"the bar was not up after {WaitSeconds} s");
        }
        finally { try { File.Delete(up); } catch { } }
    }

    static void Back(string p, string next, string old, bool had, bool started, bool wasStarting, string settings, string aside, bool hers, string? loose)
    {
        void SettingsBack() { try { if (File.Exists(aside)) { File.Copy(aside, settings, true); File.Delete(aside); } } catch (Exception ex) { Note(ex.Message); } }
        bool newInPlace = !had || Directory.Exists(old);   // old = the version from before, moved aside
        if (newInPlace && File.Exists(Exe(p))) Run(p, 40, "--quit");   // ends the new bar if it hangs, the Windows taskbar comes back
        if (!had)
        {
            // settings that were here before this setup are hers and stay, with everything beside them
            if (File.Exists(Exe(p))) { try { if (hers) Run(p, 40, "--restore"); else Run(p, 60, "--uninstall", "--quiet"); } catch (Exception ex) { Note(ex.Message); } }
            Sweep(p, !hers);
            SettingsBack();
            if (started && File.Exists(loose)) using (Process.Start(CommandOf(loose!, "--autostart"))) { }
            return;
        }
        if (newInPlace)
        {
            if (Directory.Exists(p) && !Try(() => Directory.Move(p, next + ".bad"), 15)) throw new IOException("the new version cannot be taken away");
            if (!Try(() => Directory.Move(old, p), 15)) throw new IOException("the old version cannot be put back");
            SettingsBack();
            Run(p, 40, wasStarting ? new[] { "--register" } : new[] { "--register", "--no-autostart" });
            Remove(next + ".bad");
        }
        Remove(next);
        if (started) using (Process.Start(Command(p, "--autostart"))) { }
    }

    // ------------------------------------------------------------------ take it off again
    public static void Uninstall(Action<double, string> tell)
    {
        try
        {
            string p = Folder;
            Note("removing " + p);
            tell(0.1, "Bringing the Windows taskbar back");
            if (File.Exists(Exe(p)))
                try { Run(p, 60, "--uninstall", "--quiet"); } catch (Exception ex) { Note("the program could not do it: " + ex.Message); }
            tell(0.6, "Tidying up");
            for (int i = 0; i < 100 && Directory.Exists(p); i++) { tell(0.6 + 0.003 * i, "Tidying up"); Thread.Sleep(150); }   // the program folder goes a moment after the program ended
            if (!Sweep(p)) throw new SetupException("The Windows taskbar is back and Kitty Taskbar does not start any more, but a few files are still in use. They can be deleted after a restart: " + p, "files in use");
            tell(1, "Done");
            Note("removed");
        }
        catch (Exception ex) { Note("FAILED: " + ex); throw ex as SetupException ?? new SetupException(Words(ex), ex.Message, ex); }
    }

    /// whatever is still there although the program should have removed it (a half installation, a missing file)
    static bool Sweep(string p, bool settingsToo = true)
    {
        try { Places.Clear(); } catch (Exception ex) { Note("sweeping: " + ex.Message); }
        bool all = true;
        foreach (var d in new[] { p, p + ".next", p + ".next.bad", p + ".old", p + ".run", p + ".download" })
            if (OurName(p)) all &= Remove(d);
        try { File.Delete(p + ".up"); } catch { }
        if (settingsToo && Directory.Exists(SettingsDir) && !Try(() => Directory.Delete(SettingsDir, true), 3)) Note("settings folder in use");
        return all;
    }

    // ------------------------------------------------------------------ started "as administrator"
    /// Everything belongs to her own account, and a bar with admin rights would start her programs with admin rights.
    /// So the desktop is asked to open this file again as the normal user. False = that did not work, go on as it is.
    public static bool AgainAsNormalUser()
    {
        try
        {
            using (var me = WindowsIdentity.GetCurrent()) if (!new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator)) return false;
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            int window = 0;
            dynamic desktop = shell.Windows().FindWindowSW(0, null, 8, ref window, 1);
            var exe = Assembly.GetExecutingAssembly().Location;
            desktop.Document.Application.ShellExecute(exe, "--again", Path.GetDirectoryName(exe), "open", 1);
            return true;
        }
        catch (Exception ex) { Note("as normal user: " + ex.Message); return false; }
    }
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
