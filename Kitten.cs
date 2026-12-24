using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace KittyTaskbar;

/// Mirabelle, the kitten of this taskbar: an apricot tabby with a cream chin, a small smile and a plum
/// blossom at her ear. An original character, drawn here as vectors on a 128 x 128 grid. Small sizes
/// leave out the finest lines so she stays clear on the bar.
internal sealed class Kitten : Viewbox
{
    static readonly Color Fur = Color.FromRgb(0xFF, 0xC6, 0x8C), FurDark = Color.FromRgb(0xE5, 0x92, 0x4F), Cream = Color.FromRgb(0xFF, 0xF4, 0xE4),
        Ink = Color.FromRgb(0x4A, 0x26, 0x3A), Rim = Color.FromRgb(0x9B, 0x57, 0x3C), Rose = Color.FromRgb(0xF0, 0x8A, 0x86), Nose = Color.FromRgb(0xC8, 0x55, 0x72);

    readonly ScaleTransform _blink = new(1, 1, 64, 80);
    readonly RotateTransform _sway = new(0, 99, 32);
    readonly DispatcherTimer _timer = new();
    static readonly Random Rnd = new();
    Settings? _s;

    static Geometry G(string d) { var g = Geometry.Parse(d); g.Freeze(); return g; }
    const string EarL = "M17,66 C9,42 9,21 15,13 C19,8 27,10 34,15 C43,21 51,28 57,35 Z", InnerL = "M23,48 C18,36 18,28 21,23 C27,23 38,31 45,38 Z";
    const string Head = "M64,27 C96,27 121,49 121,79 C121,106 97,120 64,120 C31,120 7,106 7,79 C7,49 32,27 64,27 Z";
    const string Bib = "M64,74 C70,83 95,86 95,102 C94,114 80,120 64,120 C48,120 34,114 33,102 C33,86 58,83 64,74 Z";

    public Kitten(double size, bool sleepy = false)
    {
        Width = size; Height = size;
        HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Center;
        bool fine = size >= 40, tiny = size < 22;
        double rim = tiny ? 4.6 : size >= 90 ? 2.1 : fine ? 2.6 : 3.4;
        var c = new Canvas { Width = 128, Height = 128 };
        Path Add(string d, Brush? fill, Brush? stroke = null, double w = 0, Transform? t = null)
        {
            var p = new Path { Data = G(d), Fill = fill, Stroke = stroke, StrokeThickness = w, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            if (t != null) p.RenderTransform = t;
            c.Children.Add(p);
            return p;
        }
        Brush B(Color x, double a = 1) => Theme.Brush(x, a);
        var flip = new ScaleTransform(-1, 1, 64, 0);
        var fur = new LinearGradientBrush(Color.FromRgb(0xFF, 0xD0, 0x9C), Fur, 90);

        Add(EarL, fur, B(Rim), rim); Add(EarL, fur, B(Rim), rim, flip);
        Add(InnerL, B(Rose, 0.75)); Add(InnerL, B(Rose, 0.75), null, 0, flip);
        Add(Head, fur, B(Rim), rim);
        Add(Bib, B(Cream));
        // tabby marks
        double sw = tiny ? 7 : 5.5;
        Add("M64,35 V47", null, B(FurDark), sw); Add("M51,37 L53.5,45", null, B(FurDark), sw); Add("M77,37 L74.5,45", null, B(FurDark), sw);
        if (fine)
        {
            Add("M12.5,74 L20,75.5 M13,85 L19,85", null, B(FurDark), 4); Add("M12.5,74 L20,75.5 M13,85 L19,85", null, B(FurDark), 4, flip);
            Add("M22,98 L2,95 M23,104 L5,107", null, B(Rim, 0.5), 1.6); Add("M22,98 L2,95 M23,104 L5,107", null, B(Rim, 0.5), 1.6, flip);
        }
        if (!tiny) { Add("M17,95 a9,5.6 0 1 0 18,0 a9,5.6 0 1 0 -18,0", B(Rose, 0.5)); Add("M17,95 a9,5.6 0 1 0 18,0 a9,5.6 0 1 0 -18,0", B(Rose, 0.5), null, 0, flip); }

        // eyes
        var eyes = new Canvas { RenderTransform = _blink };
        if (sleepy)
            foreach (var x in new[] { 40.0, 88 })
                eyes.Children.Add(new Path { Data = G(FormattableString.Invariant($"M{x - 10},79 Q{x},88.5 {x + 10},79")), Stroke = B(Ink), StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        else
            foreach (var x in new[] { 40.0, 88 })
            {
                double rx = tiny ? 9.6 : 9, ry = tiny ? 11.6 : 11.2;
                eyes.Children.Add(new Path { Data = new EllipseGeometry(new Point(x, 80), rx, ry), Fill = B(Ink) });
                eyes.Children.Add(new Path { Data = new EllipseGeometry(new Point(x + 2.9, 75.6), tiny ? 3.8 : 3.5, tiny ? 3.8 : 3.5), Fill = Brushes.White });
                if (fine) eyes.Children.Add(new Path { Data = new EllipseGeometry(new Point(x - 3, 85.4), 1.8, 1.8), Fill = B(Colors.White, 0.8) });
            }
        c.Children.Add(eyes);
        Add("M58.8,92.5 Q64,89.8 69.2,92.5 Q68,97.4 64,98.6 Q60,97.4 58.8,92.5 Z", B(Nose));
        Add("M64,98.6 V101 M64,101 C62.4,106.4 55.4,106.6 53.4,102 M64,101 C65.6,106.4 72.6,106.6 74.6,102", null, B(Ink), tiny ? 4.2 : 2.7);

        // plum blossom at her ear
        var bloom = new Canvas { RenderTransform = _sway };
        bloom.Children.Add(new Path { Data = G("M110,40 C119,36 125,41 127,48 C118,51 111,47 110,40 Z"), Fill = B(Color.FromRgb(0x7F, 0xA8, 0x72)) });
        var flower = Flower(tiny ? 44 : size >= 90 ? 36 : 39, Color.FromRgb(0xDB, 0x55, 0x82), fine);
        Canvas.SetLeft(flower, 99 - flower.Width / 2); Canvas.SetTop(flower, 32 - flower.Height / 2);
        bloom.Children.Add(flower);
        c.Children.Add(bloom);
        Child = c;

        _timer.Tick += (o, e) => { Blink(); Next(); };
        IsVisibleChanged += (o, e) => Next();
        Unloaded += (o, e) => _timer.Stop();
    }

    /// lets her blink now and then: one short timer tick every 15 to 45 seconds, nothing runs in between
    public Kitten Alive(Settings s) { _s = s; Loaded += (o, e) => Next(); return this; }

    void Next()
    {
        _timer.Stop();
        if (_s == null || !IsVisible || !Os.Motion(_s)) return;
        _timer.Interval = TimeSpan.FromSeconds(15 + Rnd.NextDouble() * 30);
        _timer.Start();
    }

    void Blink()
    {
        if (_s == null || !Os.Motion(_s)) return;
        var a = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        a.KeyFrames.Add(new EasingDoubleKeyFrame(1, TimeSpan.Zero));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0.08, TimeSpan.FromMilliseconds(90)));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0.08, TimeSpan.FromMilliseconds(130)));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(1, TimeSpan.FromMilliseconds(260)));
        _blink.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// the blossom sways (mouse over)
    public void Sway()
    {
        if (_s == null || !Os.Motion(_s)) return;
        var a = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        double[] deg = { 0, 16, -12, 8, -4, 0 };
        for (int i = 0; i < deg.Length; i++)
            a.KeyFrames.Add(new EasingDoubleKeyFrame(deg[i], TimeSpan.FromMilliseconds(i * 120), new SineEase { EasingMode = EasingMode.EaseInOut }));
        _sway.BeginAnimation(RotateTransform.AngleProperty, a);
    }

    // ------------------------------------------------------------------ small parts used all over the look
    static readonly Geometry PetalG = G("M0,0 C-7,-3 -9.5,-13 -4.2,-17 C-2,-18.4 -0.8,-17.2 0,-15.8 C0.8,-17.2 2,-18.4 4.2,-17 C9.5,-13 7,-3 0,0 Z");
    static readonly Geometry HeartG = G("M8,14.2 C2.2,10 0.6,7.2 0.6,4.6 C0.6,2.2 2.4,0.8 4.4,0.8 C6,0.8 7.3,1.7 8,3 C8.7,1.7 10,0.8 11.6,0.8 C13.6,0.8 15.4,2.2 15.4,4.6 C15.4,7.2 13.8,10 8,14.2 Z");

    /// five notched petals and a yellow centre
    public static Canvas Flower(double size, Color petal, bool fine = false)
    {
        double k = size / 38;
        var c = new Canvas { Width = size, Height = size, IsHitTestVisible = false };
        for (int i = 0; i < 5; i++)
            c.Children.Add(new Path
            {
                Data = PetalG, Fill = Theme.Brush(petal), Stroke = fine ? Theme.Brush(Colors.White, 0.55) : null, StrokeThickness = 1,
                RenderTransform = new TransformGroup { Children = { new RotateTransform(i * 72), new ScaleTransform(k, k), new TranslateTransform(size / 2, size / 2 + 0.6 * k) } },
            });
        double r = 4.6 * k;
        var dot = new Ellipse { Width = 2 * r, Height = 2 * r, Fill = Theme.Brush(Color.FromRgb(0xFF, 0xDC, 0x78)) };
        Canvas.SetLeft(dot, size / 2 - r); Canvas.SetTop(dot, size / 2 + 0.6 * k - r);
        c.Children.Add(dot);
        return c;
    }

    public static Path Heart(double size, Color c) => new()
    {
        Data = HeartG, Width = size, Height = size * 0.92, Stretch = Stretch.Uniform, Fill = Theme.Brush(c), IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    /// woven gingham, the quiet pattern of the whole look
    public static Brush Gingham(Color c, double alpha, double cell = 11)
    {
        var g = new DrawingGroup();
        var b = Theme.Brush(c, alpha);
        g.Children.Add(new GeometryDrawing(b, null, new RectangleGeometry(new Rect(0, 0, cell, cell * 2))));
        g.Children.Add(new GeometryDrawing(b, null, new RectangleGeometry(new Rect(0, 0, cell * 2, cell))));
        var r = new Rect(0, 0, cell * 2, cell * 2);
        var t = new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = r, ViewportUnits = BrushMappingMode.Absolute, Viewbox = r, ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        t.Freeze();
        return t;
    }

    /// a whisper of blossoms for large quiet areas
    public static Brush Pattern(Color c, double alpha)
    {
        var g = new DrawingGroup();
        var b = Theme.Brush(c, alpha);
        void One(double x, double y, double k, double turn)
        {
            for (int i = 0; i < 5; i++)
                g.Children.Add(new GeometryDrawing(b, null, new GeometryGroup { Children = { PetalG }, FillRule = FillRule.Nonzero, Transform = new TransformGroup { Children = { new RotateTransform(i * 72 + turn), new ScaleTransform(k, k), new TranslateTransform(x, y) } } }));
        }
        One(16, 16, 0.42, 0); One(52, 44, 0.3, 30);
        var t = new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 72, 60), ViewportUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, 72, 60), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        t.Freeze();
        return t;
    }
}