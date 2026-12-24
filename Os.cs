using System.Windows;

namespace KittyTaskbar;

/// What this Windows can do. Windows 10 has no acrylic for normal windows and no round window corners,
/// so the glass turns into a solid, equally soft colour there.
internal static class Os
{
    public static readonly int Build = Environment.OSVersion.Version.Build;
    public static bool RoundCorners => Build >= 22000;
    public static bool PanelAcrylic => Build >= 22621;

    /// Windows "Transparency effects" (Settings > Personalization > Colors)
    public static bool Transparency => _transparency ??= Read();
    static bool? _transparency;
    public static bool RefreshTransparency() { bool b = Transparency; _transparency = Read(); return b != _transparency; }
    static bool Read()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("EnableTransparency") is not int v || v != 0;
        }
        catch { return true; }
    }

    /// movement only when she wants it and Windows' own "Animation effects" is on
    public static bool Motion(Settings s) => s.Animations && SystemParameters.ClientAreaAnimation;
}