using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Networking.Connectivity;

namespace KittyTaskbar;

/// what this computer is connected with right now; Bars = strength of the Wi-Fi, 0 to 5
internal sealed record Link(string? Wifi = null, string? Cable = null, string? Other = null, int Bars = 5, bool CableFirst = false, bool Internet = true)
{
    public static readonly Link None = new(Internet: false);
    public bool ByWifi => Wifi != null && !(CableFirst && Cable != null);
    public string Words => ByWifi ? "Connected to " + Wifi + More : Cable != null ? "Connected by cable" + More : Other != null ? "Connected to " + Other + More : "Not connected";
    string More => Internet ? "" : ", no internet";
}

/// Network facts that work on a Windows in any language: the connection comes from Windows' own API, and of the
/// Wi-Fi list only the parts are read that look the same everywhere ("SSID 1 : name", "87%").
internal static class Net
{
    public static Link Connection()
    {
        var l = Link.None;
        try
        {
            foreach (var p in NetworkInformation.GetConnectionProfiles())
            {
                var level = p.GetNetworkConnectivityLevel();
                if (level == NetworkConnectivityLevel.None) continue;
                if (level != NetworkConnectivityLevel.LocalAccess) l = l with { Internet = true };
                if (p.IsWlanConnectionProfile) { if (l.Wifi == null) l = l with { Wifi = p.ProfileName, Bars = p.GetSignalBars() ?? 5 }; }
                else if (p.NetworkAdapter?.IanaInterfaceType == 6) l = l with { Cable = l.Cable ?? p.ProfileName };
                else l = l with { Other = l.Other ?? p.ProfileName };
            }
            // cable and Wi-Fi at the same time: the one the internet comes through
            if (l.Wifi != null && l.Cable != null) l = l with { CableFirst = NetworkInformation.GetInternetConnectionProfile()?.NetworkAdapter?.IanaInterfaceType == 6 };
        }
        catch (Exception ex) { App.Log("connection: " + ex.Message); }
        return l;
    }

    public static List<(string name, int sig)> Networks() => ParseNetworks(Run("netsh", "wlan show networks mode=bssid"));
    public static HashSet<string> Known() => ParseKnown(Run("netsh", "wlan show profiles"));

    internal static List<(string name, int sig)> ParseNetworks(string text)
    {
        var best = new Dictionary<string, int>();
        string? cur = null;
        foreach (var raw in text.Split('\n'))
        {
            int i = raw.IndexOf(':');
            if (i < 0) continue;
            var k = raw[..i].Trim(); var v = raw[(i + 1)..].Trim();
            if (Regex.IsMatch(k, @"^SSID \d+$")) { cur = v.Length > 0 ? v : null; if (cur != null) best.TryAdd(cur, 0); }
            else if (cur != null && Regex.Match(v, @"^(\d{1,3}) ?%$") is { Success: true } m) best[cur] = Math.Max(best[cur], int.Parse(m.Groups[1].Value));
        }
        return best.Select(b => (b.Key, b.Value)).ToList();
    }

    internal static HashSet<string> ParseKnown(string text) =>
        text.Split('\n').Where(l => l.Contains(':')).Select(l => l[(l.IndexOf(':') + 1)..].Trim()).Where(v => v.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    static Encoding Oem()
    {
        try { return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { return Encoding.UTF8; }
    }

    public static string Run(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Oem() });
            if (p == null) return "";
            var t = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(6000)) { try { p.Kill(); } catch { } return ""; }
            return t.Result;
        }
        catch { return ""; }
    }
}

/// Brightness of a built-in screen (laptops) through Windows Management. Returns -1 where that does not exist.
internal static class Brightness
{
    static dynamic? Service()
    {
        var t = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
        if (t == null) return null;
        dynamic loc = Activator.CreateInstance(t)!;
        return loc.ConnectServer(".", "root\\wmi");
    }

    public static int Get()
    {
        try
        {
            dynamic? s = Service();
            if (s == null) return -1;
            foreach (dynamic o in s.ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE")) return (int)o.CurrentBrightness;
        }
        catch { }
        return -1;
    }

    static int _want = -1, _busy;
    /// the slider sends many values: only the latest one is set, off the UI thread
    public static void SetSoon(int percent)
    {
        Volatile.Write(ref _want, percent);
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                for (int v; (v = Interlocked.Exchange(ref _want, -1)) >= 0;)
                    foreach (dynamic o in Service()!.ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE")) o.WmiSetBrightness(0, v);
            }
            catch (Exception ex) { App.Log("brightness: " + ex.Message); }
            finally { Volatile.Write(ref _busy, 0); }
        });
    }
}