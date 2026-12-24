#if KITTY_TEST
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace KittyTaskbar;

/// Start with Windows: the entry is read back and started exactly as it is written, just as Windows does it at a sign-in.
/// Registry and start menu are files in the test folder, so nothing of this computer changes.
internal static partial class Checks
{
    static bool RunLine(string line)
    {
        var si = new STARTUPINFO { cb = Marshal.SizeOf(typeof(STARTUPINFO)) };
        if (!CreateProcess(null, new StringBuilder(line), IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, Path.GetTempPath(), ref si, out var pi)) return false;
        CloseHandle(pi.thread); CloseHandle(pi.process);
        return true;
    }
    static string? StartLine(string home) => Places.Value(Places.RunKey, "KittyTaskbar", home) as string;
    static int Do(string p, string home, params string[] args)
    {
        using var x = Process.Start(Compat.Command(Path.Combine(p, Package.Exe), args.Concat(new[] { "--home", home }).ToArray()))!;
        return x.WaitForExit(40000) ? x.ExitCode : -99;
    }
    static bool UpAgain(string home, string version = "1.0.0")
    {
        var log = Path.Combine(home, "taskbar.log");
        try { File.Delete(log); } catch { }
        return Until(() => ReadIn(home, "taskbar.log").Has("up, version " + version), 15);
    }

    static void StartWithWindows()
    {
        string root = Path.Combine(_dir, "start"), box = Path.Combine(root, "Zoë & Söhne 日本 (1)"), p = Path.Combine(box, "KittyTaskbar"), home = Path.Combine(root, "home of hers");
        Swap.CopyDir(Installer.Home, p);
        File.WriteAllText(Path.Combine(p, "fake-bar.txt"), "ok");
        string Exe(string dir) => Path.Combine(dir, Package.Exe);
        string Want(string dir) => $"\"{Exe(dir)}\" --autostart --home \"{home}\"";
        object? App_(string name) => Places.Value(Places.AppKey, name, home);
        void Quit(string dir) => Do(dir, home, "--quit");
        try
        {
            using (var b = Process.Start(Compat.Command(Exe(p), "--home", home))!) { UpAgain(home); Thread.Sleep(700); }
            Is("a copy that was never installed writes nothing", StartLine(home) == null && App_("DisplayName") == null);
            Quit(p);

            Same("the setup's step", 0, Do(p, home, "--register"));
            Same("the entry", Want(p), StartLine(home));
            Is("the entry under Installed apps", App_("DisplayName") as string == "Kitty Taskbar" && App_("DisplayVersion") as string == "1.0.0" && App_("InstallLocation") as string == p && App_("EstimatedSize") is int kb && kb > 100);
            string menu = Path.Combine(home, "menu", "Kitty Taskbar"), desk = Path.Combine(home, "desktop", "Kitty Taskbar.lnk");
            Is("two start menu entries, strange letters included", Shortcut.Read(Path.Combine(menu, "Kitty Taskbar.lnk")).exe == Exe(p) && Shortcut.Read(Path.Combine(menu, "Bring the Windows taskbar back.lnk")) is { } l2 && l2.exe == Exe(p) && l2.args.StartsWith("--restore"));
            Is("the icon on the desktop starts the bar and nothing else", Shortcut.Read(desk) is { } d1 && d1.exe == Exe(p) && d1.args == "--home \"" + home + "\"", Shortcut.Read(desk).ToString());
            Is("Ctrl + Alt + Shift + K lies on the start menu entry only, never the T", Shortcut.Keys(Path.Combine(menu, "Kitty Taskbar.lnk")) == 0x074B && Shortcut.Keys(desk) == 0 && Shortcut.Keys(Path.Combine(menu, "Bring the Windows taskbar back.lnk")) == 0);

            Is("started exactly as written: the bar comes up", RunLine(StartLine(home)!) && UpAgain(home));
            int id = Json.Read<Safety.Saved>(ReadIn(home, "state.json"))!.Pid;
            Is("Windows starts it a second time: still one bar, no window", RunLine(StartLine(home)!) && !Until(() => ReadIn(home, "taskbar.log").Has("settings asked for") || Json.Read<Safety.Saved>(ReadIn(home, "state.json"))!.Pid != id, 1.5));
            Process.GetProcessById(id).Kill();
            Is("after a crash the entry is still right", UpAgain(home) && StartLine(home) == Want(p));
            Quit(p);
            Same("after a normal end too", Want(p), StartLine(home));

            // back from Windows: the icon, clicked twice because the bar needs a moment
            string Icon() => $"\"{Shortcut.Read(desk).exe}\" {Shortcut.Read(desk).args}";
            try { File.Delete(Path.Combine(home, "taskbar.log")); } catch { }
            Is("the desktop icon brings the bar back; clicked three times: one bar, no settings window", RunLine(Icon()) && RunLine(Icon()) && Until(() => ReadIn(home, "taskbar.log").Has("up, version 1.0.0"), 15) && RunLine(Icon()) && !Until(() => ReadIn(home, "taskbar.log").Has("settings asked for"), 2) && ReadIn(home, "taskbar.log").Split((char)10).Count(l => l.Has("up, version")) == 1, ReadIn(home, "taskbar.log"));
            Thread.Sleep(1500);
            Is("clicked later while the bar runs: the settings open, nothing else happens", RunLine(Icon()) && Until(() => ReadIn(home, "taskbar.log").Has("settings asked for"), 3));
            string Words(string dir)
            {
                var (d0, s0) = (Settings.Dir, Installer.Scratch);
                try { Settings.Dir = home; Installer.Scratch = true; Installer.TestHome = dir; return App.GoodbyeWords(); } finally { Settings.Dir = d0; Installer.Scratch = s0; Installer.TestHome = null; }
            }
            Same("the goodbye says how to come back", "To bring Kitty Taskbar back, double-click its icon on your desktop or press Ctrl + Alt + Shift + K. It also comes by itself the next time you sign in.", Words(p));
            Same("for a copy that was never installed it says something else, and that is true too", "To bring Kitty Taskbar back, open KittyTaskbar.exe in its folder again.", Words(Installer.Home).Replace(" It also comes by itself the next time you sign in.", ""));
            Quit(p);

            string p2 = Path.Combine(root, "moved", "KittyTaskbar");
            Directory.CreateDirectory(Path.GetDirectoryName(p2)!);
            Is("(the folder can be moved)", Until(() => { Directory.Move(p, p2); return true; }, 10));
            using (Process.Start(Compat.Command(Exe(p2), "--home", home))) { }
            Is("she moved the program folder: started once by hand, the entry follows", UpAgain(home) && Until(() => StartLine(home) == Want(p2), 5) && App_("InstallLocation") as string == p2 && Shortcut.Read(Path.Combine(menu, "Kitty Taskbar.lnk")).exe == Exe(p2) && Shortcut.Read(desk).exe == Exe(p2) && Shortcut.Keys(Path.Combine(menu, "Kitty Taskbar.lnk")) == 0x074B, StartLine(home) ?? "none");
            Quit(p2);
            Is("and works", RunLine(StartLine(home)!) && UpAgain(home));
            Quit(p2);

            string p3 = Path.Combine(root, "copy", "KittyTaskbar");
            Swap.CopyDir(p2, p3);
            using (Process.Start(Compat.Command(Exe(p3), "--home", home))) { UpAgain(home); Thread.Sleep(700); }
            Same("a second copy does not take the entry away from the installed one", Want(p2), StartLine(home));
            Quit(p3);

            // the switches; Settings.Dir points at this home while they are used from here
            var (dir, sc) = (Settings.Dir, Installer.Scratch);
            try
            {
                Settings.Dir = home; Installer.Scratch = true;
                Is("the settings show it as on", Installer.StartsWithWindows);
                using (var u = Places.User()) using (var k = u.CreateSubKey(Places.SwitchKey)) k.SetValue("KittyTaskbar", new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 });
                Is("switched off in Windows itself: the settings show it as off", !Installer.StartsWithWindows);
                using (Process.Start(Compat.Command(Exe(p2), "--home", home))) { UpAgain(home); Thread.Sleep(700); }
                Is("and the program respects that", !Installer.StartsWithWindows && Places.Value(Places.SwitchKey, "KittyTaskbar") is byte[]);
                Quit(p2);
                using (var u = Places.User()) using (var k = u.CreateSubKey(Places.RunKey)) k.DeleteValue("KittyTaskbar", false);
                using (var u = Places.User()) using (var k = u.CreateSubKey(Places.SwitchKey)) k.DeleteValue("KittyTaskbar", false);
                using (Process.Start(Compat.Command(Exe(p2), "--home", home))) UpAgain(home);
                Is("something removed the entry: the next start puts it back", Until(() => StartLine(home) == Want(p2), 5));
                Quit(p2);
            }
            finally { Settings.Dir = dir; Installer.Scratch = sc; }

            Same("setup without the tick", 0, Do(p2, home, "--register", "--no-autostart"));
            using (Process.Start(Compat.Command(Exe(p2), "--home", home))) { UpAgain(home); Thread.Sleep(700); }
            Is("no entry, and no start puts it there", StartLine(home) == null && App_("DisplayName") != null);

            // uninstall while the bar runs
            Do(p2, home, "--register");
            Same("uninstall", 0, Do(p2, home, "--uninstall", "--quiet"));
            Is("settings, registry and start menu are gone", !Directory.Exists(home), string.Join(" ", Directory.Exists(home) ? Directory.GetFileSystemEntries(home) : new string[0]));
            Is("the program folder too, a moment later", Until(() => !Directory.Exists(p2), 25));
            Is("nothing of it runs", !Process.GetProcessesByName("KittyTaskbar").Any(x => { try { return x.MainModule.FileName.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; } }));
            Is("the other copy was not touched", File.Exists(Exe(p3)));
        }
        finally { EndAll(root); }
    }
}
#endif
