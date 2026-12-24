using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Media;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using ManagedShell.ShellFolders;

namespace KittyTaskbar;

public enum ResultKind { App, Setting, File, Calc, Web, Command }

public class SearchResult
{
    public ResultKind Kind;
    public string Name = "";
    public string Sub = "";
    public string Target = "";        // what gets launched (shell:AppsFolder\..., ms-settings:..., path, url)
    public ImageSource? Icon;
    public string? Glyph;             // Segoe Fluent glyph when there is no icon
    public double Score;
    public Action? Run;               // custom action (calculator copy, commands)
}

/// Everything the search can find: all apps (same list as Start's "All apps"),
/// Settings pages, files from the Windows Search index, a calculator and the web.
internal static class SearchIndex
{
    public static List<SearchResult> Apps = new();
    static DateTime _loaded = DateTime.MinValue;

    static int _refreshing;

    /// First load. Must run on the UI (STA) thread.
    public static void LoadApps(bool force = false)
    {
        if (!force && Apps.Count > 0 && DateTime.Now - _loaded < TimeSpan.FromMinutes(10)) return;
        var list = Enumerate(true);
        if (list.Count > 0)
        {
            Apps = list;
            _loaded = DateTime.Now;
            var todo = Apps.Where(a => a.Icon == null).ToList();
            var th = new Thread(() => LoadIcons(todo)) { IsBackground = true, Name = "app icons" };
            th.SetApartmentState(ApartmentState.STA);
            th.Start();
        }
    }

    /// Later refreshes run on a background STA thread so opening search never freezes the bar
    /// (a frozen UI thread used to make Windows drop the Win key hook and open its own Start).
    public static void RefreshAppsInBackground()
    {
        if (Apps.Count > 0 && DateTime.Now - _loaded < TimeSpan.FromMinutes(10)) return;
        if (Interlocked.Exchange(ref _refreshing, 1) == 1) return;
        var old = new Dictionary<string, ImageSource?>();
        foreach (var a in Apps) if (a.Icon != null && a.Icon.IsFrozen) old.TryAdd(a.Target, a.Icon);
        var th = new Thread(() =>
        {
            try
            {
                var list = Enumerate(false);
                foreach (var a in list) if (old.TryGetValue(a.Target, out var ic)) a.Icon = ic;
                var cur = Apps;
                bool same = list.Count == cur.Count && list.Zip(cur, (x, y) => x.Target == y.Target && x.Name == y.Name).All(ok => ok);
                if (same) _loaded = DateTime.Now;   // keep the same list object: the search keeps its built rows
                else if (list.Count > 0)
                {
                    Apps = list;
                    _loaded = DateTime.Now;
                    var todo = list.Where(a => a.Icon == null).ToList();
                    if (todo.Count > 0) LoadIcons(todo);
                }
            }
            catch (Exception ex) { App.Log("app refresh failed: " + ex.Message); }
            finally { Interlocked.Exchange(ref _refreshing, 0); }
        }) { IsBackground = true, Name = "app list" };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
    }

    static List<SearchResult> Enumerate(bool withIcons)
    {
        var list = new List<SearchResult>();
        try
        {
            using var folder = new ShellFolder("shell:AppsFolder", IntPtr.Zero, false);
            foreach (var f in folder.Files.ToList())
            {
                var name = f.DisplayName;
                var id = f.Path;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;
                if (Regex.IsMatch(name, @"^(uninstall|avinstaller|readme|help|documentation|release notes)\b", RegexOptions.IgnoreCase)) continue;
                ImageSource? icon = null;
                if (withIcons) try { icon = f.LargeIcon; } catch { }
                list.Add(new SearchResult { Kind = ResultKind.App, Name = name, Sub = "App", Target = "shell:AppsFolder\\" + id, Icon = icon });
            }
        }
        catch (Exception ex) { App.Log("app list failed: " + ex.Message); }
        return list.GroupBy(a => a.Name + "|" + a.Target).Select(g => g.First()).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid,
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Interface)] out ManagedShell.ShellFolders.Interfaces.IShellItemImageFactory factory);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDpiForSystem();

    /// The picture of an app the way Windows shows it, Store apps too; larger on a screen with larger scaling, so it stays sharp.
    public static ImageSource? Picture(string target)
    {
        try
        {
            var iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
            SHCreateItemFromParsingName(target, IntPtr.Zero, ref iid, out var factory);
            int px = (int)Math.Ceiling(32 * Math.Max(1, GetDpiForSystem() / 96.0));
            int no = factory.GetImage(new ManagedShell.ShellFolders.Interfaces.SIZE(px, px), ManagedShell.ShellFolders.Enums.SIIGBF.ICONONLY, out IntPtr hbm);
            System.Runtime.InteropServices.Marshal.ReleaseComObject(factory);
            if (no != 0 || hbm == IntPtr.Zero) return null;
            var img = IconImageConverter.GetImageFromHBitmap(hbm, false);
            DeleteObject(hbm);
            if (img is { CanFreeze: true }) img.Freeze();
            return img is { IsFrozen: true } ? img : null;
        }
        catch { return null; }
    }

    static void LoadIcons(List<SearchResult> apps)   // off the UI thread
    {
        foreach (var a in apps) if (Picture(a.Target) is { } img) a.Icon = img;
        App.Log($"app icons loaded for {apps.Count(a => a.Icon != null)} of {apps.Count}");
    }

    static readonly (string name, string uri, string keys, string glyph)[] SettingsPages =
    {
        ("Display", "ms-settings:display", "screen monitor resolution brightness scale night light hdr", "\uE7F4"),
        ("Sound", "ms-settings:sound", "audio volume speakers microphone output input", "\uE767"),
        ("Bluetooth & devices", "ms-settings:bluetooth", "bluetooth headphones mouse keyboard devices pair", "\uE702"),
        ("Wi-Fi", "ms-settings:network-wifi", "wifi wireless internet network", "\uE701"),
        ("Network & internet", "ms-settings:network", "ethernet internet vpn proxy network", "\uE968"),
        ("Personalization", "ms-settings:personalization", "wallpaper background theme colors lock screen", "\uE771"),
        ("Background", "ms-settings:personalization-background", "wallpaper desktop picture", "\uE771"),
        ("Colors", "ms-settings:colors", "dark mode light mode accent color theme", "\uE790"),
        ("Apps", "ms-settings:appsfeatures", "uninstall installed programs apps features", "\uE71D"),
        ("Default apps", "ms-settings:defaultapps", "default browser open with", "\uE71D"),
        ("Startup apps", "ms-settings:startupapps", "startup autostart boot", "\uE7B5"),
        ("Windows Update", "ms-settings:windowsupdate", "update upgrade patch", "\uE895"),
        ("Storage", "ms-settings:storagesense", "disk space drive storage cleanup", "\uEDA2"),
        ("Power & battery", "ms-settings:powersleep", "power sleep battery screen timeout", "\uE7E8"),
        ("Mouse", "ms-settings:mousetouchpad", "mouse pointer cursor speed scroll", "\uE962"),
        ("Keyboard & typing", "ms-settings:typing", "keyboard typing language input", "\uE765"),
        ("Language & region", "ms-settings:regionlanguage", "language region keyboard layout ime japanese", "\uF2B7"),
        ("Date & time", "ms-settings:dateandtime", "clock time zone date", "\uE823"),
        ("Accounts", "ms-settings:yourinfo", "account user profile sign in password", "\uE77B"),
        ("Privacy & security", "ms-settings:privacy", "privacy permissions camera microphone location", "\uE72E"),
        ("Gaming", "ms-settings:gaming-gamebar", "game bar xbox capture game mode", "\uE7FC"),
        ("Notifications", "ms-settings:notifications", "notifications do not disturb focus", "\uEA8F"),
        ("Multiple displays", "ms-settings:display", "second monitor multiple displays arrange", "\uE7F4"),
        ("Graphics", "ms-settings:display-advancedgraphics", "gpu graphics performance nvidia", "\uF211"),
        ("Clipboard", "ms-settings:clipboard", "clipboard history paste", "\uF0E3"),
        ("System info", "ms-settings:about", "about pc specs system info name", "\uE7F8"),
        ("Control Panel", "control", "control panel classic", "\uE713"),
        ("Task Manager", "taskmgr", "task manager processes performance kill", "\uE9D9"),
        ("Device Manager", "devmgmt.msc", "device manager drivers hardware", "\uE772"),
        ("Settings", "ms-settings:", "settings preferences options", "\uE713"),
    };

    internal static double Score(string name, string q, string? keys = null)
    {
        var n = name.ToLowerInvariant();
        if (n == q) return 100;
        if (n.StartsWith(q)) return 85 - Math.Min(10, n.Length - q.Length) * 0.5;
        var words = Regex.Split(n, @"[\s\-_.()&]+").Where(w => w.Length > 0).ToArray();
        if (words.Any(w => w.StartsWith(q))) return 70;
        var initials = string.Concat(words.Select(w => w[0]));
        if (q.Length >= 2 && initials.StartsWith(q)) return 62;
        if (n.Contains(q)) return 50;
        if (keys != null && keys.Split(' ').Any(k => k.StartsWith(q))) return 45;
        // loose: every letter in order
        int i = 0;
        foreach (var c in n) if (i < q.Length && c == q[i]) i++;
        if (i == q.Length && q.Length >= 5) return 20;
        return 0;
    }

    public static List<SearchResult> Query(string text, Dictionary<string, int> counts)
    {
        var q = text.Trim().ToLowerInvariant();
        var results = new List<SearchResult>();
        if (q.Length == 0) return results;

        var calc = Calculate(text);
        if (calc != null) results.Add(calc);
        var t0 = text.Trim();
        bool local = Regex.IsMatch(t0, @"^(https?://)?(localhost|\d{1,3}(\.\d{1,3}){3})(:\d+)?([/?#]\S*)?$", RegexOptions.IgnoreCase);
        if (!t0.Contains(' ') && (local || Regex.IsMatch(t0, @"^(https?://)?([\w-]+\.)+[a-z]{2,}(:\d+)?([/?#]\S*)?$", RegexOptions.IgnoreCase)))
        {
            var url = t0.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? t0 : (local ? "http://" : "https://") + t0;
            results.Add(new SearchResult { Kind = ResultKind.Web, Name = "Open " + url, Sub = "Website", Target = url, Glyph = "\uE71B", Score = 900 });
        }

        foreach (var a in Apps)
        {
            var s = Score(a.Name, q);
            if (s <= 0) continue;
            counts.TryGetValue(a.Target, out int c);
            results.Add(Clone(a, s + Math.Min(c, 25)));
        }
        foreach (var (name, uri, keys, glyph) in SettingsPages)
        {
            var s = Score(name, q, keys);
            if (s <= 0) continue;
            counts.TryGetValue(uri, out int c);
            results.Add(new SearchResult { Kind = ResultKind.Setting, Name = name, Sub = "Settings", Target = uri, Glyph = glyph, Score = s - 4 + Math.Min(c, 25) });
        }
        var ordered = results.OrderByDescending(r => r.Score).ThenBy(r => r.Name.Length).ToList();
        var apps = ordered.Where(r => r.Kind == ResultKind.App).Take(8);
        var sets = ordered.Where(r => r.Kind == ResultKind.Setting).Take(4);
        var outList = ordered.Where(r => r.Kind == ResultKind.Calc || (r.Kind == ResultKind.Web && r.Score > 0)).Concat(apps).Concat(sets).OrderByDescending(r => r.Score).ToList();
        outList.Add(new SearchResult
        {
            Kind = ResultKind.Web, Name = $"Search the web for \"{text.Trim()}\"", Sub = "Web", Glyph = "\uE774",
            Target = "https://www.google.com/search?q=" + Uri.EscapeDataString(text.Trim()), Score = -1,
        });
        return outList;
    }

    static SearchResult Clone(SearchResult a, double score) => new() { Kind = a.Kind, Name = a.Name, Sub = a.Sub, Target = a.Target, Icon = a.Icon, Glyph = a.Glyph, Score = score };

    internal static SearchResult? Calculate(string text)
    {
        string dot = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, group = dot == "," ? "." : ",";
        var t = Regex.Replace(text.Trim(), @"(?<=\d)" + Regex.Escape(group) + @"(?=\d{3}(?!\d))", "");
        t = t.Replace(',', '.').Replace('x', '*').Replace('×', '*').Replace('÷', '/');
        if (!Regex.IsMatch(t, @"^[\d\s.+\-*/()%^]+$") || !Regex.IsMatch(t, @"\d\s*[+\-*/%^]\s*[\d(]")) return null;
        try
        {
            t = Regex.Replace(t, @"(\d+(?:\.\d+)?)\s*\^\s*(\d+(?:\.\d+)?)", m => Math.Pow(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture));
            var v = Convert.ToDouble(new DataTable { Locale = CultureInfo.InvariantCulture }.Compute(t, null), CultureInfo.InvariantCulture);
            if (double.IsNaN(v) || double.IsInfinity(v)) return null;
            var s = Math.Round(v, 10).ToString("0.##########", CultureInfo.CurrentCulture);
            return new SearchResult
            {
                Kind = ResultKind.Calc, Name = "= " + s, Sub = "Press Enter to copy the result", Glyph = "\uE8EF", Target = s, Score = 1000,
                Run = () => { try { System.Windows.Clipboard.SetText(s); } catch { } },
            };
        }
        catch { return null; }
    }

    /// Files and folders from the Windows Search index (runs off the UI thread).
    public static List<(string name, string path, bool folder)> FindFiles(string text, int max, CancellationToken ct)
    {
        var res = new List<(string, string, bool)>();
        var q = text.Trim();
        if (q.Length < 2) return res;
        var esc = q.Replace("'", "''").Replace("%", "[%]").Replace("_", "[_]");
        string sql = $"SELECT TOP {max} System.ItemNameDisplay, System.ItemPathDisplay, System.ItemType FROM SystemIndex " +
                     $"WHERE System.ItemNameDisplay LIKE '%{esc}%' AND System.ItemPathDisplay NOT LIKE '%\\AppData\\%' " +
                     "AND System.ItemPathDisplay NOT LIKE '%\\node_modules\\%' AND System.ItemPathDisplay NOT LIKE '%\\.git\\%' " +
                     "ORDER BY System.DateModified DESC";
        dynamic? conn = null;
        try
        {
            var t = Type.GetTypeFromProgID("ADODB.Connection");
            if (t == null) return res;
            conn = Activator.CreateInstance(t)!;
            conn.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            dynamic rs = conn.Execute(sql);
            while (!(bool)rs.EOF && !ct.IsCancellationRequested)
            {
                string name = Convert.ToString(rs.Fields.Item(0).Value) ?? "";
                string path = Convert.ToString(rs.Fields.Item(1).Value) ?? "";
                string type = Convert.ToString(rs.Fields.Item(2).Value) ?? "";
                if (path.Length > 0) res.Add((name, path, type == "Directory"));
                rs.MoveNext();
            }
            rs.Close();
        }
        catch (Exception ex) { App.Log("file search: " + ex.Message); }
        finally { try { conn?.Close(); } catch { } }
        return res;
    }

    public static ImageSource? FileIcon(string path)
    {
        try { return IconImageConverter.GetImageFromAssociatedIcon(path, IconSize.Large); } catch { return null; }
    }
}
