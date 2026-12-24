using System.Runtime.InteropServices;

namespace KittyTaskbar;

internal static class Native
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string msg);
    [DllImport("user32.dll")] public static extern bool SendNotifyMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [DllImport("user32.dll")] public static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

    public const int SW_HIDE = 0, SW_SHOW = 5;

    // ---- foreground + keyboard hook (the Windows key opens the search)
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();

    [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)] static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool disableWake);
    [DllImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)] static extern bool GetPwrCapabilities(byte[] all);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    /// classic: the old, deep sleep. byScreen: newer laptops ("Modern Standby") refuse that call and fall asleep when their screen is switched off.
    public static (bool classic, bool byScreen) WaysToSleep() { var c = new byte[128]; return GetPwrCapabilities(c) ? (c[3] + c[4] + c[5] > 0, c[20] != 0) : (true, false); }
    public static void Sleep(IntPtr window)
    {
        if (WaysToSleep().byScreen || !SetSuspendState(false, false, false)) SendMessage(window, 0x0112, (IntPtr)0xF170, (IntPtr)2);   // the screen off
    }

    public delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string? name);
    [StructLayout(LayoutKind.Sequential)] public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public UIntPtr extra; }

    /// the window of another program that is in front of all others right now, whatever has the keys
    public static IntPtr LastOther
    {
        get
        {
            for (var h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, 2))
            {
                if (!IsWindowVisible(h) || IsIconic(h) || GetWindowTextLength(h) == 0) continue;
                long ex = GetWindowLongPtr(h, -20).ToInt64();
                if ((ex & (0x80 | 0x08000000)) != 0) continue;   // tool windows, and windows that never take the keys
                if (DwmGetWindowAttribute(h, 14, out int hidden, 4) == 0 && hidden != 0) continue;   // there, but Windows does not show it
                GetWindowThreadProcessId(h, out uint pid);
                if (pid != Compat.MyId) return h;
            }
            return IntPtr.Zero;
        }
    }
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);
    [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);

    /// SetForegroundWindow is refused to background processes; a synthetic Alt tap lifts the lock.
    public static void ForceForeground(IntPtr h)
    {
        if (GetForegroundWindow() == h) return;
#if !KITTY_TEST   // the test build never sends a key
        keybd_event(0x12, 0, 0, UIntPtr.Zero);
        keybd_event(0x12, 0, 2, UIntPtr.Zero);
#endif
        SetForegroundWindow(h);
    }
    public const uint ABM_GETSTATE = 4, ABM_SETSTATE = 10;

    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA
    {
        public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge;
        public int left, top, right, bottom; public IntPtr lParam;
    }

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr process, ref uint length, System.Text.StringBuilder id);
    /// the address of a running program from the Microsoft Store ("Family!App"); null for every other program
    public static string? StoreAddress(uint pid)
    {
        var h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try { uint n = 512; var id = new System.Text.StringBuilder(512); return GetApplicationUserModelId(h, ref n, id) == 0 && id.Length > 0 ? id.ToString() : null; }
        finally { CloseHandle(h); }
    }

    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref WorkRect r, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct WorkRect { public int left, top, right, bottom; }

    /// Explorer's own taskbar. While our bar runs it has a stand-in of the same kind (for the little icons), which does not count.
    public static IntPtr MainTaskbar()
    {
        for (var h = IntPtr.Zero; (h = FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero;)
        {
            GetWindowThreadProcessId(h, out uint pid);
            if (pid != Compat.MyId) return h;
        }
        return IntPtr.Zero;
    }
    public static uint TaskbarOwner() { var h = MainTaskbar(); if (h == IntPtr.Zero) return 0; GetWindowThreadProcessId(h, out uint pid); return pid; }

    public static IEnumerable<IntPtr> TaskbarWindows()
    {
        var main = MainTaskbar();
        if (main != IntPtr.Zero) yield return main;
        for (var h = IntPtr.Zero; (h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero;) yield return h;
    }

    public static int GetTaskbarState()
    {
        var d = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = MainTaskbar() };
        return (int)SHAppBarMessage(ABM_GETSTATE, ref d);
    }

    public static void SetTaskbarState(int state)
    {
        var d = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = MainTaskbar(), lParam = (IntPtr)state };
        SHAppBarMessage(ABM_SETSTATE, ref d);
    }

    /// the free area of the screen this rectangle lies on (SPI_SETWORKAREA), for this session only
    public static void SetWorkArea(int l, int t, int r, int b) { var w = new WorkRect { left = l, top = t, right = r, bottom = b }; SystemParametersInfo(0x002F, 0, ref w, 0x02); }

    // ---- blur / acrylic behind a window (undocumented, used by TaskbarX / TranslucentTB)
    [DllImport("user32.dll")] private static extern int SetWindowCompositionAttribute(IntPtr h, ref WindowCompositionAttribData data);
    [StructLayout(LayoutKind.Sequential)] private struct WindowCompositionAttribData { public int Attribute; public IntPtr Data; public int SizeOfData; }
    [StructLayout(LayoutKind.Sequential)] private struct AccentPolicy { public int AccentState; public int AccentFlags; public uint GradientColor; public int AnimationId; }

    /// effect: 0 none, 3 blur, 4 acrylic. tint is ABGR (acrylic needs some alpha).
    public static void SetAccent(IntPtr hwnd, int effect, uint tintAbgr)
    {
        var accent = new AccentPolicy { AccentState = effect, AccentFlags = effect == 4 ? 2 : 0, GradientColor = tintAbgr };
        int size = Marshal.SizeOf(accent);
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttribData { Attribute = 19, Data = ptr, SizeOfData = size };
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }
}
