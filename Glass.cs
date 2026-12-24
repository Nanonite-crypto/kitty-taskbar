using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace KittyTaskbar;

/// Real blur for the floating bar. The bar window spans the whole screen edge, so blur on it would frost the
/// whole strip; this small window is shaped to the pill, blurred and kept directly under the bar.
/// It never takes clicks or focus. Windows 11 only (Windows 10 cannot round it).
internal sealed class GlassBehind : Window
{
    public const uint Tint = 0x60;   // the frosted layer carries this much of the panel colour itself
    readonly Window _bar;
    IntPtr _h;

    public GlassBehind(Window bar)
    {
        _bar = bar;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false;
        Topmost = true; Background = Brushes.Transparent; Focusable = false; IsHitTestVisible = false;
        Width = 1; Height = 1; Left = -32000; Top = -32000;
        Title = "Kitty Taskbar glass";
        SourceInitialized += (o, e) =>
        {
            _h = new WindowInteropHelper(this).Handle;
            SetWindowLong(_h, -20, GetWindowLong(_h, -20) | 0x80 | 0x08000000 | 0x20);   // tool window, no activate, transparent to the mouse
            Dwm.Glass(_h);
            Dwm.Set(_h, Dwm.Corners, 2);   // Windows rounds acrylic only with its own small corners, so the glass sits inset in the pill
            Dwm.Set(_h, Dwm.BorderColor, Dwm.None);
        };
    }

    /// how far (device px) the glass sits inside a pill of this corner radius so its ~8 px corners stay inside
    public static int Inset(double radius, double scale)
    {
        double r = 8 * scale;
        return radius <= r ? 1 : (int)Math.Ceiling((radius - r) * (1 - 1 / Math.Sqrt(2))) + 1;
    }

    /// Where the glass belongs under the pill, in device pixels. Measured inside the bar and from the real place of the
    /// window: while the program is busy, the last step of the fade-in may not have reached the picture yet.
    public static Int32Rect Under(Window bar, BarView v)
    {
        double k = PresentationSource.FromVisual(v)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        GetWindowRect(new WindowInteropHelper(bar).Handle, out var w);
        var p = v.Pill.TranslatePoint(new Point(0, 0), v);
        int inset = Inset(v.Pill.CornerRadius.TopLeft * k, k);
        return new Int32Rect(w.left + (int)Math.Round(p.X * k) + inset, w.top + (int)Math.Round(p.Y * k) + inset, (int)Math.Round(v.Pill.ActualWidth * k) - 2 * inset, (int)Math.Round(v.Pill.ActualHeight * k) - 2 * inset);
    }

    public bool IsAt(Int32Rect r) => _h != IntPtr.Zero && Native.IsWindowVisible(_h) && GetWindowRect(_h, out var w) && w.left == r.X && w.top == r.Y && w.right - w.left == r.Width && w.bottom - w.top == r.Height;

    public void Place(Int32Rect r, Color tint)
    {
        if (!IsLoaded) Show();
        if (_h == IntPtr.Zero) return;
        SetWindowPos(_h, new WindowInteropHelper(_bar).Handle, r.X, r.Y, r.Width, r.Height, 0x0010 | 0x0040);
        Native.SetAccent(_h, 4, (Tint << 24) | ((uint)tint.B << 16) | ((uint)tint.G << 8) | tint.R);
    }

    public void Off() { if (_h != IntPtr.Zero) Native.ShowWindow(_h, 0); }

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}

/// The few DWM window attributes the panels use. Unknown ones are simply ignored by older Windows.
internal static class Dwm
{
    public const double PanelSolid = 0.90;
    public const int DarkMode = 20, Corners = 33, BorderColor = 34, Backdrop = 38, None = unchecked((int)0xFFFFFFFE);
    [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int L, R, T, B; }
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

    public static void Set(IntPtr h, int attr, int value) { try { DwmSetWindowAttribute(h, attr, ref value, 4); } catch { } }
    public static int Ref(Color c) => c.R | (c.G << 8) | (c.B << 16);

    public static void Glass(IntPtr h)
    {
        var src = HwndSource.FromHwnd(h);
        if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
        var m = new MARGINS { L = -1, R = -1, T = -1, B = -1 };
        DwmExtendFrameIntoClientArea(h, ref m);
    }

    /// the look of a floating panel window (search, quick panel); returns how solid its colour should be
    public static double Panel(IntPtr h, Settings s)
    {
        bool glass = s.Glass && Os.PanelAcrylic && Os.Transparency;
        if (h != IntPtr.Zero)
        {
            Glass(h);
            Set(h, DarkMode, Theme.P.Dark ? 1 : 0);
            Set(h, Corners, 2);
            Set(h, Backdrop, glass ? 3 : 1);
        }
        return glass ? PanelSolid : 1;
    }

    public static void Frame(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        Set(h, DarkMode, Theme.P.Dark ? 1 : 0);
        Set(h, 35, Ref(Theme.Panel));   // caption colour (Windows 11)
        Set(h, 36, Ref(Theme.Text));    // caption text
        Set(h, BorderColor, Ref(Theme.Line));
    }
}