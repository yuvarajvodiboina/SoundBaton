using Windows.Media.Control;

namespace SoundBaton;

/// <summary>
/// Pauses and resumes media through Windows' own media controls (the same ones the volume flyout
/// uses: Chrome/Edge/YouTube, Spotify, Media Player, …). Unlike the Play/Pause key, "pause" and
/// "play" here are not toggles, so they can never start something that was already stopped.
/// </summary>
internal static class MediaControl
{
    private static GlobalSystemMediaTransportControlsSessionManager? _mgr;
    private static readonly object Lock = new();

    private static GlobalSystemMediaTransportControlsSessionManager? Manager()
    {
        lock (Lock)
        {
            if (_mgr != null) return _mgr;
            try { _mgr = GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().GetAwaiter().GetResult(); }
            catch (Exception ex) { Log.Write($"media controls unavailable: {ex.Message}"); }
            return _mgr;
        }
    }

    private static IReadOnlyList<GlobalSystemMediaTransportControlsSession> Sessions()
    {
        try { return Manager()?.GetSessions() ?? (IReadOnlyList<GlobalSystemMediaTransportControlsSession>)Array.Empty<GlobalSystemMediaTransportControlsSession>(); }
        catch { return Array.Empty<GlobalSystemMediaTransportControlsSession>(); }
    }

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession s)
    {
        try { return s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
        catch { return false; }
    }

    /// <summary>
    /// Whether the Play/Pause key can only pause: no app shows media controls (the key goes to the app
    /// making the sound), or one is playing. If every app with media is paused, the key would START
    /// one, e.g. resume a paused Spotify while a game is the thing making sound.
    /// </summary>
    public static bool PlayPauseKeyIsSafe()
    {
        var s = Sessions();
        return s.Count == 0 || s.Any(IsPlaying);
    }

    /// <summary>The apps that report they're playing (or just loading the next song).</summary>
    public static List<string> Playing()
    {
        var list = new List<string>();
        foreach (var s in Sessions())
        {
            try
            {
                if (s.GetPlaybackInfo()?.PlaybackStatus is GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                    or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing) list.Add(s.SourceAppUserModelId);
            }
            catch { }
        }
        return list;
    }

    /// <summary>Pauses every app that is playing. Returns the apps it paused (to resume them later).</summary>
    public static List<string> PauseAll()
    {
        var paused = new List<string>();
        foreach (var s in Sessions())
        {
            if (!IsPlaying(s)) continue;
            try
            {
                if (s.TryPauseAsync().AsTask().GetAwaiter().GetResult()) paused.Add(s.SourceAppUserModelId);
            }
            catch (Exception ex) { Log.Write($"pause {s.SourceAppUserModelId}: {ex.Message}"); }
        }
        return paused;
    }

    /// <summary>Resumes the given apps if they are still paused.</summary>
    public static void Resume(IEnumerable<string> apps)
    {
        var want = new HashSet<string>(apps, StringComparer.OrdinalIgnoreCase);
        foreach (var s in Sessions())
        {
            if (!want.Contains(s.SourceAppUserModelId)) continue;
            try
            {
                if (s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused)
                    s.TryPlayAsync().AsTask().GetAwaiter().GetResult();
            }
            catch (Exception ex) { Log.Write($"resume {s.SourceAppUserModelId}: {ex.Message}"); }
        }
    }

    /// <summary>"chrome.exe: Playing, Spotify.exe: Paused" — for the Run check.</summary>
    public static string Describe()
    {
        var list = Sessions().Select(s =>
        {
            string st;
            try { st = s.GetPlaybackInfo()?.PlaybackStatus.ToString() ?? "?"; } catch { st = "?"; }
            return $"{s.SourceAppUserModelId}: {st}";
        }).ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list);
    }
}
