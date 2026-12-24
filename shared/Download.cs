using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace KittyTaskbar;

/// The only code that goes online, and only after a click on Update. The setup program does not have it.
internal static partial class Package
{
    static readonly string[] Hosts = { "github.com", "api.github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com" };
#if KITTY_TEST
    public static string? TestBase;   // a web server on this PC in place of GitHub (test build only)
#endif
    static bool Allowed(Uri u)
    {
#if KITTY_TEST
        if (TestBase != null) return u.AbsoluteUri.StartsWith(TestBase, StringComparison.Ordinal);
#endif
        return u.Scheme == "https" && u.IsDefaultPort && Hosts.Contains(u.Host.ToLowerInvariant());
    }

    public static string Asset(string file)
    {
#if KITTY_TEST
        if (TestBase != null) return TestBase + "download/" + file;
#endif
        return $"https://github.com/{Repo.Owner}/{Repo.Name}/releases/latest/download/{file}";
    }
    public static string Api()
    {
#if KITTY_TEST
        if (TestBase != null) return TestBase + "latest";
#endif
        return $"https://api.github.com/repos/{Repo.Owner}/{Repo.Name}/releases/latest";
    }

    static readonly HttpClient Http = MakeClient();
    static HttpClient MakeClient()
    {
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("KittyTaskbar");
        return c;
    }

    /// loads one address into a stream; follows redirects by hand so every step stays on the allowed hosts
    public static async Task Download(string url, Stream to, long max, Action<long>? progress, CancellationToken ct)
    {
        var u = new Uri(url);
        for (int hop = 0; hop < 6; hop++)
        {
            if (!Allowed(u)) throw new PackageException(Trouble.Server, "address not allowed: " + u.Host);
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
            quiet.CancelAfter(TimeSpan.FromSeconds(30));   // starts again with every piece that arrives
            try
            {
                using var r = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, quiet.Token).ConfigureAwait(false);
                int code = (int)r.StatusCode;
                if (code is 301 or 302 or 303 or 307 or 308 && r.Headers.Location != null) { u = new Uri(u, r.Headers.Location); continue; }
                if (code == 404) throw new PackageException(Trouble.NoRelease, "404");
                if (code is 403 or 429) throw new PackageException(Trouble.Limit, code.ToString());
                if (code != 200) throw new PackageException(Trouble.Server, code.ToString());
                using var s = await r.Content.ReadAsStreamAsync().ConfigureAwait(false);
                var buffer = new byte[1 << 16];
                long sum = 0;
                for (int n; (n = await s.ReadAsync(buffer, 0, buffer.Length, quiet.Token).ConfigureAwait(false)) > 0;)
                {
                    sum += n;
                    if (sum > max) throw new PackageException(Trouble.BadFile, "larger than announced");
                    try { to.Write(buffer, 0, n); } catch (IOException ex) { throw new PackageException(Trouble.Disk, ex.Message, ex); }
                    quiet.CancelAfter(TimeSpan.FromSeconds(30));
                    progress?.Invoke(sum);
                }
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { throw new PackageException(Trouble.NoInternet, ex.Message, ex); }
        }
        throw new PackageException(Trouble.Server, "too many redirects");
    }

    /// signature-checked update.json of the newest release
    public static async Task<Manifest> Newest(string keyX, string keyY, CancellationToken ct)
    {
        MemoryStream json = new(), sig = new();
        await Download(Asset(JsonName), json, 64 << 10, null, ct).ConfigureAwait(false);
        await Download(Asset(SigName), sig, 1 << 10, null, ct).ConfigureAwait(false);
        return Read(json.ToArray(), sig.ToArray(), keyX, keyY);
    }

    public static async Task Fetch(Manifest m, string file, Action<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var f = new FileStream(file, FileMode.Create, FileAccess.ReadWrite);
        await Download(Asset(ZipName), f, m.Size, n => progress?.Invoke((double)n / m.Size), ct).ConfigureAwait(false);
        f.Flush();
        CheckZip(f, m);
    }
}