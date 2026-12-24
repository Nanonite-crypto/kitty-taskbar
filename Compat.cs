using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace KittyTaskbar;

/// Small helpers the .NET that comes with Windows does not have itself.
internal static class Compat
{
    public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

    public static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "");
    /// a short, stable name for a longer text (icon files, test folders)
    public static string ShortHash(string s, int n = 16) { using var h = SHA256.Create(); return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Substring(0, n); }

    /// puts a finished file in the place of another in one step: a power cut leaves the old or the new one, never half of it
    public static void Replace(string from, string to) { if (File.Exists(to)) File.Replace(from, to, null); else File.Move(from, to); }

    public static bool Has(this string s, string part) => s.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
    public static bool TryAdd<K, V>(this Dictionary<K, V> d, K key, V value) { if (d.ContainsKey(key)) return false; d[key] = value; return true; }
    public static int Count(this Dictionary<string, int> d, string key) => d.TryGetValue(key, out int v) ? v : 0;
    public static void Deconstruct<K, V>(this KeyValuePair<K, V> p, out K key, out V value) { key = p.Key; value = p.Value; }

    public static readonly int MyId = Process.GetCurrentProcess().Id;
    public static readonly string MyExe = typeof(Compat).Assembly.Location;

    /// a program with its arguments, each one quoted so spaces and quotes in a folder name do no harm
    public static ProcessStartInfo Command(string exe, params string[] args) =>
        new(exe, string.Join(" ", args.Select(Quote))) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };

    public static string Quote(string a)
    {
        if (a.Length > 0 && a.All(c => !char.IsWhiteSpace(c) && c != '"')) return a;
        var sb = new StringBuilder("\"");
        int slashes = 0;
        foreach (var c in a)
        {
            if (c == '\\') { slashes++; continue; }
            sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return sb.Append('\\', slashes * 2).Append('"').ToString();
    }
}

/// Settings and state as JSON, with what Windows' own .NET brings along.
internal static class Json
{
    static JavaScriptSerializer Js => new() { MaxJsonLength = 1 << 24, RecursionLimit = 60 };
    public static string Write(object o) => Js.Serialize(o);
    public static T? Read<T>(string s) where T : class => Js.Deserialize<T>(s);
}
