using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KittyTaskbar;

/// One colour set. Text and Dim are checked to be readable (4.5:1) on Panel, Card and Soft.
internal sealed record Palette(string Name, bool Dark, Color Panel, Color Card, Color Text, Color Dim, Color Line,
    Color Accent, Color OnAccent, Color Soft, Color Bloom);

/// Colours, fonts and rounding. Windows read these when they are built, so a new palette rebuilds them.
internal static class Theme
{
    static Color C(uint v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);

    public static readonly Palette[] All =
    {
        new("Blossom",      false, C(0xFFFAF6), C(0xFFFFFF), C(0x46233A), C(0x7B566B), C(0xDDA3B6), C(0xA9325F), C(0xFFFFFF), C(0xFBE6EC), C(0xD9527F)),
        new("Cherry",       false, C(0xFFFBFA), C(0xFFFFFF), C(0x2F2A44), C(0x5F5A78), C(0xE9A3A8), C(0xC4243A), C(0xFFFFFF), C(0xFDE4E4), C(0xDE3B4E)),
        new("Pink",         false, C(0xFFF3F7), C(0xFFFFFF), C(0x541B37), C(0x82435F), C(0xF0A3C0), C(0xB3245A), C(0xFFFFFF), C(0xFFDDE9), C(0xE8588E)),
        new("Soft cream",   false, C(0xFFF9EE), C(0xFFFFFF), C(0x47342A), C(0x6C5344), C(0xDCC09C), C(0x93482A), C(0xFFFFFF), C(0xF7E8D3), C(0xD9705A)),
        new("Night",        true,  C(0x2A1B2A), C(0x372437), C(0xFCEDF4), C(0xD6B2C7), C(0x8E5F80), C(0xFF9FC4), C(0x3A1428), C(0x4C2D44), C(0xFF8DB5)),
    };
    public static string[] Names => All.Select(p => p.Name).ToArray();

    public static Palette P = All[0];
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static readonly FontFamily Ui = new("Segoe UI Variable Text, Segoe UI");
    /// friendly and round, part of every Windows 10 and 11 (clock, greeting, headings)
    public static readonly FontFamily Title = new("Trebuchet MS, Segoe UI");
    public static Color Panel => P.Panel;
    public static Color Card => P.Card;
    public static Color Text => P.Text;
    public static Color Dim => P.Dim;
    public static Color Line => P.Line;
    public static Color Accent => P.Accent;
    public static Color OnAccent => P.OnAccent;
    public static Color Soft => P.Soft;
    public static Color Bloom => P.Bloom;

    public static void Apply(string name)
    {
        P = All.FirstOrDefault(p => p.Name == name) ?? All[0];
        var r = Application.Current?.Resources;   // brushes used by the templates in App.xaml
        if (r == null) return;
        r["KT.PanelBg"] = Brush(Panel);
        r["KT.PanelBorder"] = Brush(Line, 0.8);
        r["KT.Card"] = Brush(Card);
        r["KT.Text"] = Brush(Text);
        r["KT.Hover"] = Brush(Soft);
        r["KT.Sep"] = Brush(Line, 0.45);
        r["KT.Thumb"] = Brush(Line, 0.75);
        r["KT.ThumbHover"] = Brush(Bloom, 0.8);
        r["KT.ThumbDrag"] = Brush(Accent);
        r["KT.Accent"] = Brush(Accent);
        r["KT.OnAccent"] = Brush(OnAccent);
        r["KT.Off"] = Brush(Dim, 0.75);
        r["KT.Select"] = Brush(Bloom, 0.45);
        r["KT.Font"] = Ui;
    }

    public static CornerRadius R(double r) => new(r);

    public static SolidColorBrush Brush(Color c, double alpha = 1)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)Math.Max(0, Math.Min(255, alpha * 255)), c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    /// contrast ratio of two colours (WCAG), used by the checks
    public static double Contrast(Color a, Color b)
    {
        static double L(Color c)
        {
            static double F(double v) { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
            return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B);
        }
        double x = L(a), y = L(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    public static TextBlock Glyph(string glyph, double size, Color c) => new()
    {
        Text = glyph, FontFamily = Icons, FontSize = size, Foreground = Brush(c),
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    public static ContextMenu Menu() => new();

    public static MenuItem Item(string header, Action? click, bool enabled = true, UIElement? icon = null)
    {
        // the header is a text block, so an underscore in a window title is not taken for a shortcut key
        var t = new TextBlock { Text = header, Foreground = Brush(enabled ? Text : Dim) };
        var mi = new MenuItem { Header = t, IsEnabled = enabled, Icon = icon };
        if (click != null) mi.Click += (s, e) => click();
        return mi;
    }

    public static Separator Sep() => new();

    /// a button in the house style: filled for the main choice, outlined for the rest
    public static Border Button(string text, Action click, bool main = false)
    {
        var t = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brush(main ? OnAccent : Accent), VerticalAlignment = VerticalAlignment.Center };
        var b = new Border
        {
            Child = t, Padding = new Thickness(18, 8, 18, 9), Margin = new Thickness(0, 0, 8, 8), CornerRadius = R(17), BorderThickness = new Thickness(1),
            BorderBrush = Brush(main ? Accent : Line), Background = Brush(main ? Accent : Card), Cursor = System.Windows.Input.Cursors.Hand,
        };
        b.MouseEnter += (s, e) => { if (main) b.Opacity = 0.9; else b.Background = Brush(Soft); };
        b.MouseLeave += (s, e) => { b.Opacity = 1; b.Background = Brush(main ? Accent : Card); };
        b.MouseLeftButtonDown += (s, e) => e.Handled = true;   // else a window that can be dragged takes the press and the click never comes
        b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
        return b;
    }
}