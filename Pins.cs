using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace KittyTaskbar;

/// Pinned apps: from the search, and once from the Windows taskbar she had before.
internal static class Pins
{
    /// Pin from the search: the key must match running windows of that app.
    public static Pin For(SearchResult r)
    {
        var id = r.Target.Substring("shell:AppsFolder\\".Length);
        string key;
        string? exe = null;
        if (id.Contains('!')) key = "aumid:" + id.ToLowerInvariant();           // Store app
        else
        {
            exe = ResolveKnownFolder(id);
            if (exe != null && exe.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) exe = null;
            key = exe != null ? "exe:" + exe.ToLowerInvariant() : "app:" + id.ToLowerInvariant();
        }
        var pin = new Pin { Key = key, Launch = r.Target, Name = r.Name };
        try
        {
            if (r.Icon is BitmapSource bs)
            {
                var dir = Path.Combine(Settings.Dir, "icons");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, Compat.ShortHash(key) + ".png");
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bs));
                using var fs = File.Create(file);
                enc.Save(fs);
                pin.IconFile = file;
            }
        }
        catch { }
        return pin;
    }

    static readonly Dictionary<string, Environment.SpecialFolder> KnownFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["{6D809377-6AF0-444B-8957-A3773F02200E}"] = Environment.SpecialFolder.ProgramFiles,
        ["{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}"] = Environment.SpecialFolder.ProgramFilesX86,
        ["{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}"] = Environment.SpecialFolder.System,
        ["{F38BF404-1D43-42F2-9305-67DE0B28FC23}"] = Environment.SpecialFolder.Windows,
    };
    static string? ResolveKnownFolder(string id)
    {
        foreach (var (guid, folder) in KnownFolders)
            if (id.StartsWith(guid, StringComparison.OrdinalIgnoreCase))
                return Environment.GetFolderPath(folder) + id.Substring(guid.Length);
        if (id.Contains(":\\")) return id;
        return null;
    }

    // ------------------------------------------------------------------ the pins of the Windows taskbar
    [DllImport("shell32.dll")] static extern int SHGetNameFromIDList(byte[] address, uint how, out IntPtr name);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr ctx, out IntPtr address, uint want, out uint got);
    [DllImport("shell32.dll")] static extern int ILGetSize(IntPtr address);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr ctx, int flags, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out AudioCtl.IPropertyStore store);
    const uint Shown = 0, InFolder = 0x80018001, InFiles = 0x80058000;

    static string? Named(byte[] address, uint how)
    {
        if (SHGetNameFromIDList(address, how, out var p) != 0 || p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
    }
    /// the shell address of a file or an app (shell:AppsFolder\...)
    internal static byte[]? AddressOf(string target)
    {
        if (SHParseDisplayName(target, IntPtr.Zero, out var p, 0, out _) != 0 || p == IntPtr.Zero) return null;
        try { var a = new byte[ILGetSize(p)]; Marshal.Copy(p, a, 0, a.Length); return a; } finally { Marshal.FreeCoTaskMem(p); }
    }
    /// the name Windows shows for it, in her language
    public static string? NameOf(string target) => AddressOf(target) is { } a ? Named(a, Shown) : null;

    /// Windows keeps its pins as a row of shell addresses: 0, length, address, 0, length, address, ... 255.
    static IEnumerable<byte[]> Addresses(byte[] row)
    {
        for (int i = 0; i + 5 <= row.Length && row[i] == 0;)
        {
            int n = BitConverter.ToInt32(row, i + 1);
            if (n < 4 || n > row.Length - i - 5) yield break;
            var one = new byte[n]; Array.Copy(row, i + 5, one, 0, n);
            if (Whole(one)) yield return one;
            i += 5 + n;
        }
    }
    /// every part of an address says how long it is, a 0 is the end
    static bool Whole(byte[] a)
    {
        for (int o = 0, n; o + 2 <= a.Length; o += n) if ((n = a[o] | a[o + 1] << 8) == 0) return o > 0; else if (n < 2) return false;
        return false;
    }

    /// The apps she had pinned on the Windows taskbar, in her own order, copied once so the new bar starts familiar.
    /// They are only read, never changed.
    public static List<Pin> FromWindows()
    {
        byte[]? row = null;
        try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband"); row = k?.GetValue("Favorites") as byte[]; }
        catch (Exception ex) { App.Log("pins from Windows: " + ex.Message); }
        return FromWindows(row, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"));
    }

    /// row: the list of Windows; folder: its shortcuts, for the case that the list cannot be read (their order is a guess then)
    internal static List<Pin> FromWindows(byte[]? row, string folder)
    {
        var list = new List<Pin>();
        void Take<T>(IEnumerable<T> all, Func<T, Pin?> make)
        {
            try
            {
                foreach (var one in all)
                {
                    Pin? p = null;
                    try { p = make(one); } catch (Exception ex) { App.Log("a pin from Windows: " + ex.Message); }
                    if (p != null && list.Count < 16 && list.All(x => x.Key != p.Key)) list.Add(p);
                }
            }
            catch (Exception ex) { App.Log("pins from Windows: " + ex.Message); }
        }
        if (row != null) Take(Addresses(row), FromAddress);
        if (list.Count == 0 && Directory.Exists(folder)) Take(new DirectoryInfo(folder).GetFiles("*.lnk").OrderBy(f => f.CreationTimeUtc), f => FromShortcut(f.FullName, null));
        return list;
    }

    static Pin? FromAddress(byte[] a)
    {
        var file = Named(a, InFiles) ?? "";
        if (file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return FromShortcut(file, Named(a, Shown));
        var target = "shell:AppsFolder\\" + Named(a, InFolder);
        if (AddressOf(target) == null) return null;   // the folder of all apps does not know it: no app
        return For(new SearchResult { Kind = ResultKind.App, Name = Named(a, Shown) ?? "", Target = target, Icon = SearchIndex.Picture(target) });
    }

    static Pin? FromShortcut(string lnk, string? name)
    {
        string file = Path.GetFileNameWithoutExtension(lnk), exe = "";
        try { exe = Shortcut.Read(lnk).exe; } catch { }
        if (exe.Length == 0 && file.Has("Explorer")) exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        if (exe.Length == 0 || !File.Exists(exe)) return null;
        var key = "exe:" + exe.ToLowerInvariant();
        // a web page that was made an app runs inside the browser, but its windows and its shortcut carry the same mark
        if (exe.EndsWith("_proxy.exe", StringComparison.OrdinalIgnoreCase) && Mark(lnk) is { Length: > 0 } mark) key = "app:" + mark.ToLowerInvariant();
        // a copy of our own: Windows throws its shortcut away when she unpins the app there one day
        var dir = Path.Combine(Settings.Dir, "pins");
        Directory.CreateDirectory(dir);
        var own = Path.Combine(dir, Compat.ShortHash(lnk) + ".lnk");
        File.Copy(lnk, own, true);
        return new Pin { Key = key, Launch = own, Name = string.IsNullOrWhiteSpace(name) ? file : name! };
    }

    static string? Mark(string lnk)
    {
        var iid = typeof(AudioCtl.IPropertyStore).GUID;
        if (SHGetPropertyStoreFromParsingName(lnk, IntPtr.Zero, 0, ref iid, out var store) != 0) return null;
        try { return AudioCtl.Text(store, new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5); } finally { Marshal.ReleaseComObject(store); }
    }
}