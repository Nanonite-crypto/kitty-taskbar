using System.Net.Http;

namespace KittyTaskbar;

internal enum UpdateStep { Idle, Looking, Newest, Found, Loading, Swapping, Failed, WentBack, Done }

/// The Update button. Nothing here runs by itself: only her click goes online, and only to the one repo in Repo.cs.
internal sealed class Updater
{
    public static readonly Version Current = Package.Norm(typeof(Updater).Assembly.GetName().Version ?? new Version(1, 0, 0));
    public static string Folder = Installer.Home;
#if KITTY_TEST
    public static string KeyX = ReleaseKey.X, KeyY = ReleaseKey.Y;
#else
    const string KeyX = ReleaseKey.X, KeyY = ReleaseKey.Y;
#endif
    public UpdateStep Step { get; internal set; }
    public Manifest? New { get; internal set; }
    public double Progress { get; internal set; }
    public string Problem { get; internal set; } = "";
    /// there is no release on the internet yet: nothing went wrong, and trying again at once would not help
    public bool NotYet { get; internal set; }
    public event Action? Changed;
    CancellationTokenSource? _cts;

    void Set(UpdateStep s) { Step = s; Changed?.Invoke(); }
#if KITTY_TEST
    internal void Tell() => Changed?.Invoke();   // for the preview pictures
#endif

    public static string Words(Trouble t) => t switch
    {
        Trouble.NoInternet => "I cannot reach the internet right now. Please try again when you are online.",
        Trouble.Limit => "GitHub needs a little break because it was asked too often. Please try again in an hour.",
        Trouble.NoRelease => $"The place for new versions is not open yet. You have version {Current}, and it works just as it is.",
        Trouble.BadSignature => "This download is not signed by us, so I did not touch it. Your version stays as it is.",
        Trouble.BadFile => "The download arrived damaged, so I threw it away. Your version stays as it is.",
        Trouble.Disk => "I could not write to the disk. Maybe it is full? Your version stays as it is.",
        _ => "GitHub gave a strange answer. Your version stays as it is.",
    };

    void Fail(Exception ex)
    {
        App.Log("update: " + (ex is PackageException p ? p.Kind + " " : "") + ex.Message);
        NotYet = ex is PackageException { Kind: Trouble.NoRelease };
        Problem = ex is PackageException q ? Words(q.Kind) : "Something went wrong. Your version stays as it is.";
        Set(UpdateStep.Failed);
    }

    public async Task Look()
    {
        if (Step is UpdateStep.Looking or UpdateStep.Loading or UpdateStep.Swapping) return;
        New = null;
        _cts = new CancellationTokenSource();
        Set(UpdateStep.Looking);
        try
        {
            // the GitHub API names the newest release; a cheap "no" without loading anything else
            var api = new MemoryStream();
            await Package.Download(Package.Api(), api, 1 << 20, null, _cts.Token);
            var tag = Json.Read<Dictionary<string, object>>(System.Text.Encoding.UTF8.GetString(api.ToArray())) is { } d && d.TryGetValue("tag_name", out var t) ? t as string ?? "" : "";
            if (Version.TryParse(tag.TrimStart('v', 'V'), out var tv) && Package.Norm(tv) <= Current) { Set(UpdateStep.Newest); return; }
            var m = await Package.Newest(KeyX, KeyY, _cts.Token);
            if (m.Version <= Current) { Set(UpdateStep.Newest); return; }   // never an older one, whatever the tag says
            New = m;
            Set(UpdateStep.Found);
        }
        catch (OperationCanceledException) { Set(UpdateStep.Idle); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { Fail(new PackageException(Trouble.Server, ex.Message)); }
        catch (Exception ex) { Fail(ex); }
    }

    public void Later() { _cts?.Cancel(); Set(UpdateStep.Idle); }

    /// loads, checks and unpacks beside the running version; then the helper takes over and the bar ends itself
    public async Task Install(Action endBar)
    {
        if (New is not { } m || Step != UpdateStep.Found) return;
        _cts = new CancellationTokenSource();
        Progress = 0;
        Set(UpdateStep.Loading);
        var zip = Path.Combine(Folder + ".download", Package.ZipName);
        try
        {
            int last = -1;
            await Package.Fetch(m, zip, p => { int n = (int)(p * 90); if (n != last) { last = n; Progress = n / 100.0; Changed?.Invoke(); } }, _cts.Token);
            await Task.Run(() => { using var f = File.OpenRead(zip); Package.Unpack(f, Swap.Next(Folder)); });
            _cts.Token.ThrowIfCancellationRequested();
            Progress = 1;
            Set(UpdateStep.Swapping);
            await Task.Run(() => Swap.Begin(Folder));
            endBar();
        }
        catch (OperationCanceledException) { Set(UpdateStep.Idle); }
        catch (Exception ex)
        {
            Swap.Remove(Swap.Next(Folder));
            Installer.RunOnce(null);
            Fail(ex is IOException or UnauthorizedAccessException ? new PackageException(Trouble.Disk, ex.Message, ex) : ex);
        }
        finally { Swap.Remove(Folder + ".download"); }
    }
}