using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ManagedShell;

namespace KittyTaskbar;

/// Settings in plain words. Every change shows on the bar at once and is saved.
public class SettingsWindow : Window
{
    readonly Settings S;
    readonly ShellManager? _sm;
    StackPanel _body = new(), _card = new();

    public SettingsWindow(Settings s, ShellManager? sm)
    {
        S = s; _sm = sm;
        Title = "Kitty Taskbar settings";
        Width = 560; Height = 780; MinWidth = 500; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { }
        SourceInitialized += (o, e) => { Dwm.Frame(this); Room.Fit(this); };
        Restyle();
    }

    /// builds the window in the current colours (again when the colours change)
    public void Restyle()
    {
        Background = Theme.Brush(Theme.Panel); Foreground = Theme.Brush(Theme.Text);
        FontFamily = Theme.Ui; FontSize = 13.5; UseLayoutRounding = true;
        if (new System.Windows.Interop.WindowInteropHelper(this).Handle != IntPtr.Zero) Dwm.Frame(this);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 2, 0, 0) };
        words.Children.Add(new TextBlock { Text = "Make it yours", FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = 23 });
        words.Children.Add(new TextBlock { Text = $"Mirabelle looks after your bar  ·  version {Updater.Current}", FontSize = 12.5, Foreground = Theme.Brush(Theme.Dim), Margin = new Thickness(0, 2, 0, 0) });
        var head = new Grid
        {
            Children =
            {
                new Border { Background = Kitten.Gingham(Theme.Bloom, Theme.P.Dark ? 0.10 : 0.075), OpacityMask = new LinearGradientBrush(Colors.Black, Colors.Transparent, 90) },
                new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(28, 18, 24, 12), Children = { OwnPicture.Face(S, 68), words } },
            },
        };
        _body = new StackPanel { Margin = new Thickness(24, 0, 20, 22) };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        root.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = root;
        Build();
    }

    void Build()
    {
        Section("Look");
        Palettes();
        Choice("Size", new[] { "Small", "Medium", "Large" }, () => S.Size, v => S.Size = v);
        Choice("Place", new[] { "Centre", "Left" }, () => S.Center ? "Centre" : "Left", v => S.Center = v == "Centre");
        Choice("Edge of the screen", new[] { "Bottom", "Top" }, () => S.Edge, v => S.Edge = v);
        Choice("Show on", new[] { "All screens", "Main screen" }, () => S.AllScreens ? "All screens" : "Main screen", v => S.AllScreens = v == "All screens");
        Switch("Soft glass", "Lets a little of your wallpaper shine through", () => S.Glass, v => S.Glass = v);
        Switch("Little animations", "Mirabelle blinks, the blossom sways", () => S.Animations, v => S.Animations = v);

        Section("My picture");
        PictureRow("On the start button", "Any picture of yours in place of Mirabelle", S.Face, "face", true, 256, v => S.Face = v);
        PictureRow("Behind the search", "Shines softly through, so every word stays readable", S.Backdrop, "backdrop", false, 1400, v => S.Backdrop = v);
        Note("Your pictures stay on this computer and survive every update.");

        Section("On the bar");
        Switch("Search field", null, () => S.ShowSearch, v => S.ShowSearch = v);
        Switch("Date under the clock", null, () => S.ShowDate, v => S.ShowDate = v);
        Switch("Small pictures of open windows", "When the mouse rests on an app", () => S.ShowPreviews, v => S.ShowPreviews = v);
        Switch("Little icons beside the clock", null, () => S.ShowTray, v => S.ShowTray = v);
        Switch("Tuck most of them behind the arrow", null, () => S.TrayOverflow, v => S.TrayOverflow = v);
        TrayList();

        Section("Start and search");
        var name = new TextBox { Style = (Style)Application.Current.FindResource("KT.Box"), Text = S.ShownName, Width = 190, MaxLength = 40, HorizontalAlignment = HorizontalAlignment.Right };
        name.TextChanged += (s, e) => S.UserName = name.Text;
        Row("What shall I call you?", null, name);
        Switch("Windows key opens the search", null, () => S.WinKeyOpensSearch, v => S.WinKeyOpensSearch = v);
        Switch("Find my files too", null, () => S.SearchFiles, v => S.SearchFiles = v);
        Switch("Start together with Windows", null, () => Installer.StartsWithWindows, v => { S.StartWithWindows = v; Installer.StartsWithWindows = v; });

        Section("Window helper");
        Switch("Drag windows onto places", "While you drag a window, places to drop it appear", () => S.SnapEnabled, v => { S.SnapEnabled = v; Rebuild(); });
        if (S.SnapEnabled) Buttons(Theme.Button("Choose the places", () => ((App)Application.Current).ShowLayoutEditor(null)));

        Section("If something is not right");
        Note("Ctrl + Alt + Shift + T always brings the normal Windows taskbar back. It also comes back by itself when this program ends.");
        Note(Installer.HowToComeBack());
        Buttons(Theme.Button("Back to the first look", () => { S.ResetLook(); Rebuild(); }), Theme.Button("Back to the Windows taskbar", () => ((App)Application.Current).BackToWindows()));
    }

    void Rebuild() { _body.Children.Clear(); Build(); }

    // ------------------------------------------------------------------ parts
    void Section(string t)
    {
        _body.Children.Add(new TextBlock { Text = t, FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = 15, Foreground = Theme.Brush(Theme.Accent), Margin = new Thickness(6, 14, 0, 8) });
        _card = new StackPanel();
        _body.Children.Add(new Border { Child = _card, CornerRadius = Theme.R(20), Background = Theme.Brush(Theme.Card), BorderBrush = Theme.Brush(Theme.Line, 0.45), BorderThickness = new Thickness(1), Padding = new Thickness(18, 8, 14, 8) });
    }

    void Row(string label, string? hint, FrameworkElement control)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        words.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        if (hint != null) words.Children.Add(new TextBlock { Text = hint, FontSize = 12, Foreground = Theme.Brush(Theme.Dim), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
        control.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(control, Dock.Right);
        _card.Children.Add(new DockPanel { MinHeight = 32, Margin = new Thickness(0, 4, 0, 4), Children = { control, words } });
    }

    void Note(string t) => _card.Children.Add(new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush(Theme.Dim), Margin = new Thickness(0, 6, 6, 6), LineHeight = 19 });

    void Buttons(params Border[] b)
    {
        var w = new WrapPanel { Margin = new Thickness(0, 6, 0, 2) };
        foreach (var x in b) w.Children.Add(x);
        _card.Children.Add(w);
    }

    void Switch(string label, string? hint, Func<bool> get, Action<bool> set)
    {
        var cb = new CheckBox { Style = (Style)Application.Current.FindResource("KT.Switch"), IsChecked = get() };
        cb.Checked += (s, e) => set(true);
        cb.Unchecked += (s, e) => set(false);
        System.Windows.Automation.AutomationProperties.SetName(cb, label);
        Row(label, hint, cb);
    }

    void Choice(string label, string[] options, Func<string> get, Action<string> set)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        void Paint()
        {
            foreach (Border b in panel.Children)
            {
                bool on = (string)b.Tag == get();
                b.Background = on ? Theme.Brush(Theme.Accent) : Brushes.Transparent;
                ((TextBlock)b.Child).Foreground = Theme.Brush(on ? Theme.OnAccent : Theme.Text);
            }
        }
        foreach (var o in options)
        {
            var b = new Border { Tag = o, CornerRadius = Theme.R(13), Padding = new Thickness(14, 4, 14, 5), Child = new TextBlock { Text = o, FontSize = 13 }, Cursor = Cursors.Hand };
            b.MouseLeftButtonUp += (s, e) => { set(o); Paint(); };
            panel.Children.Add(b);
        }
        Paint();
        Row(label, null, new Border { Child = panel, BorderBrush = Theme.Brush(Theme.Line, 0.7), BorderThickness = new Thickness(1), CornerRadius = Theme.R(16), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Right });
    }

    /// a small look at the picture in use, one button to choose and one to go back
    void PictureRow(string label, string hint, string file, string kind, bool square, int size, Action<string> set)
    {
        var pic = OwnPicture.Load(file);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (pic != null)
            row.Children.Add(new Border { Width = 38, Height = 38, CornerRadius = Theme.R(10), Margin = new Thickness(0, 0, 10, 0), Background = new ImageBrush(pic) { Stretch = Stretch.UniformToFill }, VerticalAlignment = VerticalAlignment.Center });
        var choose = Theme.Button(pic == null ? "Choose" : "Change", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choose a picture", Filter = OwnPicture.Filter };
            if (dlg.ShowDialog(this) != true) return;
            try { var now = OwnPicture.Take(dlg.FileName, kind, square, size); OwnPicture.Drop(file); set(now); Rebuild(); }
            catch (Exception ex) { App.Log("own picture: " + ex.Message); KittyDialog.Ask("I cannot open this picture", "Please try another one, for example a PNG or a JPG.", "All right", null); }
        });
        choose.Margin = new Thickness(0);
        row.Children.Add(choose);
        if (file.Length > 0)
        {
            var back = Theme.Button(kind == "face" ? "Mirabelle" : "None", () => { OwnPicture.Drop(file); set(""); Rebuild(); });
            back.Margin = new Thickness(8, 0, 0, 0); back.ToolTip = kind == "face" ? "Put the kitten back" : "Take the picture away";
            row.Children.Add(back);
        }
        Row(label, hint, row);
    }

    /// the colour sets as small bars, painted in their own colours
    void Palettes()
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5, Margin = new Thickness(-6, 6, -2, 8) };
        foreach (var p in Theme.All)
        {
            bool on = p.Name == S.Palette;
            var mini = new Border
            {
                Height = 30, CornerRadius = Theme.R(15), Background = Theme.Brush(p.Panel), BorderBrush = Theme.Brush(p.Line), BorderThickness = new Thickness(1.2), Margin = new Thickness(7, 11, 7, 8),
                Child = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { Kitten.Flower(16, p.Bloom), new Border { Width = 16, Height = 8, CornerRadius = Theme.R(4), Background = Theme.Brush(p.Soft), Margin = new Thickness(5, 0, 5, 0) }, Kitten.Heart(10, p.Accent) } },
            };
            var b = new Border
            {
                Child = new StackPanel { Children = { mini, new TextBlock { Text = p.Name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 0, 0, 9) } } },
                CornerRadius = Theme.R(16), BorderThickness = new Thickness(on ? 2 : 1), BorderBrush = Theme.Brush(on ? Theme.Accent : Theme.Line, on ? 1 : 0.45), Background = on ? Theme.Brush(Theme.Soft) : Brushes.Transparent, Margin = new Thickness(3), Cursor = Cursors.Hand,
            };
            var name = p.Name;
            b.MouseLeftButtonUp += (s, e) => S.Palette = name;   // the app rebuilds every window, this one too
            grid.Children.Add(b);
        }
        _card.Children.Add(grid);
    }

    void TrayList()
    {
        if (_sm == null || !S.ShowTray) return;
        var icons = _sm.NotificationArea.TrayIcons.Where(i => !i.IsHidden).ToList();
        if (icons.Count == 0) return;
        Note("Always show these:");
        foreach (var icon in icons)
        {
            var ic = icon;
            var title = string.IsNullOrEmpty(icon.Title) ? "An app without a name" : icon.Title.Split('\n')[0];
            Switch(title.Length > 44 ? title[..44] + "…" : title, null, () => ic.IsPinned, v => { if (v) ic.Pin(); else ic.Unpin(); S.PinnedTray = _sm.NotificationArea.PinnedNotifyIcons ?? Array.Empty<string>(); S.Changed(nameof(Settings.PinnedTray)); });
        }
    }
}
