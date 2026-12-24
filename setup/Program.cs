using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace KittyTaskbar;

/// the one setting the shared drawing code asks for
public sealed class Settings { public bool Animations => true; }

/// KittyTaskbarSetup.exe: a double click opens the window, nothing happens before a click on Install.
///   --verify   only looks whether the package inside is complete and signed by the key of this build (exit code 0), changes nothing
internal static class SetupProgram
{
    static string? After(string[] a, string name) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    [STAThread]
    static int Main(string[] a)
    {
        if (a.Contains("--verify")) { try { var m = Steps.Check(out _); return m.Version == Package.Norm(typeof(Steps).Assembly.GetName().Version) ? 0 : 2; } catch { return 1; } }
#if KITTY_TEST
        // the test build works only in the folders it is given, and shows no window on a desktop somebody looks at
        Steps.Home = After(a, "--home") is { } home ? Path.GetFullPath(home).TrimEnd('\\') : null; Steps.To = After(a, "--to"); Steps.From = After(a, "--package");
        if (After(a, "--key") is { } key) { Steps.KeyX = key.Split(',')[0]; Steps.KeyY = key.Split(',')[1]; }
        if (Steps.Home == null || Steps.To == null) return 7;
        if (a.Contains("--install")) return Alone(() => Steps.Install(!a.Contains("--no-autostart"), (x, s) => { }));
        if (a.Contains("--remove")) return Alone(() => Steps.Uninstall((x, s) => { }));
        if (After(a, "--pictures") is { } pics) return SetupTests.Pictures(pics);
        if (After(a, "--windows") is { } win) return SetupTests.Windows(win);
        return 7;
#else
        if (!a.Contains("--again") && Steps.AgainAsNormalUser()) return 0;
        using var one = new Mutex(true, "KittyTaskbar.Setup", out bool first);
        if (!first)   // opened twice: the first window comes to the front
        {
            var other = Process.GetProcessesByName("KittyTaskbarSetup").FirstOrDefault(p => p.Id != Compat.MyId && p.MainWindowHandle != IntPtr.Zero);
            if (other != null) Steps.SetForegroundWindow(other.MainWindowHandle);
            return 0;
        }
        var app = Begin();
        app.DispatcherUnhandledException += (s, e) => { e.Handled = true; Steps.Note("error: " + e.Exception); };
        return app.Run(new SetupWindow());
#endif
    }

    public static Application Begin()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnLastWindowClose };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/KittyTaskbarSetup;component/Look.xaml") });
        Theme.Apply("Blossom");
        return app;
    }

#if KITTY_TEST
    static int Alone(Action a)
    {
        var said = Path.Combine(Steps.Home!, "..", "setup-said.txt");
        try { a(); File.WriteAllText(said, "good"); return 0; }
        catch (SetupException ex) { File.WriteAllText(said, ex.Words); return 1; }
    }
#endif
}
