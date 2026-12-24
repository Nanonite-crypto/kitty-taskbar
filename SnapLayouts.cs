using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KittyTaskbar;

/// A layout is a tree: a zone (no kids) or a split into columns ("H") or rows ("V") with relative sizes.
public class LayoutNode
{
    public string Split { get; set; } = "";
    public List<double> Sizes { get; set; } = new();
    public List<LayoutNode> Kids { get; set; } = new();
    [ScriptIgnore] public bool IsZone => Kids.Count == 0;

    public LayoutNode Clone() => new() { Split = Split, Sizes = Sizes.ToList(), Kids = Kids.Select(k => k.Clone()).ToList() };
}

public class SnapLayout
{
    public string Name { get; set; } = "";
    public LayoutNode Root { get; set; } = new();
}

internal static class SnapLayouts
{
    public const string DefaultName = "Priority";

    static LayoutNode Z() => new();
    static LayoutNode Cols(double[] sizes, params LayoutNode[] kids) => new() { Split = "H", Sizes = sizes.ToList(), Kids = kids.ToList() };
    static LayoutNode Rows(double[] sizes, params LayoutNode[] kids) => new() { Split = "V", Sizes = sizes.ToList(), Kids = kids.ToList() };

    public static List<SnapLayout> Presets() => new()
    {
        new() { Name = "Priority", Root = Cols(new[] { 1.0, 2, 1 }, Z(), Z(), Z()) },
        new() { Name = "Halves", Root = Cols(new[] { 1.0, 1 }, Z(), Z()) },
        new() { Name = "Thirds", Root = Cols(new[] { 1.0, 1, 1 }, Z(), Z(), Z()) },
        new() { Name = "Focus left", Root = Cols(new[] { 2.0, 1 }, Z(), Z()) },
        new() { Name = "Focus right", Root = Cols(new[] { 1.0, 2 }, Z(), Z()) },
        new() { Name = "Quarters", Root = Cols(new[] { 1.0, 1 }, Rows(new[] { 1.0, 1 }, Z(), Z()), Rows(new[] { 1.0, 1 }, Z(), Z())) },
        new() { Name = "Main and stack", Root = Cols(new[] { 3.0, 2 }, Z(), Rows(new[] { 1.0, 1 }, Z(), Z())) },
        new() { Name = "Centre stage", Root = Cols(new[] { 1.0, 3, 1 }, Rows(new[] { 1.0, 1 }, Z(), Z()), Z(), Rows(new[] { 1.0, 1 }, Z(), Z())) },
        new() { Name = "Grid 3x2", Root = Cols(new[] { 1.0, 1, 1 }, Rows(new[] { 1.0, 1 }, Z(), Z()), Rows(new[] { 1.0, 1 }, Z(), Z()), Rows(new[] { 1.0, 1 }, Z(), Z())) },
        new() { Name = "Rows", Root = Rows(new[] { 1.0, 1 }, Z(), Z()) },
    };

    /// zones as fractions of the screen (0..1), in reading order of the tree
    public static List<Rect> Zones(LayoutNode root)
    {
        var list = new List<Rect>();
        void Walk(LayoutNode n, Rect r)
        {
            if (n.IsZone) { list.Add(r); return; }
            double total = 0;
            for (int i = 0; i < n.Kids.Count; i++) total += i < n.Sizes.Count ? Math.Max(0.01, n.Sizes[i]) : 1;
            double pos = 0;
            for (int i = 0; i < n.Kids.Count; i++)
            {
                double f = (i < n.Sizes.Count ? Math.Max(0.01, n.Sizes[i]) : 1) / total;
                var sub = n.Split == "V" ? new Rect(r.X, r.Y + r.Height * pos, r.Width, r.Height * f)
                                         : new Rect(r.X + r.Width * pos, r.Y, r.Width * f, r.Height);
                Walk(n.Kids[i], sub);
                pos += f;
            }
        }
        Walk(root, new Rect(0, 0, 1, 1));
        return list;
    }

    public static SnapLayout For(Settings s, string device)
    {
        s.MonitorLayouts.TryGetValue(device, out var name);
        return s.Layouts.FirstOrDefault(l => l.Name == name)
            ?? s.Layouts.FirstOrDefault(l => l.Name == DefaultName)
            ?? s.Layouts.FirstOrDefault()
            ?? Presets()[0];
    }

    /// small picture of a layout for menus and lists
    public static FrameworkElement Preview(SnapLayout l, double w, double h, Color line)
    {
        var c = new Canvas { Width = w, Height = h };
        foreach (var z in Zones(l.Root))
        {
            var b = new Border
            {
                Width = Math.Max(1, z.Width * w - 2), Height = Math.Max(1, z.Height * h - 2), CornerRadius = Theme.R(2),
                BorderThickness = new Thickness(1), BorderBrush = Theme.Brush(line, 0.8), Background = Theme.Brush(line, 0.15),
            };
            Canvas.SetLeft(b, z.X * w + 1);
            Canvas.SetTop(b, z.Y * h + 1);
            c.Children.Add(b);
        }
        return c;
    }
}
