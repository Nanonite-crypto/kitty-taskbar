using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace KittyTaskbar;

public class Pin
{
    public string Key { get; set; } = "";      // matches running windows: "exe:<path>" or "aumid:<id>"
    public string Launch { get; set; } = "";   // exe / lnk path or shell:AppsFolder\<aumid>
    public string Name { get; set; } = "";
    public string? IconFile { get; set; }
}

public class Settings : INotifyPropertyChanged
{
    /// everything the program remembers lives here (the tests point it at a scratch folder)
    public static string Dir { get; internal set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KittyTaskbar");
    static string FilePath => Path.Combine(Dir, "settings.json");
    public event PropertyChangedEventHandler? PropertyChanged;

    // look
    string _palette = "Blossom"; public string Palette { get => _palette; set => Set(ref _palette, value); }
    string _size = "Medium"; public string Size { get => _size; set => Set(ref _size, value); }   // Small, Medium, Large
    string _edge = "Bottom"; public string Edge { get => _edge; set => Set(ref _edge, value == "Top" ? "Top" : "Bottom"); }
    bool _center = true; public bool Center { get => _center; set => Set(ref _center, value); }
    bool _allScreens = true; public bool AllScreens { get => _allScreens; set => Set(ref _allScreens, value); }
    bool _glass = true; public bool Glass { get => _glass; set => Set(ref _glass, value); }
    string _face = ""; public string Face { get => _face; set => Set(ref _face, value ?? ""); }               // her own picture in place of the kitten ("" = kitten)
    string _backdrop = ""; public string Backdrop { get => _backdrop; set => Set(ref _backdrop, value ?? ""); }   // and one behind the search panel
    bool _animations = true; public bool Animations { get => _animations; set => Set(ref _animations, value); }

    // what is on the bar
    bool _showSearch = true; public bool ShowSearch { get => _showSearch; set => Set(ref _showSearch, value); }
    bool _showDate = true; public bool ShowDate { get => _showDate; set => Set(ref _showDate, value); }
    bool _showPreviews = true; public bool ShowPreviews { get => _showPreviews; set => Set(ref _showPreviews, value); }
    bool _showTray = true; public bool ShowTray { get => _showTray; set => Set(ref _showTray, value); }
    bool _trayOverflow = true; public bool TrayOverflow { get => _trayOverflow; set => Set(ref _trayOverflow, value); }

    // start
    bool _withWindows = true; public bool StartWithWindows { get => _withWindows; set => Set(ref _withWindows, value); }   // her wish; Installer makes it true

    // search
    bool _winKey = true; public bool WinKeyOpensSearch { get => _winKey; set => Set(ref _winKey, value); }
    bool _searchFiles = true; public bool SearchFiles { get => _searchFiles; set => Set(ref _searchFiles, value); }
    string _userName = ""; public string UserName { get => _userName; set => Set(ref _userName, value ?? ""); }   // empty = the Windows name
    public Dictionary<string, int> LaunchCounts { get; set; } = new();
    public List<string> TaskOrder { get; set; } = new();   // app keys in the order she arranged them

    // window helper (drag a window onto a zone): off until she wants it
    bool _snap = false; public bool SnapEnabled { get => _snap; set => Set(ref _snap, value); }
    string _snapShow = "Always"; public string SnapShow { get => _snapShow; set => Set(ref _snapShow, value); }   // Always (Shift hides), Hold Shift
    bool _snapReplace = true; public bool SnapReplaceWindows { get => _snapReplace; set => Set(ref _snapReplace, value); }
    double _snapGap = 8; public double SnapGap { get => _snapGap; set => Set(ref _snapGap, Math.Round(value)); }
    bool _snapBar = true; public bool SnapBar { get => _snapBar; set => Set(ref _snapBar, value); }
    bool _snapBarSwitches = true; public bool SnapBarSwitches { get => _snapBarSwitches; set => Set(ref _snapBarSwitches, value); }
    public List<string> BarLayouts { get; set; } = new() { "Halves", "Thirds", "Priority", "Quarters", "Main and stack" };
    public Dictionary<string, string> MonitorLayouts { get; set; } = new();
    public List<SnapLayout> Layouts { get; set; } = new();

    public List<Pin> Pins { get; set; } = new();
    public bool PinsTaken { get; set; }   // her Windows pins were copied once
    public string[] PinnedTray { get; set; } = Array.Empty<string>();

    public static readonly HashSet<string> LayoutProps = new() { nameof(Edge), nameof(AllScreens), nameof(Size), nameof(Palette), nameof(Face) };

    [System.Web.Script.Serialization.ScriptIgnore] public double BarHeight => Size switch { "Small" => 50, "Large" => 68, _ => 58 };
    [System.Web.Script.Serialization.ScriptIgnore] public double IconSize => Size switch { "Small" => 20, "Large" => 30, _ => 24 };
    [System.Web.Script.Serialization.ScriptIgnore] public string ShownName => string.IsNullOrWhiteSpace(UserName) ? WindowsName() : UserName.Trim();

    /// "Emma" out of the Windows account: the first word of the full name, or the login name
    static string WindowsName()
    {
        try
        {
            var full = System.Text.RegularExpressions.Regex.Replace(FullName() ?? "", @"\s+", " ").Trim();
            if (full.Length > 0 && !full.Contains('@')) return full.Split(' ')[0];
        }
        catch { }
        var u = Environment.UserName;
        return u.Length > 0 ? char.ToUpper(u[0]) + u[1..] : "there";
    }
    [System.Runtime.InteropServices.DllImport("secur32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool GetUserNameEx(int format, System.Text.StringBuilder name, ref int size);
    static string? FullName() { var sb = new System.Text.StringBuilder(256); int n = sb.Capacity; return GetUserNameEx(3, sb, ref n) ? sb.ToString() : null; }

    void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed(name!);
    }
    public void Changed(string name) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); SaveSoon(); }

    bool _loading;
    public static Settings Load()
    {
        Settings s;
        try { s = File.Exists(FilePath) ? Json.Read<Settings>(File.ReadAllText(FilePath)) ?? new Settings() : new Settings(); }
        catch (Exception ex)
        {
            App.Log("settings could not be read, starting fresh: " + ex.Message);
            try { File.Copy(FilePath, FilePath + ".broken", true); } catch { }
            s = new Settings();
        }
        // a hand-edited file may hold nulls or unknown words
        s._loading = true;
        s.LaunchCounts ??= new(); s.TaskOrder ??= new(); s.BarLayouts ??= new(); s.MonitorLayouts ??= new(); s.Layouts ??= new(); s.Pins ??= new(); s.PinnedTray ??= Array.Empty<string>();
        s.Pins.RemoveAll(p => p == null || string.IsNullOrEmpty(p.Key));
        if (!Theme.Names.Contains(s.Palette)) s.Palette = Theme.Names[0];
        if (s.Size is not ("Small" or "Medium" or "Large")) s.Size = "Medium";
        s._loading = false;
        return s;
    }

    System.Threading.Timer? _saveTimer;
    public void SaveSoon()
    {
        if (_loading || _live == null) return;   // only the settings in use are written, not one that is just being read
        _saveTimer?.Dispose();
        _saveTimer = new System.Threading.Timer(_ => Save(), null, 500, Timeout.Infinite);
    }
    object? _live;
    public Settings InUse() { _live = this; return this; }

    readonly object _lock = new();
    public void Save()
    {
        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath + ".tmp", Json.Write(this));
                Compat.Replace(FilePath + ".tmp", FilePath);
            }
            catch (Exception ex) { App.Log("settings save failed: " + ex.Message); }
        }
    }

    public void ResetLook()
    {
        var d = new Settings();
        Palette = d.Palette; Size = d.Size; Edge = d.Edge; Center = d.Center; AllScreens = d.AllScreens; Glass = d.Glass; Animations = d.Animations;
        ShowSearch = d.ShowSearch; ShowDate = d.ShowDate; ShowPreviews = d.ShowPreviews; ShowTray = d.ShowTray; TrayOverflow = d.TrayOverflow;
    }
}