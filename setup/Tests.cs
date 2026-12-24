#if KITTY_TEST
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace KittyTaskbar;

/// Pictures of every page, and the real window with its real buttons on a desktop nobody sees. Only in the test build.
internal static class SetupTests
{
    static void Pump(double seconds)
    {
        var f = new DispatcherFrame();
        var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (s, e) => { t.Stop(); f.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(f);
    }

    static void Save(FrameworkElement e, double scale, string file)
    {
        var s = new Size(652, 592);
        e.Measure(s); e.Arrange(new Rect(s)); e.UpdateLayout();
        e.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        e.UpdateLayout();
        var r = new RenderTargetBitmap((int)(s.Width * scale), (int)(s.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var on = new DrawingVisual();
        using (var d = on.RenderOpen()) d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xE9, 0xE4, 0xEC), Color.FromRgb(0xD8, 0xDF, 0xE8), 60), null, new Rect(s));
        r.Render(on); r.Render(e);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(r));
        using var fs = File.Create(file); enc.Save(fs);
    }

    public static int Pictures(string dir)
    {
        Directory.CreateDirectory(dir);
        SetupProgram.Begin();
        foreach (var (name, page, problem, x, step) in new[]
        {
            ("1_welcome", Page.Welcome, "", 0.0, ""), ("2_working", Page.Working, "", 0.58, "Putting everything in its place"), ("3_done", Page.Done, "", 1, ""),
            ("4_failed", Page.Failed, "The new bar did not want to start on this computer.", 0, ""), ("5_ask", Page.AskRemove, "", 0, ""), ("6_removed", Page.Removed, "", 1, ""),
        })
            foreach (var k in new[] { 1.0, 1.5 })
            {
                var w = new SetupWindow();
                w.Pretend(page, problem, x, step);
                var c = (FrameworkElement)w.Content; w.Content = null;
                System.Windows.Documents.TextElement.SetFontFamily(c, w.FontFamily); System.Windows.Documents.TextElement.SetForeground(c, w.Foreground); System.Windows.Documents.TextElement.SetFontSize(c, w.FontSize);
                c.UseLayoutRounding = true;
                Save(c, k, Path.Combine(dir, $"{name}_{k * 100:0}.png"));
            }
        return 0;
    }

    // ------------------------------------------------------------------
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int what, StringBuilder s, int bytes, out int need);

    static IEnumerable<T> Under<T>(DependencyObject? o) where T : DependencyObject
    {
        if (o == null) yield break;
        if (o is T t) yield return t;
        for (int i = 0, n = o is Visual ? VisualTreeHelper.GetChildrenCount(o) : 0; i < n; i++) foreach (var x in Under<T>(VisualTreeHelper.GetChild(o, i))) yield return x;
    }

    /// the whole way through the real window: install, look, open again, remove
    public static int Windows(string dir)
    {
        var name = new StringBuilder(200);
        GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, name, 400, out _);
        if (!name.ToString().StartsWith("KittyCheck")) return 7;   // never on a desktop somebody looks at
        Directory.CreateDirectory(dir);
        var sb = new StringBuilder();
        SetupWindow w = null!;
        void Do(string what, Func<bool> f)
        {
            bool ok = false; string bad = "";
            try { ok = f(); } catch (Exception ex) { bad = "   -> " + ex.ToString().Replace("\r", "").Replace("\n", " | "); }
            sb.AppendLine((ok ? "+ " : "- ") + what + bad + (ok || w == null ? "" : $"   [page {w.Now}: {string.Join(" / ", Under<TextBlock>(w).Select(t => t.Text))}]"));
        }
        bool Reads(string words) => Under<TextBlock>(w).Any(t => t.IsVisible && t.Text.Has(words));
        void Press(string text)
        {
            var b = Under<Button>(w).First(x => x.IsVisible && x.IsEnabled && (x.Content as string == text || System.Windows.Automation.AutomationProperties.GetName(x) == text));
            ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();
            Pump(0.1);
        }
        bool Until(Func<bool> f, double s) { for (int i = 0; i < s * 10; i++) { if (f()) return true; Pump(0.1); } return f(); }
        void Shot(string n) { var r = new RenderTargetBitmap(652, 592, 96, 96, PixelFormats.Pbgra32); r.Render((Visual)w.Content); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(r)); using var fs = File.Create(Path.Combine(dir, n)); enc.Save(fs); }

        var app = SetupProgram.Begin();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        void Open() { w = new SetupWindow(); w.Show(); Pump(0.5); }
        Do("the window opens with one button and the tick is on", () => { Open(); return Reads("Kitty Taskbar") && Under<Button>(w).Count(b => b.IsVisible) == 2 && Under<CheckBox>(w).Single().IsChecked == true; });
        Do("the keyboard is on Install", () => Under<Button>(w).Single(b => b.Content as string == "Install").IsFocused || Under<Button>(w).Single(b => b.Content as string == "Install").IsDefault);
        Do("nothing was done before the click", () => Steps.Installed == null);
        Do("Install: works, and cannot be closed meanwhile", () => { Press("Install"); bool busy = w.Now == Page.Working; w.Close(); Pump(0.05); return busy && w.IsVisible; });
        Do("the page moves along", () => { bool a = Until(() => Under<TextBlock>(w).Any(t => t.Text.EndsWith("…") && t.Text != "One moment…"), 3); Shot("working.png"); return a; });
        Do("done, with the way back in words", () => Until(() => w.Now == Page.Done, 60) && Reads("All done!") && Reads("Ctrl + Alt + Shift + K"));
        Do("it is really installed", () => Steps.Installed == Steps.Mine && Places.StartsWithWindows);
        Do("Lovely closes the window", () => { Pump(1.5); Shot("done.png"); Press("Lovely"); return !w.IsVisible; });
        Do("opened again: it knows that it is there", () => { Open(); Shot("again.png"); return Reads("already here") && Under<Button>(w).Any(b => b.Content as string == "Remove"); });
        Do("without the tick, Install again", () => { var t = Under<CheckBox>(w).Single(); ((IToggleProvider)new CheckBoxAutomationPeer(t).GetPattern(PatternInterface.Toggle)).Toggle(); Pump(0.1); Press("Install again"); return Until(() => w.Now == Page.Done, 60) && !Places.StartsWithWindows; });
        Do("the next time the tick shows what is set", () => { w.Close(); Open(); return Under<CheckBox>(w).Single().IsChecked == false; });
        Do("Remove asks first", () => { Press("Remove"); return w.Now == Page.AskRemove && Steps.Installed != null; });
        Do("Keep it", () => { Press("Keep it"); return w.Now == Page.Welcome && Steps.Installed != null; });
        Do("Remove for real", () => { Press("Remove"); Press("Remove"); return Until(() => w.Now == Page.Removed, 60) && Steps.Installed == null; });
        Do("closed", () => { Shot("removed.png"); Press("Close"); return !w.IsVisible; });
        File.WriteAllText(Path.Combine(dir, "window.txt"), sb.ToString());
        return 0;
    }
}
#endif
