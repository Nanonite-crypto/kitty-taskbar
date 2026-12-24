namespace KittyTaskbar;

/// The first lines that run. Guard, update helper and the small commands never create a window;
/// only the bar itself (and its dialogs) becomes a windowed program.
internal static class Program
{
    public static string? After(string[] a, string name, int n = 1) { int i = Array.IndexOf(a, name); return i >= 0 && i + n < a.Length ? a[i + n] : null; }

    [STAThread]
    static int Main(string[] a)
    {
        if (After(a, "--home") is { Length: > 0 } home)
        {
            home = Path.GetFullPath(home).TrimEnd('\\');
            Installer.Scratch = !string.Equals(home, Settings.Dir, StringComparison.OrdinalIgnoreCase);
            Settings.Dir = home;
        }
        // whatever is started from the bar inherits this folder; the program folder itself must stay free for updates
        try { Environment.CurrentDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } catch { }
        try
        {
            if (After(a, "--guard") is { } g && int.TryParse(g, out int pid)) { Safety.Guard(pid); return 0; }
            if (After(a, "--swap", 2) is { } p && int.TryParse(After(a, "--swap"), out int bar)) return Swap.Helper(bar, p);
            if (After(a, "--recover") is { } r) return Swap.Recover(r);
            if (a.Contains("--register")) { Installer.Register(!a.Contains("--no-autostart")); return 0; }
            if (a.Contains("--quit")) { Safety.QuitRunning(); return 0; }
            if (a.Contains("--restore")) { Safety.QuitRunning(); Safety.Restore("asked for"); return 0; }
        }
        catch (Exception ex) { Safety.Log("command failed: " + ex); return 1; }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
