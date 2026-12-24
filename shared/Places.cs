using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace KittyTaskbar;

/// Everything there is outside of the program folder, for this user only and without admin rights. The program and the
/// setup use the same list, so nothing is forgotten when it is all taken off again.
/// Scratch is a folder of the tests: registry, start menu and desktop are then small files in there. null = the real ones.
internal static partial class Places
{
    public const string Name = "KittyTaskbar", Shown = "Kitty Taskbar";
    const string Current = @"Software\Microsoft\Windows\CurrentVersion\";
    public const string RunKey = Current + "Run", OnceKey = Current + "RunOnce", OnceName = Name + "Update",
        AppKey = Current + @"Uninstall\" + Name, SwitchKey = Current + @"Explorer\StartupApproved\Run";

    /// what a running bar is known by inside of Windows; a bar of a test folder has a name of its own
    public static string Named(string what) => Name + "." + what + (Scratch != null ? "." + Compat.ShortHash(Scratch.ToLowerInvariant(), 12) : "");

    static string In(string scratch, Environment.SpecialFolder real) => Scratch != null ? Path.Combine(Scratch, scratch) : Environment.GetFolderPath(real);
    /// where the setup puts the program
    public static string Standard => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);
    public static string Menu => Path.Combine(In("menu", Environment.SpecialFolder.Programs), Shown);
    public static string MenuIcon => Path.Combine(Menu, Shown + ".lnk");
    public static string RestoreIcon => Path.Combine(Menu, "Bring the Windows taskbar back.lnk");
    public static string DeskIcon => Path.Combine(In("desktop", Environment.SpecialFolder.DesktopDirectory), Shown + ".lnk");

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int RegLoadAppKey(string file, out IntPtr key, int access, int options, int zero);
    /// her part of the registry, or the registry file of a test folder
    public static RegistryKey User(string? scratch = null)
    {
        scratch ??= Scratch;
        if (scratch == null) return Registry.CurrentUser;
        Directory.CreateDirectory(scratch);
        for (int i = 0; ; i++)
        {
            int e = RegLoadAppKey(Path.Combine(scratch, "registry"), out var h, 0xF003F, 0, 0);
            if (e == 0) return RegistryKey.FromHandle(new SafeRegistryHandle(h, true));
            if (i == 60) throw new IOException("registry file of the test folder: error " + e);
            Thread.Sleep(50);
        }
    }
    public static object? Value(string key, string name, string? scratch = null) { using var u = User(scratch); using var k = u.OpenSubKey(key); return k?.GetValue(name); }
    public static void Put(string key, string name, object? value)
    {
        using var u = User();
        using var k = u.CreateSubKey(key);
        if (value != null) k.SetValue(name, value); else k.DeleteValue(name, false);
    }

    /// Windows has a switch of its own for start with Windows (Settings, Apps, Startup): an odd first byte means off
    public static bool OffInWindows => Value(SwitchKey, Name) is byte[] { Length: > 0 } b && (b[0] & 1) == 1;
    public static bool StartsWithWindows => Value(RunKey, Name) is string { Length: > 0 } && !OffInWindows;

    /// takes off all of it except the program folder and the settings
    public static void Clear()
    {
        Exception? bad = null;
        void Do(Action a) { try { a(); } catch (Exception ex) { bad = ex; } }
        Do(() => Put(RunKey, Name, null));
        Do(() => Put(SwitchKey, Name, null));
        Do(() => Put(OnceKey, OnceName, null));
        Do(() => { using var u = User(); u.DeleteSubKeyTree(AppKey, false); });
        Do(() => { if (Directory.Exists(Menu)) Directory.Delete(Menu, true); });
        Do(() => File.Delete(DeskIcon));
        if (bad != null) throw bad;
    }
}
