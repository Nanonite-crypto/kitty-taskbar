using System.Runtime.InteropServices;

namespace KittyTaskbar;

/// The little signs beside the clock: network, sound and, on a computer that has one, the battery.
/// Network and sound have a second, pale sign behind them: the waves that are missing are still there, only pale.
internal sealed record Signs(string Net, string NetPale, string Sound, string SoundPale, string Battery, bool Low, string Words)
{
    internal const string Waves = "", Loud = "";
    /// what the bar shows until Windows was asked for the first time
    public static readonly Signs Start = new(Waves, "", Loud, "", "", false, "Wi-Fi, sound and more");

    // ------------------------------------------------------------------ battery
    [StructLayout(LayoutKind.Sequential)] public struct Power { public byte Plugged, Flag, Percent, Saver; public int Left, Full; }
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out Power p);
    /// null on a computer without a battery
    public static Power? ReadBattery() => GetSystemPowerStatus(out var p) && HasBattery(p) ? p : null;
    internal static bool HasBattery(Power p) => p.Flag != 255 && (p.Flag & 128) == 0 && p.Percent <= 100;

    internal static string BatterySign(Power p)
    {
        int n = Math.Min(10, (p.Percent + 5) / 10);
        char c = p.Plugged == 1 ? n switch { 10 => '', 9 => '', _ => (char)(0xE85A + n) }
            : p.Saver == 1 ? n switch { 10 => '', 9 => '', _ => (char)(0xE863 + n) }
            : n == 10 ? '' : (char)(0xE850 + n);
        return c.ToString();
    }

    internal static string BatteryWords(Power p)
    {
        var s = $"Battery {p.Percent} %";
        if (p.Plugged == 1) return s + (p.Percent == 100 ? ", full" : ", plugged in");
        int m = p.Left / 60 / 5 * 5;   // to five minutes, nobody can know it better; -60 = Windows does not know yet
        if (m >= 5 && m < 48 * 60) s += ", about " + (m >= 60 ? $"{m / 60} h " : "") + (m % 60 > 0 ? $"{m % 60} min " : "") + "left";
        return s;
    }

    // ------------------------------------------------------------------ network and sound
    internal static string NetSign(Link l) => l.ByWifi ? l.Bars switch { 0 or 1 => "", 2 => "", 3 => "", _ => Waves } : l.Cable != null ? "" : l.Other != null ? "" : "";
    internal static string SoundSign(int volume, bool mute) => mute || volume < 0 ? "" : volume == 0 ? "" : volume < 34 ? "" : volume < 67 ? "" : Loud;

    public static Signs From(Link net, int volume, bool mute, Power? battery)
    {
        string n = NetSign(net), s = SoundSign(volume, mute);
        return new(n, net.ByWifi && n != Waves ? Waves : "", s, volume >= 0 && !mute && s != Loud ? Loud : "",
            battery is { } p ? BatterySign(p) : "", battery is { Plugged: not 1, Percent: <= 20 },
            net.Words + "\n" + (volume < 0 ? "No sound device" : mute ? "Sound is off" : $"Sound {volume} %") + (battery is { } b ? "\n" + BatteryWords(b) : ""));
    }

    // ------------------------------------------------------------------ asking Windows, away from the window thread
    static Link _net = Link.None;
    public static Link Now => _net;
    static int _age;
    static volatile bool _changed = true;
    /// the network is asked again when Windows says that something changed, and every ten seconds for the strength of the Wi-Fi
    public static void Watch() => System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (s, e) => _changed = true;

#if KITTY_TEST
    public static void LookAgain() { _changed = true; AudioCtl.LookAgain(); }
#endif
    public static Signs Read()
    {
        if (_changed || ++_age >= 10) { _changed = false; _age = 0; _net = KittyTaskbar.Net.Connection(); }
        var (volume, mute) = AudioCtl.Peek();
        return From(_net, volume, mute, ReadBattery());
    }
}
