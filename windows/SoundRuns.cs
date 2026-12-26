namespace SoundBaton;

/// <summary>
/// Which app has just started playing? Follows each app's sound on its own, so a game humming in the
/// background doesn't hide the video you start next to it. (No Windows APIs, so tests can run it.
/// mac/SoundRuns.swift follows the same rules.)
///
/// Not everything that makes a sound has "started playing":
///   a message ding is over in a moment, so an app has to keep sounding for a bit (chat apps longest,
///   something with media controls that says it's playing hardly at all);
///   a game or a playlist that goes quiet for a few seconds and carries on didn't start again. Pressing
///   play did: then the app's media controls go from paused to playing.
/// </summary>
internal sealed class SoundRuns
{
    internal sealed class Run
    {
        public required string App;
        public DateTime Start;         // when it started playing
        public DateTime Since;         // sounding since, not counting short breaths
        public DateTime Last;          // last heard
        public double Sounding;        // seconds of actual sound since then
        public bool Used;              // had its chance, or is known to be old: doesn't count any more
        public bool Pressed;           // you pressed play (seen in the media controls)
    }

    /// <summary>Silence shorter than this is part of the sound.</summary>
    public static readonly TimeSpan Breath = TimeSpan.FromSeconds(1.5);
    /// <summary>Quiet for longer than this, and the app has stopped: the next sound is a new start.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);
    /// <summary>The same while the other computer plays through the AirPods: don't cut in lightly.</summary>
    public static readonly TimeSpan QuietWhileOtherPlays = TimeSpan.FromSeconds(30);

    /// <summary>Seconds of sound a chat app needs: longer than its dings, short enough for a call to ring through.</summary>
    public const double ChatNeeds = 2.5;
    /// <summary>... and any other app that shows no media controls (games, web page sounds).</summary>
    public const double OtherNeeds = 1.2;

    private static readonly string[] Chat =
    {
        "slack", "discord", "teams", "whatsapp", "telegram", "signal", "messenger", "skype", "viber", "wechat", "weixin", "line",
        "zoom", "webex", "outlook", "olk", "hxoutlook", "hxmail", "thunderbird", "mail", "mattermost", "element", "phoneexperiencehost",
        "msedgewebview2",   // Teams, WhatsApp and Outlook play their sounds through it
    };
    public static bool IsChat(string app)
    {
        var a = app.ToLowerInvariant();
        return Chat.Any(c => a == c || a.StartsWith(c + ".") || a.StartsWith(c + "-") || a.EndsWith("-" + c) || a.StartsWith("ms-" + c)) || a.StartsWith("discord") || a.StartsWith("whatsapp");
    }

    private readonly Dictionary<string, Run> _runs = new(StringComparer.OrdinalIgnoreCase);
    private List<string>? _media;
    private DateTime _mediaStartedAt = DateTime.MinValue;

    /// <summary>What the media controls say is playing; null = not looked. Something that wasn't playing
    /// the last time and is now, you've just started.</summary>
    public void Media(DateTime now, List<string>? playing)
    {
        if (playing != null && _media != null && playing.Any(p => !_media.Contains(p))) _mediaStartedAt = now;
        _media = playing;
    }

    /// <summary>The apps making sound right now.</summary>
    public void Heard(DateTime now, IEnumerable<string> apps, bool otherIsPlaying)
    {
        foreach (var app in apps)
        {
            if (!_runs.TryGetValue(app, out var r)) { _runs[app] = New(app, now, false); continue; }
            var silent = now - r.Last;
            if (silent > Breath)
            {
                bool pressed = _mediaStartedAt > r.Last;
                if (pressed || silent > (otherIsPlaying ? QuietWhileOtherPlays : Quiet)) { _runs[app] = New(app, now, pressed); continue; }
                (r.Since, r.Sounding) = (now, 0);
            }
            else
            {
                r.Sounding += Math.Min(silent.TotalSeconds, 0.35);
                // The controls can say "playing" a moment after the sound came back.
                if (_mediaStartedAt > r.Since && _mediaStartedAt <= now && r.Start < r.Since) (r.Start, r.Used, r.Pressed) = (r.Since, false, true);
            }
            r.Last = now;
        }
        if (_runs.Count > 60)
            foreach (var old in _runs.Values.Where(r => now - r.Last > TimeSpan.FromMinutes(10)).ToList()) _runs.Remove(old.App);
    }

    private static Run New(string app, DateTime now, bool pressed) => new() { App = app, Start = now, Since = now, Last = now, Pressed = pressed };

    /// <summary>Everything that has sounded so far is old news: it doesn't bring the AirPods here.</summary>
    public void UseAll() { foreach (var r in _runs.Values) r.Used = true; }

    public bool HeardSince(DateTime when) => _runs.Values.Any(r => r.Last >= when);

    /// <summary>How long this app has to sound before it counts.</summary>
    public double Needs(string app, double mediaNeeds) =>
        IsChat(app) ? Math.Max(ChatNeeds, mediaNeeds) : _media is { Count: > 0 } ? mediaNeeds : Math.Max(OtherNeeds, mediaNeeds);

    /// <summary>The app that most recently started playing, sounds now, and has done so for long enough; null if none.</summary>
    /// <param name="after">Only what started after this counts (when the AirPods left).</param>
    public Run? Started(DateTime now, DateTime after, double mediaNeeds) =>
        _runs.Values.Where(r => r.Last == now && !r.Used && r.Start > after && r.Sounding >= Needs(r.App, mediaNeeds)).MaxBy(r => r.Start);

    /// <summary>Sound that began right after letting go is only Windows moving it to the speakers,
    /// unless you pressed play. Returns the apps it ruled out.</summary>
    public List<string> RuleOutUntil(DateTime after, DateTime settled)
    {
        var l = _runs.Values.Where(r => !r.Used && !r.Pressed && r.Start > after && r.Start <= settled).ToList();
        foreach (var r in l) r.Used = true;
        return l.Select(r => r.App).ToList();
    }
}
