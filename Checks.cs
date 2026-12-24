#if KITTY_TEST
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KittyTaskbar;

/// --check <folder> [--src <source folder>] [--next <the same program, built as version 1.1.0>] [--setup <test build of the setup program>] [--only <words of one part>]
/// Everything happens inside <folder>; the result is <folder>/checks.txt and the exit code is the number of failures.
/// The update and package tests are in ChecksUpdate.cs, the way back in ChecksWayBack.cs.
internal static partial class Checks
{
    static readonly StringBuilder Out = new();
    static int _good, _bad;
    static string _dir = "";

    static void Is(string what, bool ok, string seen = "")
    {
        if (ok) _good++; else _bad++;
        Out.AppendLine((ok ? "  ok    " : "  FAIL  ") + what + (ok || seen.Length == 0 ? "" : "   -> " + seen));
    }
    static void Same<T>(string what, T want, T got) => Is(what, EqualityComparer<T>.Default.Equals(want, got), $"wanted {want}, got {got}");
    static string _only = "";
    static void Part(string name, Action a)
    {
        if (!name.Has(_only)) return;
        Out.AppendLine(name);
        try { a(); } catch (Exception ex) { _bad++; Out.AppendLine("  FAIL  stopped: " + ex); }
    }

    public static int Run(string dir, string? src, string? next, string? setup, string? only)
    {
        _only = only ?? "";
        _dir = Path.GetFullPath(dir);
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        Directory.CreateDirectory(_dir);
        Settings.Dir = Path.Combine(_dir, "home"); Installer.Scratch = true;
        Part("Calculator", Calculator);
        Part("Search", Search);
        Part("Settings", SettingsSurvive);
        Part("Readable colours", Colours);
        if (src != null) Part("Icons", () => Icons(src));
        Part("Network texts", Networks);
        Part("Signs beside the clock", SignsBesideTheClock);
        Part("Command lines", CommandLines);
        Part("Pinned apps of Windows", PinnedApps);
        Part("My picture", Pictures);
        Part("Package", Packages);
        Part("Every window opened for real (on an invisible desktop)", RealWindows);
        Part("The way back to the Windows taskbar", WayBack);
        Part("Start with Windows, setup step and uninstall", StartWithWindows);
        if (next != null && setup != null) Part("Setup program", () => Setup(Path.GetFullPath(setup), Path.GetFullPath(next)));
        if (next != null) Part("Updates, start to end", () => Updates(Path.GetFullPath(next)));
        Out.AppendLine($"\n{_good} good, {_bad} failed");
        File.WriteAllText(Path.Combine(_dir, "checks.txt"), Out.ToString());
        return _bad;
    }

    // ------------------------------------------------------------------
    static void In(string culture, Action a)
    {
        var old = CultureInfo.CurrentCulture;
        try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture); a(); } finally { CultureInfo.CurrentCulture = old; }
    }

    static void Calculator()
    {
        void C(string text, string? want) => Same($"\"{text}\" = {want ?? "no sum"}", want, SearchIndex.Calculate(text)?.Target);
        In("en-US", () =>
        {
            C("2+2", "4"); C("12*7.5", "90"); C("(3+4)*2", "14"); C("2^10", "1024"); C("3 x 4", "12"); C("10 % 3", "1"); C("1-1", "0");
            C("1,000*2", "2000"); C("0.1+0.2", "0.3"); C("10/0", null); C("5", null); C("hello", null); C("2+", null); C("", null);
        });
        In("de-DE", () => { C("12*7,5", "90"); C("1.000*2", "2000"); C("0,1+0,2", "0,3"); C("1/4", "0,25"); });
        In("nb-NO", () => C("12,5*2", "25"));
    }

    static void Search()
    {
        SearchIndex.Apps = new[] { "Calendar", "Cloudy Notes", "Local Radio", "Atelier", "Paint Studio" }
            .Select(n => new SearchResult { Kind = ResultKind.App, Name = n, Target = "shell:AppsFolder\\" + n }).ToList();
        List<SearchResult> Q(string t, Dictionary<string, int>? c = null) => SearchIndex.Query(t, c ?? new());
        Same("\"ca\" finds the calendar first", "Calendar", Q("ca")[0].Name);
        Same("initials: \"cn\"", "Cloudy Notes", Q("cn")[0].Name);
        Same("second word: \"studio\"", "Paint Studio", Q("studio")[0].Name);
        Same("often used comes first", "Cloudy Notes", Q("c", new() { ["shell:AppsFolder\\Cloudy Notes"] = 20 })[0].Name);
        Same("capital letters do not matter", "Atelier", Q("ATEL")[0].Name);
        Is("\"volume\" finds the sound settings", Q("volume").Any(r => r.Target == "ms-settings:sound"));
        Same("a sum comes first", ResultKind.Calc, Q("7*6")[0].Kind);
        Same("a web address opens the page", "https://example.org", Q("example.org")[0].Target);
        Is("the web is always the last row", Q("ca").Last().Target.StartsWith("https://www.google.com/search?q="));
        Same("nothing found: only the web row", 1, Q("qqzzx").Count);
        Is("signs do no harm", new[] { "'", "%", "[", "\\", "\"", "((", "*", "ä ö ü", "日本" }.All(t => Q(t).Count >= 1));
        Same("an empty field finds nothing", 0, Q("   ").Count);
    }

    static void SettingsSurvive()
    {
        var file = Path.Combine(Settings.Dir, "settings.json");
        var s = Settings.Load();
        Same("first start: Blossom", "Blossom", s.Palette);
        Is("first start: window helper is off", !s.SnapEnabled);
        s.Palette = "Night"; s.Size = "Large"; s.UserName = "Zoë \"Z\" 日本"; s.Center = false; s.Face = "face-1.png"; s.LaunchCounts["a\\b"] = 3; s.PinsTaken = true;
        s.Pins.Add(new Pin { Key = "exe:c:\\x y\\z.exe", Launch = "C:\\x y\\z.exe", Name = "Zed" });
        s.Layouts.AddRange(SnapLayouts.Presets()); s.PinnedTray = new[] { "one", "two" };
        s.Save();
        var t = Settings.Load();
        Is("colours, size and place come back", t.Palette == "Night" && t.Size == "Large" && !t.Center);
        Same("her name comes back, with every letter", s.UserName, t.ShownName);
        Is("pins come back", t.Pins.Count == 1 && t.Pins[0].Key == s.Pins[0].Key && t.Pins[0].Launch == s.Pins[0].Launch && t.PinsTaken);
        Is("counts, picture and little icons come back", t.LaunchCounts.Count("a\\b") == 3 && t.Face == "face-1.png" && t.PinnedTray.SequenceEqual(s.PinnedTray));
        Is("window places come back", t.Layouts.Count == s.Layouts.Count && t.Layouts.Zip(s.Layouts, (a, b) => a.Name == b.Name && SnapLayouts.Zones(a.Root).SequenceEqual(SnapLayouts.Zones(b.Root))).All(x => x));
        In("de-DE", () => { s.SnapGap = 7; s.Save(); });
        Same("a comma country reads the same file", 7.0, Settings.Load().SnapGap);
        File.WriteAllText(file, "{ \"Palette\": \"Nig");
        Same("half a file: a fresh start, no crash", "Blossom", Settings.Load().Palette);
        Is("the half file is kept aside", File.Exists(file + ".broken"));
        File.WriteAllText(file, "{\"Palette\":\"Purple rain\",\"Size\":\"Huge\",\"Pins\":null,\"Layouts\":null,\"LaunchCounts\":null,\"Unknown\":[1,2],\"Edge\":\"Left\",\"Face\":null}");
        t = Settings.Load();
        Is("strange values turn into good ones", t.Palette == "Blossom" && t.Size == "Medium" && t.Pins != null && t.Layouts != null && t.LaunchCounts != null && t.Edge == "Bottom" && t.Face == "");
        File.WriteAllText(file, ""); Same("an empty file: a fresh start", "Medium", Settings.Load().Size);
        File.WriteAllText(file, "null"); Same("\"null\": a fresh start", "Medium", Settings.Load().Size);
        File.Delete(file);
        Is("the shown name is never empty", new Settings().ShownName.Length > 0);
    }

    // ------------------------------------------------------------------
    static Color Over(Color top, double a, Color under) =>
        Color.FromRgb((byte)Math.Round(under.R + (top.R - under.R) * a), (byte)Math.Round(under.G + (top.G - under.G) * a), (byte)Math.Round(under.B + (top.B - under.B) * a));

    static void Colours()
    {
        foreach (var p in Theme.All)
        {
            double worst = 99; string where = "";
            void T(string name, Color text, Color on, double need = 4.5) { double c = Theme.Contrast(text, on) / need * 4.5; if (c < worst) { worst = c; where = name; } }
            foreach (var (n, on) in new[] { ("panel", p.Panel), ("card", p.Card), ("soft", p.Soft), ("footer", Over(p.Soft, 0.45, p.Panel)), ("gingham", Over(p.Bloom, p.Dark ? 0.19 : 0.145, p.Panel)) })
            { T("text on " + n, p.Text, on); T("quiet text on " + n, p.Dim, on); }
            foreach (var (n, on) in new[] { ("panel", p.Panel), ("card", p.Card), ("soft", p.Soft) }) T("accent on " + n, p.Accent, on);
            T("button text", p.OnAccent, p.Accent);
            T("switch that is off", Over(p.Dim, 0.75, p.Card), p.Card, 3);
            // glass: the frosted layer adds its own tint; the worst that can shine through is pure black or white
            foreach (var w in new[] { Colors.Black, Colors.White })
            {
                T("quiet text on the glass bar", p.Dim, Over(p.Panel, BarView.GlassSolid, Over(p.Panel, GlassBehind.Tint / 255.0, w)));
                T("quiet text on the glass panel", p.Dim, Over(p.Panel, Dwm.PanelSolid, w));
                T("quiet text on her own picture", p.Dim, Over(p.Panel, 1 - OwnPicture.Strength(p), w));
            }
            Is($"{p.Name}: {worst:0.0} : 1 at the weakest place ({where}), picture strength {OwnPicture.Strength(p) * 100:0} %", worst >= 4.5);
        }
    }

    static void Icons(string src)
    {
        var used = new SortedSet<int>();
        foreach (var f in Directory.GetFiles(src, "*.cs"))
        {
            var t = File.ReadAllText(f);
            foreach (Match m in Regex.Matches(t, @"\\u([EF][0-9A-Fa-f]{3})")) used.Add(Convert.ToInt32(m.Groups[1].Value, 16));
            foreach (var c in t) if (c >= 0xE000 && c <= 0xF8FF) used.Add(c);
        }
        Is(used.Count + " icons in use", used.Count > 30);
        foreach (var font in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
        {
            var face = new Typeface(new FontFamily(font), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            if (!Fonts.SystemFontFamilies.Any(f => f.Source == font) || !face.TryGetGlyphTypeface(out var g)) { Is(font + " is on this computer", false); continue; }
            var missing = used.Where(c => !g.CharacterToGlyphMap.ContainsKey(c)).Select(c => c.ToString("X4")).ToList();
            Is("all of them are in " + font, missing.Count == 0, string.Join(" ", missing));
        }
        foreach (var font in new[] { "Trebuchet MS", "Segoe UI" }) Is(font + " is there", Fonts.SystemFontFamilies.Any(f => f.Source == font));
    }

    static void Networks()
    {
        const string en = "Interface name : Wi-Fi\r\nThere are 2 networks currently visible.\r\n\r\nSSID 1 : Blossom House\r\n    Network type            : Infrastructure\r\n    Authentication          : WPA2-Personal\r\n    BSSID 1                 : 00:11:22:33:44:55\r\n         Signal             : 87%\r\n         Radio type         : 802.11ax\r\n    BSSID 2                 : 00:11:22:33:44:56\r\n         Signal             : 41%\r\n\r\nSSID 2 : Cafe: upstairs\r\n         Signal             : 30%\r\n\r\nSSID 3 : \r\n         Signal             : 99%\r\n";
        const string de = "Schnittstellenname : WLAN\r\nDerzeit sind 1 Netzwerke sichtbar.\r\n\r\nSSID 1 : Blütenhaus\r\n    Netzwerktyp             : Infrastruktur\r\n    BSSID 1                 : 00:11:22:33:44:55\r\n         Signal             : 64%\r\n         Kanal              : 6\r\n";
        const string no = "SSID 1 : Fjellhytta\r\n    Nettverkstype           : Infrastruktur\r\n         Signal             : 55 %\r\n";
        var e = Net.ParseNetworks(en);
        Is("English: name and the best signal", e.Count == 2 && e[0] == ("Blossom House", 87) && e[1] == ("Cafe: upstairs", 30), string.Join(";", e));
        Is("German", Net.ParseNetworks(de).SequenceEqual(new[] { ("Blütenhaus", 64) }));
        Is("Norwegian", Net.ParseNetworks(no).SequenceEqual(new[] { ("Fjellhytta", 55) }));
        Same("no Wi-Fi at all", 0, Net.ParseNetworks("The Wireless AutoConfig Service (wlansvc) is not running.").Count);
        var known = Net.ParseKnown("    All User Profile     : Blossom House\r\n    Profil für alle Benutzer : Blütenhaus\r\n");
        Is("known networks", known.Contains("blossom house") && known.Contains("Blütenhaus"));
    }

    static void SignsBesideTheClock()
    {
        static Signs.Power P(int percent, int plugged = 0, int saver = 0, int left = -1, int flag = 1) => new() { Percent = (byte)percent, Plugged = (byte)plugged, Saver = (byte)saver, Left = left, Flag = (byte)flag };
        static string Code(string s) => string.Join(" ", s.Select(c => ((int)c).ToString("X4")));
        foreach (var (p, want) in new[] { (P(100), "E83F"), (P(96), "E83F"), (P(82), "E858"), (P(50), "E855"), (P(4), "E850"), (P(0), "E850"), (P(100, 1), "EA93"), (P(90, 1), "E83E"), (P(34, 1), "E85D"), (P(100, 0, 1), "EA95"), (P(91, 0, 1), "EA94"), (P(19, 0, 1), "E865") })
            Same($"battery sign for {p.Percent} %{(p.Plugged == 1 ? " plugged in" : "")}{(p.Saver == 1 ? " saver" : "")}", want, Code(Signs.BatterySign(p)));
        foreach (var (p, want) in new[] { (P(82, left: 11400), "Battery 82 %, about 3 h 10 min left"), (P(40, left: 3600), "Battery 40 %, about 1 h left"), (P(9, left: 1500), "Battery 9 %, about 25 min left"), (P(3, left: 200), "Battery 3 %"), (P(55), "Battery 55 %"), (P(70, 1, left: 4000), "Battery 70 %, plugged in"), (P(100, 1), "Battery 100 %, full") })
            Same("battery in words", want, Signs.BatteryWords(p));
        Is("a computer without a battery shows none", !Signs.HasBattery(P(255, flag: 128)) && !Signs.HasBattery(P(255, flag: 255)) && !Signs.HasBattery(P(255)) && Signs.HasBattery(P(77, flag: 8)));

        var home = new Link("Blossom House", Bars: 2);
        foreach (var (l, sign, words) in new[] { (home, "E873", "Connected to Blossom House"), (home with { Bars = 5 }, "E701", "Connected to Blossom House"), (home with { Bars = 0, Internet = false }, "E872", "Connected to Blossom House, no internet"), (home with { Cable = "Net", CableFirst = true }, "E839", "Connected by cable"), (home with { Cable = "Net" }, "E873", "Connected to Blossom House"), (new Link(Cable: "Net"), "E839", "Connected by cable"), (new Link(Other: "Phone"), "E774", "Connected to Phone"), (Link.None, "F384", "Not connected") })
            Same("network: " + words, sign + " " + words, Code(Signs.NetSign(l)) + " " + l.Words);
        Same("sound signs", "E74F E74F E992 E993 E993 E994 E994 E995 E995", string.Join(" ", new[] { (62, true), (-1, false), (0, false), (1, false), (33, false), (34, false), (66, false), (67, false), (100, false) }.Select(x => Code(Signs.SoundSign(x.Item1, x.Item2)))));
        var all = Signs.From(home, 40, false, P(18, left: 2400));
        Is("all three together, low battery in colour", all.Low && all.NetPale.Length == 1 && all.SoundPale.Length == 1 && all.Words == "Connected to Blossom House\nSound 40 %\nBattery 18 %, about 40 min left", all.ToString());
        var pc = Signs.From(new Link(Cable: "Net"), 80, false, null);
        Is("a desktop computer: cable, no battery, nothing pale", pc.Battery == "" && !pc.Low && pc.NetPale == "" && pc.SoundPale == "" && pc.Words == "Connected by cable\nSound 80 %", pc.ToString());
        Is("plugged in is never low", !Signs.From(home, 40, false, P(5, 1)).Low);

        var ways = Native.WaysToSleep();
        Is("the ways of this computer to sleep can be read", !(ways.classic && ways.byScreen));
        Out.AppendLine($"          classic sleep {ways.classic}, by switching the screen off {ways.byScreen}");

        // they are read every second, all day long
        static (int handles, long memory) Now() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); using var me = System.Diagnostics.Process.GetCurrentProcess(); return (me.HandleCount, me.PrivateMemorySize64); }
        static void Again(int n) { for (int i = 0; i < n; i++) { Signs.LookAgain(); Signs.Read(); } }
        Task.Run(() => Again(60)).Wait();
        var a = Now();
        var w = System.Diagnostics.Stopwatch.StartNew(); Task.Run(() => Again(400)).Wait(); w.Stop();
        var b = Now();
        Is("read 400 times: nothing stays behind", b.handles - a.handles < 40 && b.memory - a.memory < 6_000_000, "");
        Out.AppendLine($"          handles {a.handles} -> {b.handles}, memory {a.memory / 1e6:0.0} -> {b.memory / 1e6:0.0} MB, {w.Elapsed.TotalMilliseconds / 400:0.0} ms each time");
    }

    static void PinnedApps()
    {
        string root = Path.Combine(_dir, "pinned"), folder = Path.Combine(root, "TaskBar"), system = Environment.GetFolderPath(Environment.SpecialFolder.System), windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Directory.CreateDirectory(folder);
        string Lnk(string name, string exe) { var f = Path.Combine(folder, name + ".lnk"); Shortcut.Write(f, exe, "", 0, ""); return f; }
        string one = Lnk("Zoë's notes 日本", Path.Combine(windows, "notepad.exe")), two = Lnk("Tiny shell", Path.Combine(system, "cmd.exe")), gone = Lnk("Was removed", Path.Combine(root, "not there.exe"));
        byte[] Row(params string[] targets) { var ms = new MemoryStream(); foreach (var t in targets) { var a = Pins.AddressOf(t)!; ms.WriteByte(0); ms.Write(BitConverter.GetBytes(a.Length), 0, 4); ms.Write(a, 0, a.Length); } ms.WriteByte(255); return ms.ToArray(); }
        string Seen(List<Pin> l) => string.Join("; ", l.Select(p => p.Name + " = " + p.Key + " > " + p.Launch));
        bool Mine(Pin p) => p.Launch.StartsWith(Path.Combine(Settings.Dir, "pins"), StringComparison.OrdinalIgnoreCase) && File.Exists(p.Launch);

        var l = Pins.FromWindows(Row(two, one, gone, two), folder);
        Is("her order, no app twice, nothing that is gone", l.Count == 2 && l[0].Name == "Tiny shell" && l[1].Name == "Zoë's notes 日本" && l[1].Key == "exe:" + Path.Combine(windows, "notepad.exe").ToLowerInvariant(), Seen(l));
        File.Delete(two);
        Is("they stay when Windows throws its shortcut away", l.All(Mine) && Shortcut.Read(l[0].Launch).exe.Has("cmd.exe"), Seen(l));

        SearchIndex.LoadApps(true);
        var store = SearchIndex.Apps.FirstOrDefault(a => a.Target.Contains("!") && Pins.AddressOf(a.Target) != null);
        if (store == null) Out.AppendLine("  (no app from the Store on this computer, not checked)");
        else
        {
            l = Pins.FromWindows(Row(one, store.Target), folder);
            Is("an app from the Microsoft Store: name, address and picture", l.Count == 2 && l[1].Name == store.Name && l[1].Launch.Equals(store.Target, StringComparison.OrdinalIgnoreCase) && l[1].Key == "aumid:" + store.Target.Substring(17).ToLowerInvariant() && File.Exists(l[1].IconFile), Seen(l));
            Same("its name can be asked for", store.Name, Pins.NameOf(store.Target));
        }

        var good = Row(one);
        foreach (var (what, row) in new (string, byte[]?)[] { ("no list", null), ("an empty one", new byte[0]), ("nonsense", new byte[] { 0, 255, 255, 255, 127, 1, 2, 3 }), ("a length below zero", new byte[] { 0, 1, 0, 0, 128, 9 }), ("an address without an end", new byte[] { 0, 6, 0, 0, 0, 200, 0, 1, 2, 3, 4, 255 }), ("cut in the middle", good.Take(good.Length / 2).ToArray()) })
            Is("the list of Windows is " + what + ": the shortcuts are taken", (l = Pins.FromWindows(row, folder)).Count == 1 && Mine(l[0]) && l[0].Name == "Zoë's notes 日本", Seen(l));
        Is("nothing at all: an empty bar, no error", Pins.FromWindows(null, Path.Combine(root, "nowhere")).Count == 0);

        var running = System.Diagnostics.Process.GetProcesses().Where(p => { try { return p.MainModule!.FileName.Has("\\WindowsApps\\"); } catch { return false; } }).Select(p => Native.StoreAddress((uint)p.Id)).ToList();
        var known = running.Where(a => a != null).ToList();
        Is("running programs from the Store tell their address, others have none", known.All(a => System.Text.RegularExpressions.Regex.IsMatch(a!, @"^[\w.\-]+_[a-z0-9]{13}![\w.\-]+$")) && Native.StoreAddress((uint)Compat.MyId) == null, string.Join(" ", known));
        Out.AppendLine($"          {known.Count} of {running.Count} running programs in the Store's folder have one");

        // what the bar does with every open window, tried with the ones that are open right now (only read; no name is written down)
        var open = new List<IntPtr>(); EnumWindows((h, _) => { if (IsWindowVisible(h)) open.Add(h); return true; }, IntPtr.Zero);
        int fine = 0, shop = 0; var bad = new List<string>();
        foreach (var h in open)
            try
            {
                var w = new ManagedShell.WindowsTasks.ApplicationWindow(null!, h);
                string key = TaskbarWindow.KeyOf(w); var start = TaskbarWindow.LaunchTarget(w); var name = TaskbarWindow.AppName(w);
                if (key.StartsWith("hwnd:")) { fine++; continue; }   // a program that does not let itself be asked
                bool ofStore = key.StartsWith("aumid:");
                if (ofStore) shop++;
                var pin = TaskbarWindow.MakePin(w, start!);
                if (pin.Key == key && pin.Launch == start && start!.StartsWith(@"shell:AppsFolder\") == ofStore && (ofStore ? pin.Name == Pins.NameOf(start) : File.Exists(start)) && TaskbarWindow.LoadPinIcon(pin) != null) fine++; else bad.Add(ofStore ? "one of the Store" : "one from a file");
            }
            catch (Exception ex) { bad.Add(ex.GetType().Name + " in " + ex.TargetSite?.Name); }
        Is("every open window gets a key, a name, a way to start it and a picture", fine > 0 && bad.Count == 0, $"{fine} fine, not: " + string.Join(", ", bad));
        Out.AppendLine($"          {fine} windows, {shop} of them of apps from the Store");
    }
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string line, out int n);
    static void CommandLines()
    {
        string[] args = { "--home", @"C:\Users\Zoë Müller\App Data\", "", "a\"b", @"c\\", @"d e\\", "f\\\"g", "日本 x" };
        var p = CommandLineToArgvW("x.exe " + string.Join(" ", args.Select(Compat.Quote)), out int n);
        var back = Enumerable.Range(1, n - 1).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, i * IntPtr.Size))!).ToArray();
        Is("spaces, quotes and backslashes arrive as they were sent", back.SequenceEqual(args), string.Join("|", back));
    }

    // ------------------------------------------------------------------
    static string MakePicture(string name, int w, int h, Func<int, int, Color> at, bool jpg = false, ushort turn = 0)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) { var c = at(x, y); int i = (y * w + x) * 4; px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = c.A; }
        var b = BitmapSource.Create(w, h, 96, 96, jpg ? PixelFormats.Bgr32 : PixelFormats.Bgra32, null, px, w * 4);
        BitmapEncoder enc = jpg ? new JpegBitmapEncoder { QualityLevel = 95 } : new PngBitmapEncoder();
        BitmapMetadata? meta = null;
        if (turn > 0) { meta = new BitmapMetadata("jpg"); meta.SetQuery("/app1/ifd/{ushort=274}", turn); }
        enc.Frames.Add(BitmapFrame.Create(b, null, meta, null));
        var f = Path.Combine(_dir, name);
        using var fs = File.Create(f);
        enc.Save(fs);
        return f;
    }
    static Color Pixel(ImageSource s, double fx, double fy)
    {
        var b = new FormatConvertedBitmap((BitmapSource)s, PixelFormats.Bgra32, null, 0);
        var p = new byte[4];
        b.CopyPixels(new Int32Rect((int)(fx * (b.PixelWidth - 1)), (int)(fy * (b.PixelHeight - 1)), 1, 1), p, 4, 0);
        return Color.FromArgb(p[3], p[2], p[1], p[0]);
    }

    static void Pictures()
    {
        // a wide picture: blue sides, a red square in the middle whose upper half is see-through
        var wide = MakePicture("wide.png", 1200, 600, (x, y) => x < 300 || x >= 900 ? Colors.Blue : y < 300 ? Color.FromArgb(0, 0, 0, 0) : Colors.Red);
        var name = OwnPicture.Take(wide, "face", true, 256);
        var a = (BitmapSource)OwnPicture.Load(name)!;
        Is("square cut from the middle, 256 x 256", a.PixelWidth == 256 && a.PixelHeight == 256, a.PixelWidth + "x" + a.PixelHeight);
        Is("no blue sides, see-through parts stay see-through", Pixel(a, 0.02, 0.9) is { R: > 240, B: < 15 } && Pixel(a, 0.5, 0.2).A < 5);
        File.Delete(wide);
        Is("the copy works after the original is gone", OwnPicture.Load(name) != null);
        // a phone photo that lies on its side: left half red, its notes say "turn me 90 degrees"
        var phone = MakePicture("phone.jpg", 800, 400, (x, y) => x < 400 ? Colors.Red : Colors.Lime, true, 6);
        var up = (BitmapSource)OwnPicture.Load(OwnPicture.Take(phone, "backdrop", false, 1400))!;
        Is("a phone photo stands upright", up.PixelHeight == 800 && Pixel(up, 0.5, 0.1).R > 200 && Pixel(up, 0.5, 0.9).G > 200, $"{up.PixelWidth}x{up.PixelHeight} {Pixel(up, 0.5, 0.1)} {Pixel(up, 0.5, 0.9)}");
        var small = MakePicture("small.png", 40, 40, (x, y) => Colors.Red);
        Same("a small picture is not blown up", 40, ((BitmapSource)OwnPicture.Load(OwnPicture.Take(small, "face", true, 256))!).PixelWidth);
        var bad = Path.Combine(_dir, "bad.png");
        File.WriteAllText(bad, "this is no picture");
        bool threw = false;
        try { OwnPicture.Take(bad, "face", true, 256); } catch { threw = true; }
        Is("a file that is no picture is refused", threw);
        Is("only files in the settings folder are ever read", OwnPicture.Load(@"..\small.png") == null && OwnPicture.Load(small) == null);
        Is("the kitten is there without a picture", OwnPicture.Face(new Settings(), 40) is Kitten);
        Is("and her picture when there is one", OwnPicture.Face(new Settings { Face = name }, 40) is System.Windows.Controls.Image);
        OwnPicture.Drop(name);
        Is("one click puts the kitten back", OwnPicture.Face(new Settings { Face = name }, 40) is Kitten);
    }
}
#endif
