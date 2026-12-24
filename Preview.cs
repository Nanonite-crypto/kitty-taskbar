#if KITTY_TEST
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace KittyTaskbar;

/// --preview <folder>: draws every part of the program into picture files. No window is ever shown, no taskbar is
/// touched and nothing of this computer appears: apps, files and names in the pictures are invented.
internal static class PreviewShots
{
    static readonly DateTime Now = new(2027, 3, 21, 16, 20, 0);
    static readonly Settings S = new() { UserName = "Emma", Glass = false, Animations = false };
    static string _dir = "";

    // ------------------------------------------------------------------ invented apps
    static ImageSource AppIcon(Color a, Color b, string glyph)
    {
        var g = new Grid { Width = 64, Height = 64 };
        g.Children.Add(new Border { CornerRadius = new CornerRadius(15), Background = new LinearGradientBrush(a, b, 60) });
        g.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.Icons, FontSize = 34, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return Draw(g, 1, new Size(64, 64));
    }
    static Color C(uint v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    static List<SearchResult> _apps = new();
    static void MakeApps()
    {
        (string, uint, uint, string)[] list =
        {
            ("Atelier", 0xF7A35C, 0xE0672F, "\uE790"), ("Breeze Mail", 0x6FB7F2, 0x2F74D0, "\uE715"), ("Calendar", 0xF58BA0, 0xD3486B, "\uE787"), ("Cloudy Notes", 0xFFD166, 0xE79B1E, "\uE70B"),
            ("Darkroom", 0x8C7BE8, 0x5442B8, "\uE722"), ("Files", 0xFFD98A, 0xE0A030, "\uE8B7"), ("Garden Diary", 0x8BD39A, 0x3C9A5B, "\uE82D"), ("Honeycomb Chat", 0xB48BF0, 0x7446C9, "\uE8BD"),
            ("Lantern Music", 0xFF8FB1, 0xC63D74, "\uE8D6"), ("Moonlit Movies", 0x5F6FB5, 0x2B3672, "\uE8B2"), ("Pocket Sums", 0x79C7C5, 0x2E8C8A, "\uE8EF"), ("Wander Web", 0x63C7E8, 0x2183B8, "\uE774"),
        };
        _apps = list.Select(x => new SearchResult { Kind = ResultKind.App, Name = x.Item1, Sub = "App", Target = "shell:AppsFolder\\" + x.Item1, Icon = AppIcon(C(x.Item2), C(x.Item3), x.Item4) }).ToList();
        SearchIndex.Apps = _apps;
        foreach (var n in new[] { "Lantern Music", "Wander Web", "Breeze Mail", "Cloudy Notes", "Darkroom", "Calendar" }) S.LaunchCounts["shell:AppsFolder\\" + n] = 9;
    }
    static ImageSource Icon(string name) => _apps.First(a => a.Name == name).Icon!;

    // ------------------------------------------------------------------ drawing
    static BitmapSource Draw(FrameworkElement e, double scale, Size? size = null)
    {
        e.Measure(size ?? new Size(double.PositiveInfinity, double.PositiveInfinity));
        var s = size ?? e.DesiredSize;
        e.Arrange(new Rect(s));
        e.UpdateLayout();
        e.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);   // bindings and late layout
        e.UpdateLayout();
        var r = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(s.Width * scale)), Math.Max(1, (int)Math.Ceiling(s.Height * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        r.Render(e);
        r.Freeze();
        return r;
    }

    static void Save(BitmapSource b, string name)
    {
        BitmapEncoder enc = name.EndsWith(".jpg") ? new JpegBitmapEncoder { QualityLevel = 93 } : new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(b));
        using var fs = File.Create(Path.Combine(_dir, name));
        enc.Save(fs);
    }

    /// takes the content out of a window that was never shown and puts it on a card of its own size
    static FrameworkElement Take(Window w, double width, double height, double radius)
    {
        var c = (FrameworkElement)w.Content;
        w.Content = null;
        System.Windows.Documents.TextElement.SetFontFamily(c, w.FontFamily);
        System.Windows.Documents.TextElement.SetForeground(c, w.Foreground);
        System.Windows.Documents.TextElement.SetFontSize(c, w.FontSize);
        var host = new Border { Width = width, Child = c, Background = Theme.Brush(Theme.Panel), CornerRadius = Theme.R(radius), BorderBrush = Theme.Brush(Theme.Line), BorderThickness = new Thickness(1), UseLayoutRounding = true };
        if (!double.IsNaN(height)) host.Height = height;
        host.SizeChanged += (o, e) => c.Clip = new RectangleGeometry(new Rect(0, 0, host.ActualWidth - 2, host.ActualHeight - 2), radius - 1, radius - 1);
        return host;
    }

    // ------------------------------------------------------------------ the parts
    static readonly Signs.Power Charge = new() { Percent = 82, Left = 11400, Flag = 1 };
    static readonly Signs Good = Signs.From(new Link("Blossom House"), 62, false, Charge);
    static readonly Signs Laptop = Signs.From(new Link("Blossom House", Bars: 2), 40, false, Charge);
    static FrameworkElement Bar(double width, string size = "Medium", bool center = true, Signs? signs = null)
    {
        S.Size = size; S.Center = center;
        var v = new BarView(S);
        void App(string name, int windows, bool active, bool flash = false)
        {
            var t = new TaskButton { Key = name };
            t.Look(S, v.ItemHeight, false, Icon(name), windows, active, flash);
            v.Tasks.Children.Add(t);
        }
        App("Files", 1, false); App("Wander Web", 3, false); App("Lantern Music", 1, true); App("Breeze Mail", 1, false, true); App("Cloudy Notes", 0, false); App("Calendar", 0, false); App("Darkroom", 1, false); App("Honeycomb Chat", 1, false);
        foreach (var n in new[] { "Garden Diary", "Pocket Sums" }) v.Tray.Children.Add(new Border { Width = 30, Height = 30, Child = new Image { Source = Icon(n), Width = 16, Height = 16 } });
        v.SetClock(Now);
        if (signs != null) v.SetSigns(signs);
        v.Width = width; v.Height = S.BarHeight;
        return v;
    }

    /// the short bar on the window of the setup program (see-through around it)
    static FrameworkElement ShortBar()
    {
        S.Size = "Medium"; S.Center = true; S.ShowTray = false;
        var v = new BarView(S);
        foreach (var (name, windows, active) in new[] { ("Files", 1, false), ("Wander Web", 1, false), ("Lantern Music", 1, true) })
        {
            var t = new TaskButton { Key = name };
            t.Look(S, v.ItemHeight, false, Icon(name), windows, active, false);
            v.Tasks.Children.Add(t);
        }
        v.SetClock(Now);
        v.Width = 600; v.Height = S.BarHeight;
        S.ShowTray = true;
        return v;
    }

    static Launcher Search(string? text = null, bool files = false)
    {
        var l = new Launcher(S);
        l.SetGreeting(Now, S.ShownName);
        l.Type(text ?? " ");   // a space and back: builds the first page
        if (text == null) l.Type("");
        if (files) l.AddFiles(new()
        {
            new() { Kind = ResultKind.File, Name = "Cat cafe wish list.docx", Sub = @"C:\Users\Emma\Documents\Cat cafe wish list.docx", Glyph = "\uE8A5" },
            new() { Kind = ResultKind.File, Name = "Calico quilt pattern.pdf", Sub = @"C:\Users\Emma\Documents\Sewing\Calico quilt pattern.pdf", Glyph = "\uE8A5" },
        });
        l.SetGreeting(Now, S.ShownName);
        return l;
    }
    static FrameworkElement Panel(Launcher l, double height = Launcher.H) => Take(l, Launcher.W, height, 12);

    static FrameworkElement Update(UpdateStep step, bool notYet = false)
    {
        var l = Search();
        l.Up.New = new Manifest { VersionText = "1.1.0", Version = new Version(1, 1, 0), Size = 68_400_000, Notes = "- Four new blossom patterns\n- The search finds photos by their date\n- Smaller and quicker to start" };
        l.Up.NotYet = notYet;
        l.Up.Problem = Updater.Words(notYet ? Trouble.NoRelease : Trouble.NoInternet);
        l.Up.Progress = 0.62;
        l.Up.Step = step;
        l.Up.Tell();
        l.ShowUpdateState();
        return Panel(l);
    }

    static FrameworkElement Quick() { var q = new QuickPanel(S); q.Demo(Now, battery: Charge); return Take(q, 368, double.NaN, 12); }
    static FrameworkElement QuickLaptop(bool list)
    {
        var q = new QuickPanel(S);
        q.Demo(Now, new Link("Blossom House, the room under the roof", Bars: 3), Charge, list ? new() { ("Blossom House, the room under the roof", 64), ("Corner Cafe", 47), ("Library", 31), ("Bakery upstairs", 12) } : new());
        return Take(q, 368, double.NaN, 12);
    }

    static FrameworkElement Menu(ContextMenu m)
    {
        // a context menu draws only inside a popup: the same items in the same frame, without one
        var st = new StackPanel();
        foreach (var i in m.Items.Cast<object>().ToList())
        {
            m.Items.Remove(i);
            if (i is Separator) st.Children.Add(new Border { Height = 1, Margin = new Thickness(8, 4, 8, 4), Background = Theme.Brush(Theme.Line, 0.45) });
            else st.Children.Add((UIElement)i);
        }
        return new Border { Background = Theme.Brush(Theme.Panel), BorderBrush = Theme.Brush(Theme.Line, 0.8), BorderThickness = new Thickness(1), CornerRadius = Theme.R(16), Padding = new Thickness(6), MinWidth = 200, Child = st, UseLayoutRounding = true };
    }

    static FrameworkElement Tip(string t) => new Border { Background = Theme.Brush(Theme.Panel), BorderBrush = Theme.Brush(Theme.Line, 0.8), BorderThickness = new Thickness(1), CornerRadius = Theme.R(11), Padding = new Thickness(12, 6, 12, 7), Child = new TextBlock { Text = t, FontFamily = Theme.Ui, FontSize = 12, Foreground = Theme.Brush(Theme.Text) }, HorizontalAlignment = HorizontalAlignment.Left };

    static FrameworkElement Thumbs()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        (string t, Color a, Color b)[] w = { ("Spring recipes", C(0xFDE9D2), C(0xF6C9A8)), ("Train times", C(0xDDEBFA), C(0xA9C9EE)), ("How to press flowers", C(0xE6F3E3), C(0xB3D7AF)) };
        for (int i = 0; i < w.Length; i++)
        {
            var (card, slot) = ThumbPreview.Draw(w[i].t, Icon("Wander Web"), 196, 116, () => { }, () => { }, hover: i == 1);
            slot.Background = new LinearGradientBrush(w[i].a, w[i].b, 45);
            row.Children.Add(card);
        }
        System.Windows.Documents.TextElement.SetFontFamily(row, Theme.Ui);
        return new Border { Background = Theme.Brush(Theme.Panel), BorderBrush = Theme.Brush(Theme.Line), BorderThickness = new Thickness(1), CornerRadius = Theme.R(10), Padding = new Thickness(6), Child = row, UseLayoutRounding = true };
    }

    static FrameworkElement SettingsPage(double h) => Take(new SettingsWindow(S, null), 560, h, 12);
    static FrameworkElement Dialog() => Dialog("Restart now?", "Unsaved work in open apps may be lost.", "Restart", "Not now");
    static FrameworkElement Goodbye(bool installed) => Dialog(App.GoodbyeTitle, App.GoodbyeWords(Installer.HowToComeBack(installed, installed), installed), App.GoodbyeYes, App.GoodbyeNo);
    static FrameworkElement Dialog(string title, string text, string yes, string no) { var d = new KittyDialog(title, text, yes, no); var c = (FrameworkElement)d.Content; d.Content = null; System.Windows.Documents.TextElement.SetFontFamily(c, Theme.Ui); System.Windows.Documents.TextElement.SetForeground(c, Theme.Brush(Theme.Text)); return c; }

    static FrameworkElement KittenRow()
    {
        var st = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20) };
        foreach (var n in new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 }) st.Children.Add(new Kitten(n) { Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Bottom });
        st.Children.Add(new Kitten(128, sleepy: true) { VerticalAlignment = VerticalAlignment.Bottom });
        return new Border { Background = Theme.Brush(Theme.Panel), Child = st };
    }

    // ------------------------------------------------------------------ the sheets
    static TextBlock Title(string t, double size = 24) => new() { Text = t, FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = size, Foreground = Theme.Brush(Theme.Text), Margin = new Thickness(4, 0, 0, 12) };
    static Image Shot(BitmapSource b, double scale) => new() { Source = b, Width = b.PixelWidth / scale, Height = b.PixelHeight / scale, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

    /// a quiet painted desktop to put the bar on: hills and a soft sky
    static FrameworkElement Desk(double w, double h, params UIElement[] on)
    {
        bool dark = Theme.P.Dark;
        var c = new Canvas { Width = w, Height = h, ClipToBounds = true, Background = dark ? new LinearGradientBrush(C(0x2B2347), C(0x74527E), 90) : new LinearGradientBrush(C(0xCFE3F3), C(0xFBE7DF), 90) };
        void Hill(double y, double a, Color col) => c.Children.Add(new System.Windows.Shapes.Path { Fill = new SolidColorBrush(col), Data = Geometry.Parse(FormattableString.Invariant($"M0,{h} L0,{y} C{w * 0.2},{y - a} {w * 0.38},{y + a * 0.7} {w * 0.58},{y} C{w * 0.76},{y - a * 0.8} {w * 0.9},{y - a * 0.2} {w},{y - a * 0.5} L{w},{h} Z")) });
        Hill(h * 0.62, h * 0.12, dark ? C(0x5B4470) : C(0xDDE6D2)); Hill(h * 0.76, h * 0.10, dark ? C(0x453459) : C(0xC5D9BE)); Hill(h * 0.90, h * 0.07, dark ? C(0x332744) : C(0xAFCBAA));
        foreach (var o in on) c.Children.Add(o);
        return c;
    }
    static T At<T>(T e, double x, double y) where T : UIElement { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); return e; }

    static void Use(string palette) { S.Palette = palette; Theme.Apply(palette); }

    public static int Run(string dir)
    {
        _dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(_dir);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");
        int bad = 0;
        void Do(string name, Func<FrameworkElement> make, double[]? scales = null, Size? size = null)
        {
            foreach (var k in scales ?? new[] { 1.0, 1.5 })
                try { Save(Draw(make(), k, size), $"{name}_{k * 100:0}.png"); }
                catch (Exception ex) { bad++; File.AppendAllText(Path.Combine(_dir, "errors.txt"), name + ": " + ex + "\n\n"); }
        }
        MakeApps();
        Use(Theme.Names[0]);
        Do("kitten", KittenRow, new[] { 1.0, 2.0 });
        foreach (var p in Theme.Names)
        {
            Use(p);
            var n = p.Replace(" ", "").ToLowerInvariant();
            Do("bar_" + n, () => Desk(1100, 92, At(Bar(1100), 0, 28)));
            Do("panel_" + n, () => Panel(Search()));
            Do("quick_" + n, Quick, new[] { 1.5 });
            Do("settings_" + n, () => SettingsPage(780), new[] { 1.5 });
        }
        Use(Theme.Names[0]);
        foreach (var z in new[] { "Small", "Large" }) Do("bar_size_" + z.ToLowerInvariant(), () => Desk(1100, 100, At(Bar(1100, z, false), 0, 24)));
        S.Size = "Medium"; S.Center = true;
        foreach (var p in new[] { "Blossom", "Night" }) { Use(p); Do("bar_laptop_" + p.ToLowerInvariant(), () => Desk(1100, 92, At(Bar(1100, signs: Laptop), 0, 28)), new[] { 1.5, 3.0 }); }
        Use(Theme.Names[0]);
        Do("bar_low", () => Desk(1100, 92, At(Bar(1100, signs: Signs.From(Link.None, 0, true, new Signs.Power { Percent = 14, Left = 2400, Flag = 2 })), 0, 28)), new[] { 3.0 });
        Do("quick_laptop", () => QuickLaptop(true), new[] { 1.5 }); Do("quick_nolist", () => QuickLaptop(false), new[] { 1.5 });
        Do("panel_laptop", () => Panel(Search(), 650), new[] { 1.5 });
        Do("panel_small", () => Panel(Search("ca", files: true), 460), new[] { 1.5 });
        Do("panel_typed", () => Panel(Search("ca", files: true)));
        Do("panel_calc", () => Panel(Search("12*7,5")), new[] { 1.5 });
        Do("panel_empty", () => Panel(Search("qqzzx")));
        foreach (var u in Enum.GetValues(typeof(UpdateStep)).Cast<UpdateStep>()) Do("update_" + u.ToString().ToLowerInvariant(), () => Update(u), new[] { 1.5 });
        Do("menu_power", () => Menu(new Launcher(S).PowerMenu()));
        Do("menu_app", () => Menu(AppMenu()));
        Do("tooltip", () => Tip("Wi-Fi, sound and more"));
        Do("thumbs", Thumbs);
        Do("dialog", Dialog);
        Do("goodbye_installed", () => Goodbye(true)); Do("goodbye_folder", () => Goodbye(false));
        Do("update_not_yet", () => Update(UpdateStep.Failed, true), new[] { 1.5 });
        Do("settings_long", () => SettingsPage(1560), new[] { 1.0 });
        Do("setup_bar", ShortBar, new[] { 2.0 });
        try { Sheets(); } catch (Exception ex) { bad++; File.AppendAllText(Path.Combine(_dir, "errors.txt"), "sheets: " + ex + "\n"); }
        try { Ico(Path.Combine(_dir, "app.ico")); } catch (Exception ex) { bad++; File.AppendAllText(Path.Combine(_dir, "errors.txt"), "ico: " + ex + "\n"); }
        File.WriteAllText(Path.Combine(_dir, "done.txt"), bad == 0 ? "ok" : bad + " errors, see errors.txt");
        return bad;
    }

    static ContextMenu AppMenu()
    {
        var m = Theme.Menu();
        m.Items.Add(Theme.Item("Lantern Music", null, false)); m.Items.Add(Theme.Sep());
        foreach (var t in new[] { "Open new window", "Unpin from taskbar", "Move left", "Move right" }) m.Items.Add(Theme.Item(t, null));
        m.Items.Add(Theme.Sep()); m.Items.Add(Theme.Item("Close window", null));
        return m;
    }

    static void Sheets()
    {
        const double k = 1.5;
        // ---- one bar on a desktop, large
        Use(Theme.Names[0]);
        Save(Draw(Desk(1180, 300, At(new Kitten(120), 530, 60), At(Bar(1180, signs: Good), 0, 236)), 2), "preview_bar.jpg");

        // ---- everything on one sheet
        var sheet = new StackPanel { Margin = new Thickness(44, 36, 44, 40), Orientation = Orientation.Vertical };
        sheet.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 22), Children = { new Kitten(74), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0), Children = { new TextBlock { Text = "Kitty Taskbar", FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = 38, Foreground = Theme.Brush(Theme.Text) }, new TextBlock { Text = "with Mirabelle, the plum blossom kitten", FontFamily = Theme.Ui, FontSize = 17, Foreground = Theme.Brush(Theme.Dim) } } } } });
        Image P(Func<FrameworkElement> f) => Shot(Draw(f(), k), k);
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        void Col(StackPanel row, string title, params UIElement[] e) { var s = new StackPanel { Margin = new Thickness(0, 0, 30, 26) }; s.Children.Add(Title(title, 19)); foreach (var x in e) s.Children.Add(x); row.Children.Add(s); }
        static FrameworkElement Gap(double h) => new Border { Height = h };
        Col(top, "Start", P(() => Panel(Search())));
        Col(top, "Search", P(() => Panel(Search("ca", files: true))));
        Col(top, "Quick settings", P(Quick), Gap(18), P(Dialog));
        var mid = new StackPanel { Orientation = Orientation.Horizontal };
        Col(mid, "Update", P(() => Update(UpdateStep.Found)));
        Col(mid, "Nothing found", P(() => Panel(Search("qqzzx"))));
        Col(mid, "Menus and window pictures", P(() => Menu(new Launcher(S).PowerMenu())), Gap(16), P(() => Menu(AppMenu())), Gap(16), P(() => Tip("Wi-Fi, sound and more")));
        var bars = new StackPanel();
        foreach (var p in Theme.Names)
        {
            Use(p);
            var b = Draw(Desk(1180, 92, At(Bar(1180, signs: Good), 0, 20)), k);
            Use(Theme.Names[0]);
            bars.Children.Add(new TextBlock { Text = p, FontFamily = Theme.Ui, FontSize = 14, Foreground = Theme.Brush(Theme.Dim), Margin = new Thickness(4, 0, 0, 6) });
            bars.Children.Add(new Border { Child = Shot(b, k), Margin = new Thickness(0, 0, 0, 14), HorizontalAlignment = HorizontalAlignment.Left });
        }
        var low = new StackPanel { Orientation = Orientation.Horizontal };
        Col(low, "Five colour sets", bars, P(Thumbs));
        Col(low, "Settings", P(() => SettingsPage(700)));
        sheet.Children.Add(top); sheet.Children.Add(mid); sheet.Children.Add(low);
        Save(Draw(new Border { Background = Theme.Brush(C(0xF6EDE8)), Child = sheet }, 1.25), "preview_all.jpg");
    }

    /// the program icon out of the same drawing, 16 to 256 px
    static void Ico(string file)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var pics = sizes.Select(n => { var ms = new MemoryStream(); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(Draw(new Kitten(n), 1, new Size(n, n)))); enc.Save(ms); return ms.ToArray(); }).ToArray();
        using var w = new BinaryWriter(File.Create(file));
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int at = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] % 256)); w.Write((byte)(sizes[i] % 256)); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write(pics[i].Length); w.Write(at);
            at += pics[i].Length;
        }
        foreach (var p in pics) w.Write(p);
    }
}
#endif
