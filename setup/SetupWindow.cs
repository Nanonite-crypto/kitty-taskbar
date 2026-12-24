using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace KittyTaskbar;

internal enum Page { Welcome, Working, Done, Failed, AskRemove, Removing, Removed }

/// The one window of the setup: Mirabelle looks over a picture of the bar, below it a few words and one or two buttons.
internal sealed class SetupWindow : Window
{
    const double W = 600, H = 540, Shade = 26, Art = 222;
    static readonly Settings S = new();
    readonly Grid _kitten = new() { Width = 150, Height = 150, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 38, 0, 0) };
    readonly Canvas _sky = new() { IsHitTestVisible = false, ClipToBounds = false };
    readonly Border _page = new() { VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(56, Art + 18, 56, 22) };
    readonly Button _shut;
    Border? _fill;
    Canvas? _tip;
    TextBlock? _step;
    CheckBox? _tick;
    bool _withWindows = Steps.WantsStart;
    string _problem = "";

    internal Page Now { get; private set; }

    public SetupWindow()
    {
        Title = "Kitty Taskbar Setup";
        Width = W + 2 * Shade; Height = H + 2 * Shade;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.CanMinimize; AllowsTransparency = true; Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Theme.Ui; FontSize = 14; Foreground = Theme.Brush(Theme.Text); UseLayoutRounding = true;

        _shut = new Button { Style = Look("Shut"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 14, 0) };
        AutomationProperties.SetName(_shut, "Close");
        _shut.Click += (o, e) => Close();
        var card = new Border { CornerRadius = Theme.R(28), Background = Theme.Brush(Theme.Panel) };
        var inside = new Grid { Children = { Scenery(), _page, _shut } };
        inside.Clip = new RectangleGeometry(new Rect(0, 0, W, H), 28, 28);
        var all = new Grid
        {
            Width = W, Height = H, Margin = new Thickness(Shade), Children =
            {
                new Border { CornerRadius = Theme.R(28), Background = Theme.Brush(Theme.Panel), Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 5, Direction = 270, Opacity = 0.28, Color = Theme.Text } },
                card, inside, new Border { CornerRadius = Theme.R(28), BorderBrush = Theme.Brush(Theme.Line), BorderThickness = new Thickness(1.2), IsHitTestVisible = false },
            },
        };
        Content = all;
        // a very small screen: the whole window gets smaller instead of losing its button
        double k = Math.Min(1, Math.Min(SystemParameters.WorkArea.Height / Height, SystemParameters.WorkArea.Width / Width));
        if (k < 1) { all.LayoutTransform = new ScaleTransform(k, k); Width *= k; Height *= k; }

        MouseLeftButtonDown += (o, e) => { try { DragMove(); } catch { } };
        PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape && !Busy) { e.Handled = true; Close(); } };
        Closing += (o, e) => e.Cancel = Busy;   // never in the middle of the change
        Show(Page.Welcome);
    }

    bool Busy => Now is Page.Working or Page.Removing;
    static Style Look(string key) => (Style)Application.Current.FindResource(key);

    // ------------------------------------------------------------------ the picture
    static Path Shape(string d, Color fill, Color? line = null, double w = 0) => new() { Data = Geometry.Parse(d), Fill = Theme.Brush(fill), Stroke = line is { } l ? Theme.Brush(l) : null, StrokeThickness = w, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
    static Color C(uint v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);

    Grid Scenery()
    {
        var back = new Canvas
        {
            Width = W, Height = Art, ClipToBounds = true, Background = new LinearGradientBrush(C(0xCFE3F3), C(0xFCE9E1), 90),
            Children =
            {
                Shape($"M0,{Art} L0,132 C110,104 230,150 340,132 C440,116 540,118 600,112 L600,{Art} Z", C(0xDDE6D2)),
                Shape($"M0,{Art} L0,166 C140,150 230,182 360,170 C470,160 540,164 600,154 L600,{Art} Z", C(0xC5D9BE)),
                Shape($"M0,{Art} L0,200 C160,186 300,210 420,200 C500,194 560,196 600,190 L600,{Art} Z", C(0xAFCBAA)),
            },
        };
        var bar = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/KittyTaskbarSetup;component/bar.png")), Width = 600, Height = 58, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 151, 0, 0) };
        RenderOptions.SetBitmapScalingMode(bar, BitmapScalingMode.HighQuality);
        // two paws on the edge of the bar
        Color fur = Color.FromRgb(0xFF, 0xF4, 0xE4), rim = Color.FromRgb(0x9B, 0x57, 0x3C);
        Canvas Paw(double x)
        {
            var c = new Canvas { Width = 30, Height = 22, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(x, 145, 0, 0) };
            c.Children.Add(Shape("M4,13 C2,4 8,1 15,1 C22,1 28,4 26,13 C25,19 20,20.5 15,20.5 C10,20.5 5,19 4,13 Z", fur, rim, 2));
            c.Children.Add(Shape("M11.4,13.5 V18.6 M18.6,13.5 V18.6", Colors.Transparent, rim, 1.7));
            return c;
        }
        return new Grid { Height = Art, VerticalAlignment = VerticalAlignment.Top, Children = { back, _kitten, bar, Paw(236), Paw(334), _sky } };
    }

    void Mood(bool sleepy, bool happy = false)
    {
        var k = new Kitten(136, sleepy).Alive(S);
        k.VerticalAlignment = VerticalAlignment.Top;
        _kitten.Children.Clear(); _kitten.Children.Add(k);
        if (happy) k.Loaded += (o, e) => { k.Sway(); Hearts(); };
    }

    /// a handful of hearts float up once
    void Hearts()
    {
        if (!Os.Motion(S)) return;
        double[] x = { 205, 236, 300, 362, 394 };
        for (int i = 0; i < x.Length; i++)
        {
            var h = Kitten.Heart(i % 2 == 0 ? 17 : 12, i % 2 == 0 ? Theme.Bloom : Theme.Accent);
            var move = new TranslateTransform();
            h.RenderTransform = move; h.Opacity = 0;
            Canvas.SetLeft(h, x[i]); Canvas.SetTop(h, i == 2 ? 30 : 74);
            _sky.Children.Add(h);
            var from = TimeSpan.FromMilliseconds(180 * i);
            var fade = new DoubleAnimationUsingKeyFrames { BeginTime = from };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.Zero)); fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(260))); fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(900))); fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.FromMilliseconds(1700)));
            fade.Completed += (o, e) => _sky.Children.Remove(h);
            h.BeginAnimation(OpacityProperty, fade);
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, i == 2 ? -26 : -52, TimeSpan.FromMilliseconds(1700)) { BeginTime = from, EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    // ------------------------------------------------------------------ the pages
    StackPanel _top = new(), _low = new();
    void Say(string title, string text)
    {
        _top.Children.Add(new TextBlock { Text = title, FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = 26, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
        if (text.Length > 0) _top.Children.Add(Words(text, 14.5, new Thickness(10, 8, 10, 0)));
    }
    static TextBlock Words(string text, double size, Thickness margin) => new() { Text = text, FontSize = size, LineHeight = size * 1.48, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush(Theme.Dim), Margin = margin };

    void Buttons(params (string text, Action click)[] b)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < b.Length; i++)
        {
            var (text, click) = b[i];
            var x = new Button { Content = text, Style = Look(i == 0 ? "Main" : "Quiet"), Margin = new Thickness(5, 0, 5, 0), MinWidth = i == 0 ? 168 : 120, IsDefault = i == 0 };
            x.Click += (o, e) => click();
            row.Children.Add(x);
        }
        _low.Children.Add(row);
    }
    void Small(string text) => _low.Children.Add(Words(text, 12.5, new Thickness(0, 14, 0, 0)));

    internal void Show(Page page)
    {
        Now = page;
        _fill = null; _tip = null; _step = null; _tick = null;
        _shut.IsEnabled = !Busy;
        _top = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        _low = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        Mood(page is Page.Failed or Page.Removed or Page.AskRemove, page == Page.Done);
        switch (page)
        {
            case Page.Welcome:
                var there = Steps.Installed;
                if (there == null)
                    Say("Kitty Taskbar", "A soft new taskbar and search for your computer, looked after by Mirabelle the kitten.");
                else if (there < Steps.Mine)
                    Say("Something new for you", $"You have version {there}. This is version {Steps.Mine}. Your pins, colours and pictures stay.");
                else if (there == Steps.Mine)
                    Say("Kitty Taskbar is already here", $"You have version {there}. Install it again if something is not right. Your pins, colours and pictures stay.");
                else
                {
                    Say("You have a newer one", $"Version {there} is on this computer, and this setup only brings version {Steps.Mine}. There is nothing to do.");
                    Buttons(("Good", Close), ("Remove", () => Show(Page.AskRemove)));
                    break;
                }
                _tick = new CheckBox { Style = Look("Tick"), Content = "Start together with Windows", IsChecked = _withWindows, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
                _tick.Checked += (o, e) => _withWindows = true;   // not Click: a screen reader ticks it without a click
                _tick.Unchecked += (o, e) => _withWindows = false;
                _top.Children.Add(_tick);
                if (there == null) Buttons(("Install", Install));
                else Buttons((there < Steps.Mine ? "Update" : "Install again", Install), ("Remove", () => Show(Page.AskRemove)));
                Small("Only for you on this computer. Your Windows taskbar stays safe:\nCtrl + Alt + Shift + T brings it back at any time.");
                break;
            case Page.Working:
                Say("One moment…", "");
                Bar();
                break;
            case Page.Removing:
                Say("Tidying up…", "");
                Bar();
                break;
            case Page.Done:
                Say("All done!", "Your new taskbar is waiting at the edge of the screen.");
                Hints("The Windows key or a click on Mirabelle opens the search.",
                    "Colours, size and your own pictures: right-click the bar, then Settings.",
                    "Back to the Windows taskbar: Ctrl + Alt + Shift + T.",
                    "Back to Kitty: the icon on your desktop, or Ctrl + Alt + Shift + K.");
                Buttons(("Lovely", Close));
                break;
            case Page.Failed:
                Say("That did not work", _problem);
                _top.Children.Add(Words("Nothing is lost. Your taskbar is as it was before.", 14.5, new Thickness(10, 6, 10, 0)));
                Buttons(("Try again", () => Show(Page.Welcome)), ("Close", Close));
                var link = new Button { Style = Look("Link"), Content = "Show the notes", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
                link.Click += (o, e) => { try { Process.Start(new ProcessStartInfo("notepad.exe", "\"" + Steps.NotesFile + "\"") { UseShellExecute = false }); } catch { } };
                _low.Children.Add(link);
                break;
            case Page.AskRemove:
                Say("Take Kitty Taskbar off this computer?", "The normal Windows taskbar comes back. Your colours, pins and pictures in this program are removed.");
                Buttons(("Keep it", () => Show(Page.Welcome)), ("Remove", Remove));
                break;
            case Page.Removed:
                Say("All gone", "Your Windows taskbar is back. If you miss Mirabelle, just open this setup again. Bye bye!");
                Buttons(("Close", Close));
                break;
        }
        _page.Child = new Grid { Children = { _top, _low } };
        if (IsLoaded) Dispatcher.BeginInvoke(() => (_low.Children.OfType<Panel>().FirstOrDefault()?.Children.OfType<Button>().FirstOrDefault())?.Focus(), DispatcherPriority.Loaded);
    }

    void Hints(params string[] lines)
    {
        var list = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        foreach (var l in lines)
        {
            var h = Kitten.Heart(11, Theme.Bloom); h.Margin = new Thickness(0, 5, 12, 0); h.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(h, Dock.Left);
            list.Children.Add(new DockPanel { Margin = new Thickness(6, 3, 0, 3), Children = { h, new TextBlock { Text = l, FontSize = 13.5, LineHeight = 20, TextWrapping = TextWrapping.Wrap } } });
        }
        _top.Children.Add(list);
    }

    const double Track = 380;
    void Bar()
    {
        _step = Words("", 14.5, new Thickness(0, 10, 0, 0));
        _top.Children.Add(_step);
        _fill = new Border { CornerRadius = Theme.R(6), Background = Theme.Brush(Theme.Accent), HorizontalAlignment = HorizontalAlignment.Left, Height = 12, Width = 12 };
        _tip = Kitten.Flower(30, Theme.Bloom, true);
        _tip.HorizontalAlignment = HorizontalAlignment.Left; _tip.VerticalAlignment = VerticalAlignment.Center; _tip.RenderTransformOrigin = new Point(0.5, 0.5);
        _top.Children.Add(new Grid { Width = Track, Height = 34, Margin = new Thickness(0, 34, 0, 0), Children = { new Border { Height = 12, CornerRadius = Theme.R(6), Background = Theme.Brush(Theme.Soft) }, _fill, _tip } });
        Progress(0, "");
        AutomationProperties.SetName(_fill, "Progress");
    }

    /// a blossom rolls along at the tip of the bar
    internal void Progress(double x, string step)
    {
        if (_fill == null || _tip == null || _step == null) return;
        x = Compat.Clamp(x, 0, 1);
        double at = 12 + (Track - 12) * x;
        _fill.Width = at;
        _tip.Margin = new Thickness(Math.Min(Track - 24, Math.Max(-4, at - 20)), 0, 0, 0);
        _tip.RenderTransform = new RotateTransform(x * 720);
        if (step.Length > 0 && _step.Text != step + "…") _step.Text = step + "…";
    }

    // ------------------------------------------------------------------ the work, on another thread
    void Install() => Work(Page.Working, tell => Steps.Install(_withWindows, tell), Page.Done);
    void Remove() => Work(Page.Removing, Steps.Uninstall, Page.Removed);

    async void Work(Page during, Action<Action<double, string>> what, Page after)
    {
        if (Busy) return;
        Show(during);
        string? bad = null;
        var least = Task.Delay(1200);   // quick computers: long enough to read
        await Task.Run(() =>
        {
            try { what((x, s) => Dispatcher.BeginInvoke(() => Progress(x, s))); }
            catch (Exception ex) { bad = ex is SetupException s ? s.Words : "Something unexpected happened."; }
        });
        await least;
        if (bad != null) { _problem = bad; Show(Page.Failed); return; }
        if (after == Page.Removed) _withWindows = true;
        Show(after);
        Activate();
    }

#if KITTY_TEST
    internal void Pretend(Page page, string problem, double x, string step) { _problem = problem; Show(page); Progress(x, step); }
#endif
}
