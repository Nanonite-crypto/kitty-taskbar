using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KittyTaskbar;

/// Editor for Window places: split zones into columns or rows, drag the lines to resize,
/// remove zones, and create, copy, rename or delete layouts. Changes save at once.
public class LayoutEditor : Window
{
    const double CanvasW = 640, CanvasH = 360;
    readonly Settings S;
    readonly StackPanel _list = new();
    readonly Border _stage = new() { Width = CanvasW, Height = CanvasH, CornerRadius = Theme.R(10), ClipToBounds = true };
    readonly TextBox _name;
    readonly TextBlock _star = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _starBtn;
    SnapLayout? _cur;
    int _zoneNo;

    public LayoutEditor(Settings s, string? select = null)
    {
        S = s;
        Title = "Window places";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Theme.Brush(Theme.Panel);
        Foreground = Theme.Brush(Theme.Text);
        FontFamily = Theme.Ui; FontSize = 13;
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { }
        SourceInitialized += (o, e) => { Dwm.Frame(this); Room.Limit(this); };

        _name = new TextBox
        {
            Width = 260, Padding = new Thickness(6, 3, 6, 3), FontSize = 14,
            Background = Theme.Brush(Theme.Panel), Foreground = Theme.Brush(Theme.Text), BorderBrush = Theme.Brush(Theme.Line, 0.35), CaretBrush = Theme.Brush(Theme.Text),
        };
        _name.TextChanged += (o, e) => Rename(_name.Text);
        _starBtn = new Border
        {
            Child = _star, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(12, 0, 0, 0), CornerRadius = Theme.R(8), BorderThickness = new Thickness(1),
            BorderBrush = Theme.Brush(Theme.Accent, 0.55), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            ToolTip = "Show this layout in the snap bar (drag a window to the top centre). Up to 5.",
        };
        _starBtn.MouseEnter += (o, e) => _starBtn.Background = Theme.Brush(Theme.Accent, 0.12);
        _starBtn.MouseLeave += (o, e) => _starBtn.Background = Brushes.Transparent;
        _starBtn.MouseLeftButtonUp += (o, e) => ToggleBar();

        var left = new DockPanel { Width = 210, Margin = new Thickness(0, 0, 18, 0) };
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(Btn("New", () => Add(new SnapLayout { Name = Unique("My layout"), Root = new LayoutNode { Split = "H", Sizes = new() { 1, 1 }, Kids = new() { new(), new() } } })));
        buttons.Children.Add(Btn("Copy", () => { if (_cur != null) Add(new SnapLayout { Name = Unique(_cur.Name + " copy"), Root = _cur.Root.Clone() }); }));
        buttons.Children.Add(Btn("Delete", Delete, true));
        DockPanel.SetDock(buttons, Dock.Bottom);
        left.Children.Add(buttons);
        left.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 420 });

        var right = new StackPanel();
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        nameRow.Children.Add(new TextBlock { Text = "Name", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Foreground = Theme.Brush(Theme.Dim) });
        nameRow.Children.Add(_name);
        nameRow.Children.Add(_starBtn);
        right.Children.Add(nameRow);
        right.Children.Add(_stage);
        right.Children.Add(new TextBlock
        {
            Text = "⇆ splits a zone into columns, ⇅ into rows, ✕ removes it. Drag the lines between zones to resize. Pick which screen uses a layout in the taskbar settings.",
            TextWrapping = TextWrapping.Wrap, Width = CanvasW, Margin = new Thickness(0, 10, 0, 0), FontSize = 12, Foreground = Theme.Brush(Theme.Dim, 0.85),
        });

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(new TextBlock { Text = "Window places", FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = 22 });
        head.Children.Add(new TextBlock { Text = "Drag a window by its title and drop it on a place", FontSize = 11, Foreground = Theme.Brush(Theme.Dim, 0.8) });

        var body = new StackPanel { Orientation = Orientation.Horizontal };
        body.Children.Add(left);
        body.Children.Add(right);
        var root = new StackPanel { Margin = new Thickness(22) };
        root.Children.Add(head);
        root.Children.Add(body);
        Content = new Viewbox { Child = root, StretchDirection = StretchDirection.DownOnly };   // a very small screen: all of it, a little smaller

        Select(S.Layouts.FirstOrDefault(l => l.Name == select) ?? S.Layouts.FirstOrDefault());
    }

    // ---------------------------------------------------------------- layouts
    string Unique(string baseName)
    {
        var n = baseName; int i = 2;
        while (S.Layouts.Any(l => l.Name == n)) n = baseName + " " + i++;
        return n;
    }

    void Add(SnapLayout l) { S.Layouts.Add(l); Save(); Select(l); }

    void Delete()
    {
        if (_cur == null || S.Layouts.Count <= 1) return;
        int i = S.Layouts.IndexOf(_cur);
        foreach (var k in S.MonitorLayouts.Where(kv => kv.Value == _cur.Name).Select(kv => kv.Key).ToList()) S.MonitorLayouts.Remove(k);
        S.BarLayouts.Remove(_cur.Name);
        S.Layouts.Remove(_cur);
        Save(nameof(Settings.MonitorLayouts));
        Select(S.Layouts[Math.Min(i, S.Layouts.Count - 1)]);
    }

    void Rename(string name)
    {
        if (_cur == null) return;
        name = name.Trim();
        if (name.Length == 0 || name == _cur.Name || S.Layouts.Any(l => l != _cur && l.Name == name)) return;
        foreach (var k in S.MonitorLayouts.Where(kv => kv.Value == _cur.Name).Select(kv => kv.Key).ToList()) S.MonitorLayouts[k] = name;
        int bi = S.BarLayouts.IndexOf(_cur.Name);
        if (bi >= 0) S.BarLayouts[bi] = name;
        _cur.Name = name;
        Save(nameof(Settings.MonitorLayouts));
        FillList();
    }

    void ToggleBar()
    {
        if (_cur == null) return;
        if (S.BarLayouts.Contains(_cur.Name)) S.BarLayouts.Remove(_cur.Name);
        else if (S.BarLayouts.Count >= 5) { _star.Text = "Bar is full (5), unstar one first"; return; }
        else S.BarLayouts.Add(_cur.Name);
        S.Changed(nameof(Settings.BarLayouts));
        PaintStar();
        FillList();
    }

    void PaintStar()
    {
        bool on = _cur != null && S.BarLayouts.Contains(_cur.Name);
        _star.Text = on ? "★ In snap bar" : "☆ Add to snap bar";
        _star.Foreground = Theme.Brush(Theme.Accent, on ? 1 : 0.8);
    }

    void Select(SnapLayout? l)
    {
        _cur = l;
        _name.Text = l?.Name ?? "";
        PaintStar();
        FillList();
        Draw();
    }

    void Save(string? also = null)
    {
        S.Changed(nameof(Settings.Layouts));
        if (also != null) S.Changed(also);
    }

    void FillList()
    {
        _list.Children.Clear();
        var line = Theme.Line;
        foreach (var l in S.Layouts)
        {
            var lay = l;
            bool on = l == _cur;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(SnapLayouts.Preview(l, 48, 27, on ? Theme.Accent : line));
            row.Children.Add(new TextBlock { Text = (S.BarLayouts.Contains(l.Name) ? "★ " : "") + l.Name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Foreground = Theme.Brush(on ? Theme.Accent : Theme.Text, on ? 1 : 0.85) });
            var b = new Border { Child = row, Padding = new Thickness(8, 6, 8, 6), CornerRadius = Theme.R(7), Cursor = Cursors.Hand, Background = on ? Theme.Brush(Theme.Soft) : Brushes.Transparent, Margin = new Thickness(0, 1, 0, 1) };
            b.MouseEnter += (o, e) => { if (lay != _cur) b.Background = Theme.Brush(Theme.Soft, 0.6); };
            b.MouseLeave += (o, e) => { if (lay != _cur) b.Background = Brushes.Transparent; };
            b.MouseLeftButtonUp += (o, e) => Select(lay);
            _list.Children.Add(b);
        }
    }

    // ---------------------------------------------------------------- zone tree
    void Draw()
    {
        _zoneNo = 0;
        _stage.Background = Theme.Brush(Theme.Panel);
        _stage.BorderBrush = Theme.Brush(Theme.Line, 0.3);
        _stage.BorderThickness = new Thickness(1);
        _stage.Child = _cur == null ? null : Render(_cur.Root, null);
    }

    void Changed() { Save(); Draw(); FillList(); }

    FrameworkElement Render(LayoutNode n, LayoutNode? parent)
    {
        var line = Theme.Line;
        if (n.IsZone)
        {
            int no = ++_zoneNo;
            var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8) };
            tools.Children.Add(Tool("⇆", "Split into columns", () => { SplitZone(n, parent, "H"); Changed(); }));
            tools.Children.Add(Tool("⇅", "Split into rows", () => { SplitZone(n, parent, "V"); Changed(); }));
            if (parent != null) tools.Children.Add(Tool("✕", "Remove this zone", () => { RemoveZone(n, parent); Changed(); }));
            var g = new Grid();
            g.Children.Add(new TextBlock { Text = no.ToString(), FontSize = 30, FontWeight = FontWeights.Light, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Brush(Theme.Text, 0.6) });
            g.Children.Add(tools);
            return new Border
            {
                Margin = new Thickness(3), CornerRadius = Theme.R(8), BorderThickness = new Thickness(1.5),
                BorderBrush = Theme.Brush(line, 0.6), Background = Theme.Brush(line, 0.08), Child = g, MinWidth = 40, MinHeight = 40,
            };
        }

        bool cols = n.Split != "V";
        var grid = new Grid();
        var defs = new List<DefinitionBase>();
        for (int i = 0; i < n.Kids.Count; i++)
        {
            if (n.Sizes.Count <= i) n.Sizes.Add(1);
            if (i > 0)
            {
                if (cols) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                else grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var sp = new GridSplitter
                {
                    ResizeBehavior = GridResizeBehavior.PreviousAndNext, ShowsPreview = false, Background = Theme.Brush(line, 0.01),
                    Width = cols ? 8 : double.NaN, Height = cols ? double.NaN : 8,
                    HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    Cursor = cols ? Cursors.SizeWE : Cursors.SizeNS, ToolTip = "Drag to resize",
                };
                sp.MouseEnter += (o, e) => sp.Background = Theme.Brush(Theme.Accent, 0.7);
                sp.MouseLeave += (o, e) => sp.Background = Theme.Brush(line, 0.01);
                sp.DragCompleted += (o, e) => ReadSizes(n, defs, cols);
                Place(grid, sp, cols, grid.Children.Count == 0 ? 0 : (cols ? grid.ColumnDefinitions.Count : grid.RowDefinitions.Count) - 1);
            }
            DefinitionBase def;
            if (cols) { var cd = new ColumnDefinition { Width = new GridLength(Math.Max(0.01, n.Sizes[i]), GridUnitType.Star), MinWidth = 40 }; grid.ColumnDefinitions.Add(cd); def = cd; }
            else { var rd = new RowDefinition { Height = new GridLength(Math.Max(0.01, n.Sizes[i]), GridUnitType.Star), MinHeight = 40 }; grid.RowDefinitions.Add(rd); def = rd; }
            defs.Add(def);
            var child = Render(n.Kids[i], n);
            Place(grid, child, cols, (cols ? grid.ColumnDefinitions.Count : grid.RowDefinitions.Count) - 1);
        }
        return grid;
    }

    static void Place(Grid g, UIElement e, bool cols, int index)
    {
        if (cols) Grid.SetColumn(e, index); else Grid.SetRow(e, index);
        g.Children.Add(e);
    }

    void ReadSizes(LayoutNode n, List<DefinitionBase> defs, bool cols)
    {
        var sizes = defs.Select(d => cols ? ((ColumnDefinition)d).ActualWidth : ((RowDefinition)d).ActualHeight).ToList();
        double total = sizes.Sum();
        if (total <= 0) return;
        n.Sizes = sizes.Select(v => Math.Round(v / total, 4)).ToList();
        Save();
        FillList();
    }

    static void SplitZone(LayoutNode zone, LayoutNode? parent, string dir)
    {
        if (parent != null && parent.Split == dir)
        {
            int i = parent.Kids.IndexOf(zone);
            double half = parent.Sizes[i] / 2;
            parent.Sizes[i] = half;
            parent.Kids.Insert(i + 1, new LayoutNode());
            parent.Sizes.Insert(i + 1, half);
        }
        else
        {
            zone.Split = dir;
            zone.Kids = new() { new LayoutNode(), new LayoutNode() };
            zone.Sizes = new() { 1, 1 };
        }
    }

    static void RemoveZone(LayoutNode zone, LayoutNode parent)
    {
        int i = parent.Kids.IndexOf(zone);
        if (i < 0) return;
        parent.Kids.RemoveAt(i);
        if (i < parent.Sizes.Count) parent.Sizes.RemoveAt(i);
        if (parent.Kids.Count == 1)
        {
            var only = parent.Kids[0];   // one zone left: the split collapses into it
            parent.Split = only.Split; parent.Sizes = only.Sizes; parent.Kids = only.Kids;
        }
    }

    // ---------------------------------------------------------------- controls
    Border Tool(string glyph, string tip, Action click)
    {
        var line = Theme.Line;
        var b = new Border
        {
            Width = 28, Height = 26, CornerRadius = Theme.R(6), Margin = new Thickness(2, 0, 2, 0), Cursor = Cursors.Hand, ToolTip = tip,
            Background = Theme.Brush(Theme.Panel, 0.8), BorderBrush = Theme.Brush(line, 0.4), BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = glyph, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Brush(Theme.Text) },
        };
        b.MouseEnter += (o, e) => b.Background = Theme.Brush(line, 0.3);
        b.MouseLeave += (o, e) => b.Background = Theme.Brush(Theme.Panel, 0.8);
        b.MouseLeftButtonUp += (o, e) => { e.Handled = true; click(); };
        return b;
    }

    static Border Btn(string text, Action click, bool warn = false)
    {
        var c = warn ? Theme.Dim : Theme.Accent;
        var b = new Border
        {
            Child = new TextBlock { Text = text, Foreground = Theme.Brush(c) }, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 6),
            CornerRadius = Theme.R(8), BorderThickness = new Thickness(1), BorderBrush = Theme.Brush(c, 0.55), Background = Brushes.Transparent, Cursor = Cursors.Hand,
        };
        b.MouseEnter += (s, e) => b.Background = Theme.Brush(c, 0.12);
        b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (s, e) => click();
        return b;
    }

}
