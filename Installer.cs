using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace KittyTaskbar;

internal static partial class Places { static string? Scratch => Installer.Scratch ? Settings.Dir : null; }

/// The program's side of being installed: start with Windows, start menu, desktop icon and the entry under Installed apps.
internal static class Installer
{
    /// true when the program runs with a folder of its own for tests
    public static bool Scratch;
    const string Name = Places.Name;
#if KITTY_TEST
    public static string? TestHome;
    public static string Home => TestHome ?? AppContext.BaseDirectory.TrimEnd('\\');
#else
    public static string Home => AppContext.BaseDirectory.TrimEnd('\\');
#endif
    static string ExeIn(string p) => Path.Combine(p, Package.Exe);

    /// a full command as Windows keeps it: the program in quotes, then its arguments
    static string Line(string p, params string[] args) => "\"" + ExeIn(p) + "\"" + string.Concat(args.Concat(Scratch ? new[] { "--home", Settings.Dir } : new string[0]).Select(x => " " + Compat.Quote(x)));

    // ------------------------------------------------------------------ start with Windows
    /// what really happens at the next sign-in
    public static bool StartsWithWindows
    {
        get { try { return Places.StartsWithWindows; } catch { return false; } }
        set
        {
            try
            {
                Places.Put(Places.RunKey, Name, value ? Line(Home, "--autostart") : null);
                if (!value || Places.OffInWindows) Places.Put(Places.SwitchKey, Name, null);
            }
            catch (Exception ex) { App.Log("start with Windows: " + ex.Message); }
        }
    }

    /// At every start of an installed program: its entries follow when the folder was moved, and start with Windows
    /// comes back if something removed it, but only if she wants it and did not switch it off in Windows.
    public static void Keep(Settings s)
    {
        try
        {
            if (Places.Value(Places.AppKey, "InstallLocation") is not string was) return;   // never installed: nothing is written
            if (!string.Equals(was.TrimEnd('\\'), Home, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(ExeIn(was))) return;   // another copy is the installed one
                App.Log("the program folder was moved, its entries follow");
                Entries(File.Exists(Places.DeskIcon));
            }
            var line = Line(Home, "--autostart");
            if (s.StartWithWindows && Places.Value(Places.RunKey, Name) as string != line) { Places.Put(Places.RunKey, Name, line); App.Log("start with Windows put right"); }
        }
        catch (Exception ex) { App.Log("keeping the entries: " + ex.Message); }
    }

    /// the command that finishes an interrupted update at the next sign-in; null when it is not needed any more
    public static void RunOnce(string? folder)
    {
        try { Places.Put(Places.OnceKey, Places.OnceName, folder == null ? null : Line(Swap.Run(folder), "--recover", folder)); }
        catch (Exception ex) { App.Log("run once: " + ex.Message); }
    }

    // ------------------------------------------------------------------ installed apps and start menu
    /// after an update: the version shown under Installed apps
    public static void Refresh(string p)
    {
        try
        {
            if (Places.Value(Places.AppKey, "InstallLocation") == null) return;
            Places.Put(Places.AppKey, "DisplayVersion", FileVersionInfo.GetVersionInfo(ExeIn(p)).ProductVersion ?? "");
        }
        catch (Exception ex) { App.Log("installed apps: " + ex.Message); }
    }

    /// called by the setup program once the files are in place
    public static void Register(bool withWindows)
    {
        var s = Settings.Load();
        s.StartWithWindows = withWindows;
        s.Save();
        StartsWithWindows = withWindows;
        Entries(true);
    }

    static void Entries(bool desktop)
    {
        using (var u = Places.User())
        using (var k = u.CreateSubKey(Places.AppKey))
        {
            k.SetValue("DisplayName", Places.Shown);
            k.SetValue("DisplayVersion", Updater.Current.ToString());
            k.SetValue("DisplayIcon", ExeIn(Home));
            k.SetValue("Publisher", Places.Shown);
            k.SetValue("InstallLocation", Home);
            k.SetValue("UninstallString", Line(Home, "--uninstall"));
            k.SetValue("QuietUninstallString", Line(Home, "--uninstall", "--quiet"));
            k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
            k.SetValue("EstimatedSize", (int)(new DirectoryInfo(Home).GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024));
        }
        var home = Scratch ? " --home " + Compat.Quote(Settings.Dir) : "";
        void Icon(string lnk, string args, short keys, string words)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(lnk)!); Shortcut.Write(lnk, ExeIn(Home), args.Trim(), keys, words); }
            catch (Exception ex) { App.Log("shortcut " + Path.GetFileName(lnk) + ": " + ex.Message); }
        }
        Icon(Places.MenuIcon, home, BackKeys, "Your kitten taskbar and search. " + BackKeysText + " brings it back.");
        Icon(Places.RestoreIcon, "--restore" + home, 0, "Ends Kitty Taskbar and shows the normal Windows taskbar");
        if (desktop) Icon(Places.DeskIcon, home, 0, "Brings Kitty Taskbar back");
    }

    // ------------------------------------------------------------------ the way back from Windows to the kitten
    /// Windows itself listens for these keys while nothing of ours runs, because the shortcut in the start menu carries them.
    /// Not Ctrl+Alt+Shift+T: that one belongs to the running bar and must stay free for it.
    internal const short BackKeys = (1 | 2 | 4) << 8 | 'K';   // Shift, Ctrl, Alt
    public const string BackKeysText = "Ctrl + Alt + Shift + K";
    static bool Ours(string lnk) => File.Exists(lnk) && string.Equals(Shortcut.Read(lnk).exe, ExeIn(Home), StringComparison.OrdinalIgnoreCase);

    /// one sentence that is true for this copy of the program, installed or not
    public static string HowToComeBack()
    {
        bool icon = false, keys = false;
        try { icon = Ours(Places.DeskIcon); keys = Ours(Places.MenuIcon) && Shortcut.Keys(Places.MenuIcon) == BackKeys; } catch (Exception ex) { App.Log("shortcuts: " + ex.Message); }
        return HowToComeBack(icon, keys);
    }
    internal static string HowToComeBack(bool icon, bool keys) =>
        icon && keys ? $"To bring {Places.Shown} back, double-click its icon on your desktop or press {BackKeysText}."
        : icon ? $"To bring {Places.Shown} back, double-click its icon on your desktop."
        : keys ? $"To bring {Places.Shown} back, press {BackKeysText} or open it from the start menu."
        : $"To bring {Places.Shown} back, open {Package.Exe} in its folder again.";

    /// ends the bar, gives the Windows taskbar back and removes every trace, settings included
    public static void Uninstall()
    {
        Safety.QuitRunning();
        Safety.Restore("uninstall");
        try { Places.Clear(); } catch (Exception ex) { App.Log("uninstall: " + ex.Message); }
        var home = Home;
        Safety.NoLog = true;
        try { if (Directory.Exists(Settings.Dir)) Directory.Delete(Settings.Dir, true); } catch { }
        Swap.Clean(home);
        // a program cannot delete itself: a hidden command window does it once we are gone (the goodbye may stay open for a while). Only a folder that is ours.
        if (!string.Equals(Path.GetFileName(home), Name, StringComparison.OrdinalIgnoreCase) || !File.Exists(ExeIn(home))) return;
        var last = new ProcessStartInfo("cmd.exe", "/d /c for /l %i in (1,1,900) do @if exist \"%KITTY_FOLDER%\\\" (ping -n 2 127.0.0.1 >nul & rmdir /s /q \"%KITTY_FOLDER%\" 2>nul)")
        { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };
        last.EnvironmentVariables["KITTY_FOLDER"] = home;   // not in the text of the command, so a folder name may hold any letter
        Process.Start(last);
    }
}

/// Shortcuts (.lnk) straight through Windows, so every letter a folder name can have works
internal static class Shortcut
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr data, int flags);
        void GetIDList(out IntPtr list); void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetHotkey(out short key); void SetHotkey(short key);
        void GetShowCmd(out int cmd); void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max, out int index); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, int zero); void Resolve(IntPtr window, int flags); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
    }

    static readonly string Start = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static void Write(string lnk, string exe, string args, short keys, string words)
    {
        var l = (IShellLink)new ShellLink();
        l.SetPath(exe); l.SetArguments(args); l.SetDescription(words); l.SetIconLocation(exe, 0); l.SetHotkey(keys);
        l.SetWorkingDirectory(Start);   // not the program folder: nothing may hold on to it when it is changed or removed
        ((IPersistFile)l).Save(lnk, true);
        Marshal.FinalReleaseComObject(l);
    }

    /// the key combination Windows starts it with; 0 = none
    public static short Keys(string lnk)
    {
        var l = (IShellLink)new ShellLink();
        try { ((IPersistFile)l).Load(lnk, 0); l.GetHotkey(out short k); return k; } finally { Marshal.FinalReleaseComObject(l); }
    }

    /// the program behind a shortcut and its arguments; empty for a Store app
    public static (string exe, string args) Read(string lnk)
    {
        var l = (IShellLink)new ShellLink();
        try
        {
            ((IPersistFile)l).Load(lnk, 0);
            StringBuilder p = new(1024), a = new(4096);
            l.GetPath(p, p.Capacity, IntPtr.Zero, 0);
            l.GetArguments(a, a.Capacity);
            return (p.ToString(), a.ToString());
        }
        finally { Marshal.FinalReleaseComObject(l); }
    }
}
