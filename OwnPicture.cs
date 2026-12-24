using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KittyTaskbar;

/// "My picture": a picture of her own in place of the kitten (start button, search header) and one as a soft
/// background of the search panel. A copy lies in her settings folder: the original may be moved or deleted,
/// updates leave it alone, and it never leaves the computer.
internal static class OwnPicture
{
    public const string Filter = "Pictures|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff;*.heic";
    static string At(string file) => Path.Combine(Settings.Dir, file);

    /// copies a picture into the settings folder and returns the file name; square = the middle square, see-through parts are kept
    public static string Take(string source, string kind, bool square, int size)
    {
        using var fs = File.OpenRead(source);
        var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        BitmapSource b = dec.Frames.OrderByDescending(f => f.PixelWidth).First();   // an icon file holds several sizes
        b = Upright(b);
        if (square)
        {
            int n = Math.Min(b.PixelWidth, b.PixelHeight);
            b = new CroppedBitmap(b, new Int32Rect((b.PixelWidth - n) / 2, (b.PixelHeight - n) / 2, n, n));
        }
        // small steps down keep it smooth: WPF's own scaling skips pixels when it shrinks a lot at once
        while (Math.Max(b.PixelWidth, b.PixelHeight) > size * 2) b = Scale(b, 0.5);
        double k = (double)size / Math.Max(b.PixelWidth, b.PixelHeight);
        if (k < 1) b = Scale(b, k);
        b = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        Directory.CreateDirectory(Settings.Dir);
        var name = $"{kind}-{Guid.NewGuid().ToString("N")[..8]}.png";
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(b));
        using (var to = File.Create(At(name))) enc.Save(to);
        return name;
    }

    static BitmapSource Scale(BitmapSource b, double k)
    {
        var v = new DrawingVisual();
        int w = Math.Max(1, (int)Math.Round(b.PixelWidth * k)), h = Math.Max(1, (int)Math.Round(b.PixelHeight * k));
        RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var dc = v.RenderOpen()) dc.DrawImage(b, new Rect(0, 0, w, h));
        var r = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        r.Render(v);
        return r;
    }

    /// photos from a phone say in their notes which way is up
    static BitmapSource Upright(BitmapSource b)
    {
        int o = 1;
        try { if (b.Metadata is BitmapMetadata m && m.ContainsQuery("System.Photo.Orientation")) o = Convert.ToInt32(m.GetQuery("System.Photo.Orientation")); } catch { }
        int turn = o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        return turn == 0 ? b : new TransformedBitmap(b, new RotateTransform(turn));
    }

    public static ImageSource? Load(string file)
    {
        // only a plain name inside the settings folder counts, whatever a hand-edited settings file says
        if (file.Length == 0 || Path.GetFileName(file) != file || !File.Exists(At(file))) return null;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache; bi.UriSource = new Uri(At(file)); bi.EndInit(); bi.Freeze();
            return bi;
        }
        catch (Exception ex) { App.Log("own picture: " + ex.Message); return null; }
    }

    public static void Drop(string file)
    {
        if (file.Length == 0 || Path.GetFileName(file) != file) return;
        try { File.Delete(At(file)); } catch { }
    }

    /// her picture when she chose one, the kitten otherwise
    public static FrameworkElement Face(Settings s, double size)
    {
        if (Load(s.Face) is not { } pic) return new Kitten(size).Alive(s);
        var im = new Image { Source = pic, Width = size, Height = size, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
        return im;
    }

    /// how strong a background picture may be so that even the quiet text on it stays readable (4.5:1), whatever the picture shows
    public static double Strength(Palette p)
    {
        for (double a = 0.40; a > 0.04; a -= 0.01)
        {
            Color Over(Color pic) => Color.FromRgb((byte)(p.Panel.R + (pic.R - p.Panel.R) * a), (byte)(p.Panel.G + (pic.G - p.Panel.G) * a), (byte)(p.Panel.B + (pic.B - p.Panel.B) * a));
            if (Theme.Contrast(p.Dim, Over(Colors.Black)) >= 4.6 && Theme.Contrast(p.Dim, Over(Colors.White)) >= 4.6) return a;
        }
        return 0.04;
    }
}
