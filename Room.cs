using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace KittyTaskbar;

/// Where a panel belongs beside the bar, and how large it may get there. Everything is worked out in real pixels:
/// a laptop and a second screen often have different scaling, and then "200 from the left" means something else in every window.
internal static class Room
{
    [StructLayout(LayoutKind.Sequential)] public struct Box { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int size; public Box all, work; public uint flags; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr m, ref MonitorInfo i);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    public const double Gap = 6;   // between the bar and a panel, and between a panel and the edge of the screen
    static IntPtr Handle(Window w) => new WindowInteropHelper(w).Handle;

    /// pixels for one unit of the program: 1 at 100 %, 1.5 at 150 %
    public static double Scale(Visual v)
    {
        var s = PresentationSource.FromVisual(v);
        if (s == null && v is Window w && Handle(w) is var h && h != IntPtr.Zero) s = HwndSource.FromHwnd(h);   // made, but not shown yet
        return s?.CompositionTarget?.TransformToDevice.M11 ?? 1;
    }
    public static Box Of(Window w) { GetWindowRect(Handle(w), out var r); return r; }
#if KITTY_TEST
    public static Box? Played;   // another screen, for a test
#endif
    /// the free area of the screen this window stands on
    public static Box Free(Window w)
    {
#if KITTY_TEST
        if (Played is { } small) return small;
#endif
        var i = new MonitorInfo { size = Marshal.SizeOf(typeof(MonitorInfo)) };
        GetMonitorInfo(MonitorFromWindow(Handle(w), 2), ref i);
        return i.work;
    }

    /// how high a panel can be between the bar and the far edge of its screen
    public static double Beside(Window bar, bool top)
    {
        Box b = Of(bar), f = Free(bar);
        return (top ? f.bottom - b.bottom : b.top - f.top) / Scale(bar) - 2 * Gap;
    }

    /// the upper edge (pixels) of a panel of this height beside the bar
    public static double Y(Window bar, bool top, double height)
    {
        double k = Scale(bar);
        return top ? Of(bar).bottom + Gap * k : Of(bar).top - (height + Gap) * k;
    }

    /// Moves a window to a place in pixels. A visible window may need it twice: when it arrives on a screen with other
    /// scaling, Windows makes it larger or smaller and moves it once more by itself.
    public static void Put(Window w, Window bar, double x, double y)
    {
        var h = Handle(w);
        if (h == IntPtr.Zero || !w.IsVisible) { double k = Scale(h == IntPtr.Zero ? bar : w); w.Left = x / k; w.Top = y / k; return; }
        int px = (int)Math.Round(x), py = (int)Math.Round(y);
        for (int i = 0; i < 2; i++)
        {
            var r = Of(w);
            if (r.left == px && r.top == py) return;
            SetWindowPos(h, IntPtr.Zero, px, py, 0, 0, 0x0001 | 0x0004 | 0x0010);   // no size, no order, no focus
        }
    }

    /// a window in the middle of the screen: never larger than the free area, so its title bar can always be reached
    public static void Fit(Window w)
    {
        var f = Free(w);
        double k = Scale(w), wide = (f.right - f.left) / k - 2 * Gap, high = (f.bottom - f.top) / k - 2 * Gap;
        if (w.Width <= wide && w.Height <= high) return;
        w.MinWidth = Math.Min(w.MinWidth, wide); w.MinHeight = Math.Min(w.MinHeight, high);
        w.Width = Math.Min(w.Width, wide); w.Height = Math.Min(w.Height, high);
        w.Left = (f.left + (f.right - f.left - w.Width * k) / 2) / k;
        w.Top = (f.top + (f.bottom - f.top - w.Height * k) / 2) / k;
    }

    /// the same for a window that is as large as its content
    public static void Limit(Window w)
    {
        var f = Free(w);
        double k = Scale(w);
        w.MaxWidth = (f.right - f.left) / k - 2 * Gap; w.MaxHeight = (f.bottom - f.top) / k - 2 * Gap;
    }
}
