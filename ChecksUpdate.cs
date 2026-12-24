#if KITTY_TEST
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace KittyTaskbar;

/// The package rules and the whole way of an update: a running program, a web server on this PC in place of GitHub,
/// the helper and the change of folders. Each case has a program folder and a settings folder of its own.
internal static partial class Checks
{
    sealed class Key : IDisposable
    {
        readonly ECDsa _k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        public string X => Convert.ToBase64String(_k.ExportParameters(false).Q.X);
        public string Y => Convert.ToBase64String(_k.ExportParameters(false).Q.Y);
        public byte[] Sign(byte[] b) => Encoding.ASCII.GetBytes(Convert.ToBase64String(_k.SignData(b, HashAlgorithmName.SHA256)));
        public void Dispose() => _k.Dispose();
    }

    static byte[] Zip(params (string name, byte[] data)[] files)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (n, d) in files) { using var s = z.CreateEntry(n).Open(); s.Write(d, 0, d.Length); }
        return ms.ToArray();
    }

    static byte[] ManifestFor(string version, byte[] zip)
    {
        using var sha = SHA256.Create();
        return Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object> { ["version"] = version, ["size"] = zip.Length, ["sha256"] = Compat.Hex(sha.ComputeHash(zip)), ["notes"] = "- Something new" }));
    }

    static Trouble? Fails(Action a) { try { a(); return null; } catch (PackageException ex) { return ex.Kind; } }

    static void Packages()
    {
        using var k = new Key();
        using var other = new Key();
        var exe = new byte[] { 1, 2, 3 };
        var zip = Zip((Package.Exe, exe), ("sub/file.txt", exe));
        var json = ManifestFor("1.2.3", zip);
        var m = Package.Read(json, k.Sign(json), k.X, k.Y);
        Is("a good package is read", m.Version == new Version(1, 2, 3) && m.Size == zip.Length && m.Notes == "- Something new");
        Same<Trouble?>("signed by somebody else", Trouble.BadSignature, Fails(() => Package.Read(json, other.Sign(json), k.X, k.Y)));
        var changed = (byte[])json.Clone(); changed[Array.IndexOf(changed, (byte)'1')] = (byte)'9';
        Same<Trouble?>("text changed after signing", Trouble.BadSignature, Fails(() => Package.Read(changed, k.Sign(json), k.X, k.Y)));
        Same<Trouble?>("no signature at all", Trouble.BadSignature, Fails(() => Package.Read(json, new byte[0], k.X, k.Y)));
        Same<Trouble?>("nonsense as signature", Trouble.BadSignature, Fails(() => Package.Read(json, Encoding.ASCII.GetBytes("!$%&"), k.X, k.Y)));
        Same<Trouble?>("a program without a key trusts nobody", Trouble.BadSignature, Fails(() => Package.Read(json, k.Sign(json), "", "")));
        foreach (var v in new[] { "1.2", "a.b.c", "1.2.3.4", "-1.0.0", "" })
        {
            var j = ManifestFor(v, zip);
            Same<Trouble?>($"version \"{v}\" is refused", Trouble.BadFile, Fails(() => Package.Read(j, k.Sign(j), k.X, k.Y)));
        }
        Is("size and hash fit", Fails(() => Package.CheckZip(new MemoryStream(zip), m)) == null);
        var flipped = (byte[])zip.Clone(); flipped[zip.Length / 2] ^= 1;
        Same<Trouble?>("one flipped bit", Trouble.BadFile, Fails(() => Package.CheckZip(new MemoryStream(flipped), m)));
        Same<Trouble?>("a shorter file", Trouble.BadFile, Fails(() => Package.CheckZip(new MemoryStream(zip, 0, zip.Length - 1), m)));
        string box = Path.Combine(_dir, "unpack"), to = Path.Combine(box, "in");
        Package.Unpack(new MemoryStream(zip), to);
        Is("unpacked completely", File.ReadAllBytes(Path.Combine(to, Package.Exe)).SequenceEqual(exe) && File.Exists(Path.Combine(to, "sub", "file.txt")));
        foreach (var n in new[] { "../evil.txt", "..\\evil.txt", "a/../../evil.txt", "/evil.txt", "C:\\evil.txt", "C:evil.txt", "x:y", ".. /evil.txt", "a/... /evil.txt" })
        {
            var t = Fails(() => Package.Unpack(new MemoryStream(Zip((Package.Exe, exe), (n, exe))), to));
            Is($"the name \"{n}\" is refused and nothing stays behind", t == Trouble.BadFile && Directory.GetFileSystemEntries(box).Length == 0, t + "");
        }
        Same<Trouble?>("a package without the program", Trouble.BadFile, Fails(() => Package.Unpack(new MemoryStream(Zip(("a.txt", exe))), to)));
        Same<Trouble?>("a file that is no zip", Trouble.BadFile, Fails(() => Package.Unpack(new MemoryStream(new byte[500]), to)));
    }

    // ------------------------------------------------------------------
    sealed class Server : IDisposable
    {
        readonly HttpListener _l = new();
        public readonly string Base;
        public volatile Func<string, (int code, byte[] data, string? to)> Answer = _ => (404, new byte[0], null);

        public Server()
        {
            var t = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            t.Start(); int port = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop();
            Base = $"http://localhost:{port}/";
            _l.Prefixes.Add(Base);
            _l.Start();
            new Thread(Loop) { IsBackground = true }.Start();
        }

        void Loop()
        {
            while (_l.IsListening)
                try
                {
                    var c = _l.GetContext();
                    var (code, data, to) = Answer(c.Request.Url.AbsolutePath.TrimStart('/'));
                    c.Response.StatusCode = code;
                    if (to != null) c.Response.RedirectLocation = to;
                    c.Response.ContentLength64 = data.Length;
                    c.Response.OutputStream.Write(data, 0, data.Length);
                    c.Response.Close();
                }
                catch { /* the program stopped reading, or the test is over */ }
        }
        public void Dispose() => _l.Close();
    }

    static (string, byte[])[] ProgramFiles(string dir, string bar, params string[] more) =>
        Directory.GetFiles(dir).Where(f => !f.EndsWith(".pdb")).Select(f => (Path.GetFileName(f), File.ReadAllBytes(f)))
            .Concat(new[] { ("fake-bar.txt", Encoding.ASCII.GetBytes(bar)) }).Concat(more.Select(m => (m, new byte[1]))).ToArray();

    static bool Until(Func<bool> f, double seconds)
    {
        for (var t = Stopwatch.StartNew(); t.Elapsed.TotalSeconds < seconds; Thread.Sleep(100)) { try { if (f()) return true; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
        return false;
    }

    static string ReadIn(string home, string f) { var p = Path.Combine(home, f); return File.Exists(p) ? File.ReadAllText(p) : ""; }
    static string VersionOf(string p) => File.Exists(Path.Combine(p, Package.Exe)) ? FileVersionInfo.GetVersionInfo(Path.Combine(p, Package.Exe)).ProductVersion : "none";
    static string Beside(string p) => string.Join(" ", Directory.GetFileSystemEntries(Path.GetDirectoryName(p)!, "KittyTaskbar.*").Select(Path.GetFileName));

    /// ends whatever still plays the bar in this test folder, and only there
    static void EndAll(string root)
    {
        foreach (var x in Process.GetProcessesByName("KittyTaskbar"))
            try { if (x.Id != Compat.MyId && x.MainModule.FileName.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) { x.Kill(); x.WaitForExit(3000); } } catch { }
    }

    static void Updates(string next)
    {
        using var key = new Key();
        using var other = new Key();
        using var srv = new Server();
        Environment.SetEnvironmentVariable("KITTY_WAIT", "5");
        Same("the second build is 1.1.0", "1.1.0", VersionOf(next));
        int no = 0;

        void Case(string what, Func<string, (int, byte[], string?)> answer, Func<string, string, string> wrong, string? url = null, bool ends = false)
        {
            string root = Path.Combine(_dir, "up", (++no).ToString("00")), p = Path.Combine(root, "KittyTaskbar"), home = Path.Combine(root, "home");
            Swap.CopyDir(Installer.Home, p);
            File.WriteAllText(Path.Combine(p, "fake-bar.txt"), "ok");
            Directory.CreateDirectory(home);
            File.WriteAllText(Path.Combine(home, "settings.json"), "{\"Palette\":\"Night\",\"UserName\":\"Emma\"}");
            File.WriteAllLines(Path.Combine(home, "update-now.txt"), new[] { url ?? srv.Base, key.X, key.Y });
            srv.Answer = answer;
            Do(p, home, "--register");
            string bad;
            using (var bar = Process.Start(Compat.Command(Path.Combine(p, Package.Exe), "--home", home))!)
            {
                bool answered = Until(() => File.Exists(Path.Combine(home, "update-result.txt")) || bar.HasExited, 40);
                if (ends) Until(() => bar.HasExited, 20);
                try { bad = answered ? wrong(p, home) : "no answer"; } catch (Exception ex) { bad = ex.Message; }
            }
            Is(what, bad.Length == 0, bad + "\n" + ReadIn(home, "taskbar.log"));
            EndAll(root);
        }

        // nothing may have changed on the disk, and the page must say the right thing
        Func<string, string, string> Stays(string step, string words) => (p, home) =>
        {
            string r = "";
            Until(() => (r = ReadIn(home, "update-result.txt")).Length > 0, 3);
            if (!r.StartsWith(step + "|")) return "the page says " + r;
            if (!r.Has(words)) return "other words: " + r;
            if (VersionOf(p) != "1.0.0") return "version on disk is " + VersionOf(p);
            return Directory.Exists(p + ".next") || Directory.Exists(p + ".old") ? "left behind: " + Beside(p) : "";
        };
        Func<string, (int, byte[], string?)> Release(string tag, byte[] json, byte[] sig, byte[] zip) => u => u switch
        {
            "latest" => (200, Encoding.UTF8.GetBytes("{\"tag_name\":\"" + tag + "\",\"assets\":[]}"), null),
            "download/" + Package.JsonName => (200, json, null),
            "download/" + Package.SigName => (200, sig, null),
            "download/" + Package.ZipName => (302, new byte[0], srv.Base + "elsewhere"),   // GitHub answers with a redirect too
            "elsewhere" => (200, zip, null),
            _ => (404, new byte[0], null),
        };
        Func<string, (int, byte[], string?)> Signed(string version, byte[] zip) { var j = ManifestFor(version, zip); return Release("v" + version, j, key.Sign(j), zip); }
        static (int, byte[], string?) Just(int code, string text = "") => (code, Encoding.ASCII.GetBytes(text), null);

        var good = Zip(ProgramFiles(next, "ok"));
        Case("a newer version: loaded, checked, changed over, settings kept, nothing left behind", Signed("1.1.0", good), (p, home) =>
        {
            if (!Until(() => ReadIn(home, "running.txt") == "1.1.0" && !Directory.Exists(p + ".old"), 25)) return "running is " + ReadIn(home, "running.txt") + ", beside it: " + Beside(p);
            if (VersionOf(p) != "1.1.0") return "version on disk is " + VersionOf(p);
            if (!ReadIn(home, "settings.json").Has("Night")) return "settings are gone";
            // start with Windows after the update: the same entry, and it starts the new version
            if (StartLine(home) != $"\"{Path.Combine(p, Package.Exe)}\" --autostart --home {Compat.Quote(home)}") return "start with Windows says " + StartLine(home);
            if (!Until(() => Places.Value(Places.AppKey, "DisplayVersion", home) as string == "1.1.0", 5)) return "Installed apps still shows the old version";
            if (Places.Value(Places.OnceKey, Places.OnceName, home) != null) return "the repair entry is still there";
            Do(p, home, "--quit");
            return RunLine(StartLine(home)!) && UpAgain(home, "1.1.0") ? "" : "the entry does not start the new version";
        }, ends: true);
        Case("no newer one", Signed("1.0.0", good), Stays("Newest", ""));
        var old = ManifestFor("0.9.0", good);
        Case("an older one with a high number on its label is not installed", Release("v9.9.9", old, key.Sign(old), good), Stays("Newest", ""));

        var man = ManifestFor("1.1.0", good);
        var broken = (byte[])good.Clone(); broken[broken.Length / 3] ^= 0x40;
        Case("a damaged download", Release("v1.1.0", man, key.Sign(man), broken), Stays("Failed", "damaged"));
        Case("half a download", Release("v1.1.0", man, key.Sign(man), good.Take(good.Length / 2).ToArray()), Stays("Failed", "damaged"));
        Case("a longer download than announced", Release("v1.1.0", man, key.Sign(man), good.Concat(new byte[4000]).ToArray()), Stays("Failed", "damaged"));
        Case("signed with another key", Release("v1.1.0", man, other.Sign(man), good), Stays("Failed", "not signed by us"));
        var man2 = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(man).Replace("1.1.0", "1.1.1"));
        Case("text changed after signing", Release("v1.1.1", man2, key.Sign(man), good), Stays("Failed", "not signed by us"));
        Case("no internet", _ => Just(404), Stays("Failed", "cannot reach the internet"), url: "http://localhost:9/");
        Case("GitHub's limit", _ => Just(403), Stays("Failed", "asked too often"));
        Case("no release yet", _ => Just(404), Stays("Failed", "not open yet"));
        Case("GitHub sends to a foreign address: not followed", u => u == "latest" ? (302, new byte[0], "http://example.org/x") : Just(404), Stays("Failed", "strange answer"));
        Case("GitHub sends nonsense", _ => Just(200, "<html>"), Stays("Failed", "strange answer"));
        var evil = Zip(ProgramFiles(next, "ok").Concat(new[] { ("../../evil.txt", new byte[3]) }).ToArray());
        Case("a package that wants to write outside of its folder", Signed("1.1.0", evil), (p, home) =>
            Stays("Failed", "damaged")(p, home) is { Length: > 0 } b ? b : Directory.GetFiles(_dir, "evil.txt", SearchOption.AllDirectories).Length > 0 ? "a file got out" : "");

        Func<string, string, string> WentBack = (p, home) =>
            !Until(() => ReadIn(home, "running.txt") == "1.0.0 went back", 40) ? "running is " + ReadIn(home, "running.txt") + ", beside it: " + Beside(p) :
            VersionOf(p) != "1.0.0" ? "version on disk is " + VersionOf(p) :
            !ReadIn(home, "settings.json").Has("Night") ? "settings are gone" :
            Directory.Exists(p + ".old") ? "left behind: " + Beside(p) : "";
        Case("the new version crashes at the start: the old one comes back", Signed("1.1.0", Zip(ProgramFiles(next, "crash"))), WentBack, ends: true);
        Case("the new version never says it is up: the old one comes back", Signed("1.1.0", Zip(ProgramFiles(next, "hang"))), WentBack, ends: true);
        Case("power cut in the middle of the change: the next sign-in repairs it", Signed("1.1.0", Zip(ProgramFiles(next, "ok", "test-stop-halfway"))), (p, home) =>
        {
            if (!Until(() => !Directory.Exists(p) && Directory.Exists(p + ".old"), 20)) return "the cut did not happen: " + Beside(p);
            Thread.Sleep(700);
            File.Delete(Path.Combine(home, "running.txt"));
            // exactly what Windows does at the next sign-in with the entry that lies there
            if (Places.Value(Places.OnceKey, Places.OnceName, home) is not string line) return "no entry for the repair";
            if (!RunLine(line)) return "the entry cannot be started: " + line;
            return Until(() => ReadIn(home, "running.txt") == "1.0.0", 15) && VersionOf(p) == "1.0.0" ? "" : "running is " + ReadIn(home, "running.txt");
        }, ends: true);
    }
}
#endif
