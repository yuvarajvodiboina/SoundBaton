using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace SoundBaton;

/// <summary>
/// Self-updating from GitHub Releases. The newest release carries latest.json (version + SHA-256 of
/// each download) and latest.json.sig, an ECDSA P-256 signature made with the release key. An update
/// is installed only if the signature matches the public key in ReleaseCheck AND the download's SHA-256 matches
/// the manifest, so a compromised download host can't push anything. Installing = running the new
/// SoundBaton.exe, which replaces the installed copy and restarts it (see Installer.HandOff).
/// </summary>
internal sealed class Updater : IDisposable
{
    public static string Feed { get; } =
        typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateFeed")?.Value?.Trim() ?? "";
    public static bool Enabled => Feed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                                  || Feed.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase);
    public static Version Current { get; } = typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0);

    public static Updater? Instance { get; private set; }
    private readonly Settings _s;
    private readonly Func<bool> _busy;                 // true while the AirPods are playing here: don't restart now
    private readonly System.Threading.Timer _timer;
    private int _running;
    public string Status { get; private set; } = Enabled ? "" : "Updates are off in this build.";
    public event Action? StatusChanged;
    public event Action<string>? Notify;

    public Updater(Settings s, Func<bool> busy)
    {
        _s = s; _busy = busy; Instance = this;
        _timer = new System.Threading.Timer(_ => { if (_s.AutoUpdate) _ = CheckAsync(manual: false); },
            null, TimeSpan.FromMinutes(2), TimeSpan.FromHours(6));
        // First start after an update: say so once.
        var now = $"{Current.Major}.{Current.Minor}.{Current.Build}";
        if (!string.IsNullOrEmpty(_s.LastVersion) && _s.LastVersion != now)
            Task.Delay(4000).ContinueWith(_ => Notify?.Invoke($"SoundBaton was updated to {now}."));
        if (_s.LastVersion != now) { _s.LastVersion = now; _s.Save(); }
    }

    private void Set(string s) { Status = s; StatusChanged?.Invoke(); }

    /// <summary>Checks the feed; when there's a newer version, downloads, verifies and installs it.</summary>
    public async Task CheckAsync(bool manual)
    {
        if (!Enabled) { Set("Updates are off in this build."); return; }
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        try
        {
            Set("Checking for updates…");
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"SoundBaton/{Current}");
            var manifest = await http.GetByteArrayAsync(Feed + "latest.json");
            var sig = (await http.GetStringAsync(Feed + "latest.json.sig")).Trim();
            if (!ReleaseCheck.Verify(manifest, sig)) { Log.Write("update: manifest signature does NOT match, ignoring it"); Set("Couldn't verify the update. Try again later."); return; }

            using var doc = JsonDocument.Parse(manifest);
            var root = doc.RootElement;
            if (!Version.TryParse(root.GetProperty("version").GetString(), out var latest)) { Set("Update info was unreadable."); return; }
            var win = root.GetProperty("windows");
            var file = win.GetProperty("file").GetString() ?? "";
            var hash = win.GetProperty("sha256").GetString() ?? "";
            if (latest <= new Version(Current.Major, Current.Minor, Math.Max(Current.Build, 0)))
            {
                Set($"SoundBaton is up to date ({Current.Major}.{Current.Minor}.{Current.Build}).");
                return;
            }
            if (file.Contains('/') || file.Contains('\\') || file.Length == 0) { Set("Update info was unreadable."); return; }
            // The new version may need a newer .NET: never install one this PC can't start.
            if (win.TryGetProperty("dotnet", out var dn) && dn.TryGetInt32(out var major) && !ReleaseCheck.HasDesktopRuntime(major))
            {
                Log.Write($"update: SoundBaton {latest} needs the .NET {major} Desktop Runtime, which isn't installed");
                Set($"SoundBaton {latest} needs the .NET {major} Desktop Runtime. Install it from dotnet.microsoft.com, then check again.");
                if (!manual && _s.LastRuntimeNotice != major)
                {
                    _s.LastRuntimeNotice = major; _s.Save();
                    Notify?.Invoke($"A new SoundBaton is ready, but it needs the .NET {major} Desktop Runtime first.");
                }
                return;
            }

            Set($"Downloading SoundBaton {latest}…");
            var bytes = await http.GetByteArrayAsync(Feed + file);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase))
            {
                Log.Write($"update: {file} doesn't match the signed SHA-256, not installing");
                Set("The download was damaged. Try again later.");
                return;
            }
            var dir = Path.Combine(Path.GetTempPath(), "SoundBaton-update");
            Directory.CreateDirectory(dir);
            var exe = Path.Combine(dir, "SoundBaton.exe");
            await File.WriteAllBytesAsync(exe, bytes);
            Log.Write($"update: SoundBaton {latest} downloaded and verified");

            // Don't cut off what you're listening to: wait (up to a few hours) for a quiet moment.
            if (!manual)
                for (int i = 0; i < 360 && _busy(); i++) await Task.Delay(TimeSpan.FromSeconds(30));
            Set($"Installing SoundBaton {latest}…");
            Log.Write($"update: installing {latest}");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--tray") { UseShellExecute = false, WorkingDirectory = dir });
        }
        catch (Exception ex)
        {
            Log.Write($"update check: {ex.Message}");
            bool notThere = ex is System.Net.Http.HttpRequestException h
                && h.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden;
            Set(!manual ? "" : notThere
                ? "No release to update from yet. You have the newest version you can get."
                : "Couldn't check for updates. Are you online?");
        }
        finally { Volatile.Write(ref _running, 0); }
    }

    public void Dispose() => _timer.Dispose();
}
