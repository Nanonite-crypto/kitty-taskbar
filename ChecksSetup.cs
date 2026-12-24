#if KITTY_TEST
using System.Diagnostics;
using System.Text;

namespace KittyTaskbar;

/// The setup program from outside: its test build with packages made and signed here, each case with folders of its own.
/// The bar it installs is the test program, which only plays a bar; registry, start menu and desktop are files.
internal static partial class Checks
{
    static void Setup(string setup, string next)
    {
        using var key = new Key();
        using var other = new Key();
        Environment.SetEnvironmentVariable("KITTY_WAIT", "6");
        string root = Path.Combine(_dir, "setup"), packs = Path.Combine(root, "packages");
        string Pack(string name, string version, byte[] zip, Key? signer = null, Action<string>? harm = null)
        {
            var d = Path.Combine(packs, name);
            Directory.CreateDirectory(d);
            var j = ManifestFor(version, zip);
            File.WriteAllBytes(Path.Combine(d, Package.ZipName), zip);
            File.WriteAllBytes(Path.Combine(d, Package.JsonName), j);
            File.WriteAllBytes(Path.Combine(d, Package.SigName), (signer ?? key).Sign(j));
            harm?.Invoke(d);
            return d;
        }
        byte[] z10 = Zip(ProgramFiles(Installer.Home, "ok")), z11 = Zip(ProgramFiles(next, "ok"));
        string v10 = Pack("1.0.0", "1.0.0", z10), v11 = Pack("1.1.0", "1.1.0", z11);
        int no = 0;

        void Case(string what, Func<string, string, Func<string, string[], int>, string> test)
        {
            string box = Path.Combine(root, (++no).ToString("00") + " Zoë & Söhne 日本 (1) 100%"), p = Path.Combine(box, "Programs", "KittyTaskbar"), home = Path.Combine(box, "home of hers");
            Directory.CreateDirectory(box);
            int Go(string package, string[] args)
            {
                using var x = Process.Start(Compat.Command(setup, new[] { "--home", home, "--to", p, "--package", package, "--key", key.X + "," + key.Y }.Concat(args).ToArray()))!;
                if (x.WaitForExit(90000)) return x.ExitCode;
                x.Kill(); return -99;
            }
            string bad;
            try { bad = test(p, home, Go); } catch (Exception ex) { bad = ex.ToString(); }
            Is(what, bad.Length == 0, bad + "\nsetup said: " + ReadIn(box, "setup-said.txt") + "\n" + ReadIn(home, "KittyTaskbarSetup.log") + ReadIn(home, "taskbar.log"));
            EndAll(box);
        }
        string[] In = { "--install" }, Off = { "--remove" };
        string Said(string home) => ReadIn(Path.GetDirectoryName(home)!, "setup-said.txt");
        string First(params string[] problems) => problems.FirstOrDefault(x => x.Length > 0) ?? "";
        string If(bool ok, string bad) => ok ? "" : bad;
        string Up(string home, string version) => If(Until(() => ReadIn(home, "running.txt") == version && RunningIn(home), 15), "running is " + ReadIn(home, "running.txt") + ", alive: " + RunningIn(home));
        bool RunningIn(string home) { var id = Json.Read<Safety.Saved>(ReadIn(home, "state.json"))?.Pid ?? 0; try { return id > 0 && Process.GetProcessById(id).ProcessName == "KittyTaskbar"; } catch { return false; } }
        string Tidy(string p) => If(Directory.GetFileSystemEntries(Path.GetDirectoryName(p)!).Length == 1, "beside the program: " + string.Join(" ", Directory.GetFileSystemEntries(Path.GetDirectoryName(p)!).Select(Path.GetFileName)));
        string Entries(string p, string home, string version, bool start)
        {
            string exe = Path.Combine(p, Package.Exe), menu = Path.Combine(home, "menu", "Kitty Taskbar"), desk = Path.Combine(home, "desktop", "Kitty Taskbar.lnk");
            object? A(string n) => Places.Value(Places.AppKey, n, home);
            return First(If(StartLine(home) == (start ? $"\"{exe}\" --autostart --home \"{home}\"" : null), "start with Windows: " + (StartLine(home) ?? "none")),
                If(A("DisplayName") as string == "Kitty Taskbar" && A("DisplayVersion") as string == version && A("InstallLocation") as string == p, "Installed apps: " + A("DisplayVersion") + " " + A("InstallLocation")),
                If(File.Exists(desk) && Shortcut.Read(desk).exe == exe && Shortcut.Keys(desk) == 0, "desktop icon"),
                If(Shortcut.Read(Path.Combine(menu, "Kitty Taskbar.lnk")).exe == exe && Shortcut.Keys(Path.Combine(menu, "Kitty Taskbar.lnk")) == 0x074B, "start menu"),
                If(!File.Exists(Path.Combine(home, "hold")), "the note for the guard is still there"));
        }
        string Gone(string p, string home) => First(If(!Directory.Exists(p), "program folder is there"), If(!Directory.Exists(home) || Directory.GetFileSystemEntries(home).All(f => Path.GetFileName(f) == "registry" || Path.GetFileName(f).StartsWith("registry.") || f.EndsWith("Setup.log")), "left behind: " + (Directory.Exists(home) ? string.Join(" ", Directory.GetFileSystemEntries(home).Select(Path.GetFileName)) : "")),
            If(Directory.GetFileSystemEntries(Path.GetDirectoryName(p)!).Length == 0, "beside the program: " + string.Join(" ", Directory.GetFileSystemEntries(Path.GetDirectoryName(p)!).Select(Path.GetFileName))),
            If(StartLine(home) == null && Places.Value(Places.AppKey, "DisplayName", home) == null && Places.Value(Places.OnceKey, Places.OnceName, home) == null, "registry"),
            If(!Process.GetProcessesByName("KittyTaskbar").Any(x => { try { return x.MainModule.FileName.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; } }), "something still runs"));

        Case("first installation: files, entries, icons, keys, and the bar is up", (p, home, go) => First(
            If(go(v10, In) == 0, "the setup failed"), If(VersionOf(p) == "1.0.0", "version " + VersionOf(p)), Up(home, "1.0.0"), Entries(p, home, "1.0.0", true), Tidy(p),
            If(ReadIn(home, "taskbar.log").Has("--by-setup"), "not started by the setup")));
        Case("without the tick: no start with Windows", (p, home, go) => First(If(go(v10, new[] { "--install", "--no-autostart" }) == 0, "the setup failed"), Up(home, "1.0.0"), Entries(p, home, "1.0.0", false)));
        Case("installed, then removed by the setup while the bar runs: nothing is left", (p, home, go) => First(If(go(v10, In) == 0, "the setup failed"), Up(home, "1.0.0"), If(go(v10, Off) == 0, "removing failed"), Gone(p, home)));
        Case("installed, then removed with the line under Windows' Installed apps: nothing is left", (p, home, go) =>
        {
            if (First(If(go(v10, In) == 0, "the setup failed"), Up(home, "1.0.0")) is { Length: > 0 } b) return b;
            var line = Places.Value(Places.AppKey, "QuietUninstallString", home) as string;
            if (Places.Value(Places.AppKey, "UninstallString", home) as string + " --quiet" is not { } l2 || !line!.StartsWith($"\"{Path.Combine(p, Package.Exe)}\" --uninstall")) return "the line is " + line;
            return First(If(RunLine(line), "cannot be started: " + line), If(Until(() => !Directory.Exists(p), 40), "program folder is there"), Gone(p, home));
        });
        void Hers(string home) { File.WriteAllText(Path.Combine(home, "settings.json"), "{\"Palette\":\"Night\",\"UserName\":\"Emma\",\"StartWithWindows\":true,\"Pins\":[{\"Key\":\"exe:a\",\"Launch\":\"a\",\"Name\":\"A\"}]}"); File.WriteAllText(Path.Combine(home, "face-1.png"), "picture"); }
        string Kept(string home) => If(ReadIn(home, "settings.json").Has("Night") && ReadIn(home, "settings.json").Has("Emma") && ReadIn(home, "settings.json").Has("exe:a") && ReadIn(home, "face-1.png") == "picture", "her settings are gone: " + ReadIn(home, "settings.json"));
        Case("a newer setup over a running older version: changed over, settings and pictures stay", (p, home, go) =>
        {
            if (First(If(go(v10, In) == 0, "the setup failed"), Up(home, "1.0.0")) is { Length: > 0 } b) return b;
            Hers(home);
            return First(If(go(v11, In) == 0, "the second setup failed"), Up(home, "1.1.0"), If(VersionOf(p) == "1.1.0", "version " + VersionOf(p)), Entries(p, home, "1.1.0", true), Kept(home), Tidy(p));
        });
        Case("the same version again repairs it: a missing file is back", (p, home, go) =>
        {
            if (First(If(go(v10, In) == 0, "the setup failed"), Up(home, "1.0.0")) is { Length: > 0 } b) return b;
            Hers(home);
            Do(p, home, "--quit");
            File.Delete(Path.Combine(p, "ManagedShell.dll")); File.Delete(Path.Combine(home, "desktop", "Kitty Taskbar.lnk"));
            return First(If(go(v10, In) == 0, "the second setup failed"), Up(home, "1.0.0"), If(File.Exists(Path.Combine(p, "ManagedShell.dll")), "the file is missing"), Entries(p, home, "1.0.0", true), Kept(home));
        });
        Case("an older setup leaves a newer version alone", (p, home, go) => First(If(go(v11, In) == 0, "the setup failed"), Up(home, "1.1.0"),
            If(go(v10, In) == 1 && Said(home).Has("newer version (1.1.0)"), "it said " + Said(home)), If(VersionOf(p) == "1.1.0", "version " + VersionOf(p)), If(RunningIn(home), "the bar was ended"), Tidy(p)));

        var crash = Pack("crash", "1.1.0", Zip(ProgramFiles(next, "crash"))); var hang = Pack("hang", "1.1.0", Zip(ProgramFiles(next, "hang"))); var broken = Pack("broken", "1.1.0", Zip(ProgramFiles(next, "broken")));
        foreach (var (how, pack) in new[] { ("crashes at the start", crash), ("breaks in the middle of the start", broken), ("never says it is up", hang) })
        {
            Case($"the new version {how}: the old one is back, runs, and nothing else changed", (p, home, go) =>
            {
                if (First(If(go(v10, new[] { "--install", "--no-autostart" }) == 0, "the setup failed"), Up(home, "1.0.0")) is { Length: > 0 } b) return b;
                Hers(home);
                return First(If(go(pack, In) == 1 && Said(home).Has("did not want to start"), "it said " + Said(home)), If(VersionOf(p) == "1.0.0", "version " + VersionOf(p)), Up(home, "1.0.0"), Entries(p, home, "1.0.0", false), Kept(home), Tidy(p));
            });
            Case($"a first installation that {how}: everything is taken away again", (p, home, go) => First(If(go(pack, In) == 1 && Said(home).Has("did not want to start"), "it said " + Said(home)), Gone(p, home)));
        }

        // somebody unpacked the program by hand before and it runs from there, with the same settings folder
        string Loose(string home)
        {
            var z = Path.Combine(Path.GetDirectoryName(home)!, "Downloads", "KittyTaskbar");
            Directory.CreateDirectory(z); Directory.CreateDirectory(home);
            foreach (var (n, d) in ProgramFiles(Installer.Home, "ok")) File.WriteAllBytes(Path.Combine(z, n), d);
            Hers(home);
            using (Process.Start(Compat.Command(Path.Combine(z, Package.Exe), "--home", home))) { }
            return z;
        }
        bool RunsFrom(string folder) => Process.GetProcessesByName("KittyTaskbar").Any(x => { try { return x.MainModule.FileName.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; } });
        Case("a copy from an unpacked folder runs already: it makes room, settings and pictures come along", (p, home, go) =>
        {
            var z = Loose(home);
            if (First(Up(home, "1.0.0"), If(RunsFrom(z), "the copy does not run")) is { Length: > 0 } b) return b;
            return First(If(go(v11, In) == 0, "it said " + Said(home)), Up(home, "1.1.0"), If(!RunsFrom(z), "the copy still runs"), If(RunsFrom(p), "the installed one does not run"), Entries(p, home, "1.1.0", true), Kept(home), Tidy(p), If(File.Exists(Path.Combine(z, Package.Exe)), "the copy was deleted"));
        });
        Case("the same, but the new one does not start: the copy runs again and her settings are untouched", (p, home, go) =>
        {
            var z = Loose(home);
            if (First(Up(home, "1.0.0"), If(RunsFrom(z), "the copy does not run")) is { Length: > 0 } b) return b;
            return First(If(go(crash, In) == 1 && Said(home).Has("did not want to start"), "it said " + Said(home)), Kept(home), Up(home, "1.0.0"), If(RunsFrom(z), "the copy does not run any more"), If(!Directory.Exists(p), "program folder is there"),
                If(StartLine(home) == null && Places.Value(Places.AppKey, "DisplayName", home) == null, "registry"), If(!File.Exists(Path.Combine(home, "desktop", "Kitty Taskbar.lnk")), "desktop icon"));
        });
        Case("settings that lie there already: a failed first installation leaves them alone, a good one takes them", (p, home, go) =>
        {
            Directory.CreateDirectory(home); Hers(home);
            if (First(If(go(crash, In) == 1, "it said " + Said(home)), Kept(home), If(!Directory.Exists(p), "program folder is there")) is { Length: > 0 } b) return b;
            return First(If(go(v10, In) == 0, "it said " + Said(home)), Up(home, "1.0.0"), Kept(home), Entries(p, home, "1.0.0", true), Tidy(p));
        });

        foreach (var (what, pack) in new[] { ("a damaged package", Pack("damaged", "1.0.0", z10, null, d => { var f = Path.Combine(d, Package.ZipName); var b = File.ReadAllBytes(f); b[b.Length / 2] ^= 8; File.WriteAllBytes(f, b); })), ("a package signed by somebody else", Pack("foreign", "1.0.0", z10, other)), ("half a package", Pack("half", "1.0.0", z10, null, d => File.Delete(Path.Combine(d, Package.SigName)))) })
            Case(what + " is refused and nothing was touched", (p, home, go) => First(If(go(pack, In) == 1 && (Said(home).Has("damaged") || Said(home).Has("program folder")), "it said " + Said(home)), If(!Directory.Exists(p) && !Directory.Exists(p + ".next"), "something was unpacked"), If(StartLine(home) == null, "registry")));
        Case("a file of the old version is held open: it says so, the old version runs on", (p, home, go) =>
        {
            if (First(If(go(v10, In) == 0, "the setup failed"), Up(home, "1.0.0")) is { Length: > 0 } b) return b;
            using (File.Open(Path.Combine(p, "fake-bar.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
                if (First(If(go(v11, In) == 1 && Said(home).Has("still in use"), "it said " + Said(home)), If(VersionOf(p) == "1.0.0", "version " + VersionOf(p)), Up(home, "1.0.0")) is { Length: > 0 } c) return c;
            return First(Entries(p, home, "1.0.0", true), Tidy(p));
        });
        Case("half an installation (the program is missing) can be removed and installed again", (p, home, go) =>
        {
            if (First(If(go(v10, In) == 0, "the setup failed"), Up(home, "1.0.0")) is { Length: > 0 } b) return b;
            Do(p, home, "--quit");
            File.Delete(Path.Combine(p, Package.Exe));
            if (First(If(go(v10, Off) == 0, "removing failed"), Gone(p, home)) is { Length: > 0 } c) return c;
            return First(If(go(v10, In) == 0, "the second setup failed"), Up(home, "1.0.0"), Entries(p, home, "1.0.0", true));
        });
        Case("the real window on an invisible desktop, every button pressed", (p, home, go) =>
        {
            var shots = Path.Combine(root, "window");
            int code = UnseenExe(setup, 150, "--home", home, "--to", p, "--package", v10, "--key", key.X + "," + key.Y, "--windows", shots);
            foreach (var l in ReadIn(shots, "window.txt").Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0)) Is("window: " + l.Substring(2), l[0] == '+');
            return First(If(code == 0, "exit code " + code), If(ReadIn(shots, "window.txt").Has("+ closed"), "it did not come to its end"), Gone(p, home));
        });
        Is("the test build of the setup does nothing without a test folder", Process.Start(Compat.Command(setup)) is { } none && none.WaitForExit(20000) && none.ExitCode == 7);
    }
}
#endif
