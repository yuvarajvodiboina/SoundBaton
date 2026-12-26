using System.Globalization;

namespace SoundBaton;

/// <summary>
/// The brain: watches PC audio + AirPods status and decides when to connect, disconnect, pause or resume.
/// Runs on a background timer; raises events that the UI marshals to its own thread.
/// </summary>
internal sealed class Engine : IDisposable
{
    private readonly Settings _s;
    private readonly AirPodsBle _ble;
    private readonly IDisposable _timer;
    private const int TickMs = 100;

    private readonly SoundRuns _runs = new();            // which app just started playing?
    private DateTime _lastSound = DateTime.MinValue;    // last tick with sound
    private DateTime _mediaCheckAt = DateTime.MinValue;
    private DateTime _lastAttempt = DateTime.MinValue;
    private DateTime _lastEndpointCheck = DateTime.MinValue;
    private int _busy;                                    // 1 while a connect/disconnect runs
    private DateTime _lostAt = DateTime.MinValue;         // when the AirPods last left this PC
    private DateTime _settleUntil = DateTime.MinValue;    // sound starting before this came from letting go
    private DateTime _pauseCheckAt = DateTime.MinValue;
    private readonly SwitchRule _rule = new();            // are the AirPods in your ears?
    private DateTime _maybeRetryAt = DateTime.MinValue;   // after a try on weak evidence failed: not again until then
    private DateTime _failRetryAt = DateTime.MinValue;    // the same after any failed switch, longer each time ...
    private int _failsInARow;
    private DateTime _failedAt = DateTime.MinValue;       // ... unless you've put them in again since
    private DateTime _callCheckAt = DateTime.MinValue;
    private string? _pcCall;                              // app on this PC that's in a call through the AirPods
    private DateTime _waitLoggedFor = DateTime.MinValue;  // sound run we said "waiting for the AirPods" about
    private bool _outputWasAirPods;                       // this PC's sound output, last seen while connected
    private DateTime _outputLeftAt = DateTime.MaxValue;   // ... and when it stopped being the AirPods
    private DateTime _airPodsSoundAt = DateTime.MinValue; // something last played through them here
    private DateTime _bleCheckAt = Clock.UtcNow.AddSeconds(15);
    private bool _bleWasOff;
    private DateTime _lastTick = Clock.UtcNow;
    private DateTime _connectedAt = DateTime.MinValue;    // when the AirPods last came to this PC

    private int _bleCount;
    private int _bleTrusted;                               // ... of them close enough to be yours
    private short _bleBestRssi = short.MinValue;
    private DateTime _bleReportAt = Clock.UtcNow.AddMinutes(1);
    private PodStatus? _lastPods;

    public BtAudioEndpoint? Endpoint { get; private set; }
    /// <summary>
    /// The last battery levels the AirPods broadcast (they broadcast whether or not they're connected
    /// here). Null once that's over 10 minutes old: closed in the case they stop broadcasting, and old
    /// numbers would look current.
    /// </summary>
    public PodStatus? Pods => _lastPods is { } p && Clock.UtcNow - p.SeenAt < PodsStaleAfter ? p : null;
    public static readonly TimeSpan PodsStaleAfter = TimeSpan.FromMinutes(10);
    public bool Connected => Endpoint?.IsConnected == true;
    /// <summary>Playing through the AirPods on this PC in the last 2 minutes (don't restart for an update now).</summary>
    public bool ListeningNow => Connected && Clock.UtcNow - _airPodsSoundAt < TimeSpan.FromMinutes(2);

    /// <summary>This PC's sound is going to the AirPods (or was, a moment ago). When you've picked another
    /// output yourself, what plays there is none of SoundBaton's business: it's never paused.</summary>
    private bool SoundGoesToAirPods => _outputWasAirPods
        && (_outputLeftAt == DateTime.MaxValue || Clock.UtcNow - _outputLeftAt < TimeSpan.FromSeconds(2.5));

    /// <summary>The linked Mac says the AirPods are connected to it.</summary>
    private bool MacHasThem => _link.Connected && MacState is { HasAirPods: true } m && Clock.UtcNow - m.At < TimeSpan.FromSeconds(30);
    private bool MacIsPlaying => MacHasThem && MacState!.Playing;
    private bool MacInCall => MacHasThem && MacState!.InCall;

    public event Action? StateChanged;
    public event Action<string>? Notify;
    public void TestNotice() => Notify?.Invoke("Notifications work. You'll see switch and low battery notices here.");
    /// <summary>The app that last tried to take the AirPods to this PC (for "Ignore this app").</summary>
    public string LastTriggerApp { get; private set; } = "";
    private bool _failNoticeShown;

    private static readonly string[] AlwaysIgnored = { "qemu", "vmware", "virtualbox", "vboxheadless", "emulator" };

    private bool Ignored(string? app)
    {
        if (string.IsNullOrEmpty(app)) return false;
        var a = app.ToLowerInvariant();
        return AlwaysIgnored.Any(a.Contains) || _s.IgnoredApps.Any(x => string.Equals(x, a, StringComparison.OrdinalIgnoreCase));
    }

    public void SetIgnoredApps(List<string> apps)
    {
        _s.IgnoredApps = apps.Select(x => x.ToLowerInvariant()).Distinct().ToList();
        _s.Save();
        Log.Write($"Ignored apps: {(apps.Count == 0 ? "none" : string.Join(", ", _s.IgnoredApps))}");
        StateChanged?.Invoke();
    }

    public Engine(Settings settings)
    {
        _s = settings;
        BluetoothAudio.HandsFreeFilterFor = name => _s.HandsFreeFilters.TryGetValue(name, out var f) ? f : null;
        BluetoothAudio.HandsFreeSeen = (name, filter) =>
        {
            if (_s.HandsFreeFilters.TryGetValue(name, out var f) ? f == filter : filter == "") return;
            if (filter == "") _s.HandsFreeFilters.Remove(name); else _s.HandsFreeFilters[name] = filter;
            _s.Save();
            Log.Write(filter == "" ? $"'{name}': its remembered hands-free half didn't work, forgot it"
                : $"'{name}': remembered its hands-free half for the next connect ({filter})");
        };
        if (!string.IsNullOrEmpty(_s.PendingUnmute))
        {
            // 2.7.3 and older muted the speakers during a switch. If it closed (or was updated) in the
            // middle of one, give them their sound back. SoundBaton doesn't mute anything any more.
            BluetoothAudio.Unmute(_s.PendingUnmute);
            Log.Write("unmuted the speakers an older SoundBaton had muted for a switch");
            _s.PendingUnmute = ""; _s.Save();
        }
        _rule.NoEarDetection = _s.NoEarDetection;
        _ble = new AirPodsBle { MinRssi = settings.MinSignalDbm, IsMine = IsMyModel };
        _ble.StatusReceived += OnPodStatus;
        _ble.Start();
        if (_ble.Error != null) Log.Write($"Bluetooth LE unavailable: {_ble.Error}");
        _timer = Clock.Every(500, TickMs, Tick);
        _link = new MacLink(settings, OnCallStart, OnCallEnd, OnMacWants);
        _link.TakeReceived += () =>
        {
            Log.Write("The Mac sent the AirPods here");
            if (LockTo != "off") SetLock("off", "the Mac sent them");
            LastTriggerApp = "";
            RunConnect(why: "the Mac sent them");
        };
        _link.StatusChanged += () => StateChanged?.Invoke();
        _link.Linked += () => { _link.Send(string.Create(CultureInfo.InvariantCulture, $"LOCK {LockTo} {_s.LockTime}")); _sentState = ""; };
        _link.PeerStateReceived += st => { MacState = st; StateChanged?.Invoke(); };
        _link.LockReceived += (v, t) =>
        {
            if (!IsLockValue(v) || t <= _s.LockTime) return;
            _s.LockTime = t;
            if (v != LockTo) ApplyLock(v, "Mac"); else _s.Save();
        };
    }

    private readonly MacLink _link;
    public MacLink Link => _link;
    /// <summary>What the Mac last said (has the AirPods? battery it reads). Null until linked.</summary>
    public PeerState? MacState { get; private set; }
    private string _sentState = "";
    private DateTime _sentStateAt = DateTime.MinValue;
    private static readonly TimeSpan StateRepeat = TimeSpan.FromSeconds(10);

    public string? BleError => _ble.Error;

    private int _inTick;

    private void Tick()
    {
        // Until setup is finished SoundBaton only watches, it doesn't act: no switching,
        // pausing or taking the AirPods. (The Mac link still runs, so setup can link the Mac.)
        if (!_s.SetupDone) { _lastTick = Clock.UtcNow; return; }
        if (Interlocked.Exchange(ref _inTick, 1) == 1) return; // previous tick still running
        try
        {
            var now = Clock.UtcNow;

            // Turning Bluetooth off, or sleep, ends the listening for the AirPods' broadcasts: start it again.
            bool slept = now - _lastTick > TimeSpan.FromSeconds(30);
            _lastTick = now;
            if (slept || now >= _bleCheckAt)
            {
                _bleCheckAt = now.AddSeconds(15);
                bool running = _ble.IsRunning;
                if (running && _bleWasOff) Log.Write("BLE: listening for the AirPods again");
                _bleWasOff = !running;
                if (slept || !running) _ble.Start();
            }

            // Refresh the endpoint state twice a second.
            if (now - _lastEndpointCheck > TimeSpan.FromMilliseconds(500))
            {
                _lastEndpointCheck = now;
                var ep = BluetoothAudio.Find(_s.DeviceName);
                bool was = Endpoint?.IsConnected == true;
                if (ep?.IsConnected != Endpoint?.IsConnected || ep?.EndpointId != Endpoint?.EndpointId)
                {
                    Endpoint = ep;
                    Log.Write($"device state: {ep?.ToString() ?? "not found"}");
                    if (!was && ep?.IsConnected == true) _connectedAt = now;
                    // Connected: note its hands-free half while Windows lists it (it comes up a moment after stereo).
                    if (ep is { IsConnected: true } up)
                        Clock.After(4000, () => { try { BluetoothAudio.Parts(up); } catch (Exception ex) { Log.Write($"hands-free lookup: {ex.Message}"); } });
                    if (was && ep?.IsConnected != true)
                    {
                        // AirPods left this PC (another device took them, or they went in the case).
                        _lostAt = now;
                        _lockRetryAt = now + TimeSpan.FromSeconds(1.5);
                        // (Skipped when we already paused on purpose: for a call, or because the Mac asked;
                        // and when the sound was going to another output anyway.)
                        if (_s.PauseWhenTakenAway && SoundGoesToAirPods && !_inCall && now > _skipPauseCheckUntil)
                            _pauseCheckAt = now + TimeSpan.FromMilliseconds(900);
                    }
                    StateChanged?.Invoke();
                }
                Endpoint = ep;
            }

            if (now >= _bleReportAt)
            {
                _bleReportAt = now.AddMinutes(1);
                Log.Write(_ble.Error != null ? $"BLE: unavailable ({_ble.Error})"
                    : $"BLE: {_bleCount} AirPods broadcasts in the last minute{(_bleCount > 0 ? $", strongest {_bleBestRssi} dBm, {_bleTrusted} close enough to be yours" : "")}");
                _bleCount = 0; _bleTrusted = 0; _bleBestRssi = short.MinValue;
            }

            // Which apps are making sound? Windows system sounds (notification dings) don't count, nor do
            // ignored apps: an emulator's constant stream would hide what starts next to it.
            var (apps, overall, sessionsWork, output) = BluetoothAudio.Probe(Ignored, _s.SoundThreshold);
            if (!sessionsWork && overall >= _s.SoundThreshold) apps.Add("PC");
            bool sound = apps.Count > 0;
            if (sound) _lastSound = now;
            if (Connected) _runs.Media(now, null);
            else if (now >= _mediaCheckAt && (sound || _runs.HeardSince(now.AddSeconds(-60))))
            {
                _mediaCheckAt = now.AddMilliseconds(250);
                _runs.Media(now, MediaControl.Playing());
            }
            _runs.Heard(now, apps, MacIsPlaying);
            if (Connected && output.Length > 0)
            {
                if (output == Endpoint!.EndpointId)
                {
                    _outputWasAirPods = true;
                    _outputLeftAt = DateTime.MaxValue;
                    if (sound) { _airPodsSoundAt = now; _rule.PlayingHere(now); }
                }
                // (The clock, not "now": Windows' sound can stall for seconds while the AirPods leave.)
                else if (_outputLeftAt == DateTime.MaxValue) _outputLeftAt = Clock.UtcNow;
            }
            if (_rule.NoEarDetection != _s.NoEarDetection)
            {
                _s.NoEarDetection = _rule.NoEarDetection; _s.Save();
                Log.Write(_s.NoEarDetection ? "the AirPods never say they're in your ears (Automatic Ear Detection is off?) -> out of the case is enough from now on"
                    : "the AirPods say when they're in your ears again");
            }

            // In a call with them on this PC? The Mac then leaves them here, whatever starts playing there.
            if (now >= _callCheckAt)
            {
                _callCheckAt = now.AddSeconds(1);
                var call = Connected && SoundGoesToAirPods ? BluetoothAudio.CallApp() : null;
                if (call != _pcCall) Log.Write(call != null ? $"{call} is in a call through the AirPods" : "call through the AirPods over");
                _pcCall = call;
            }
            // The call's end can't reach this PC while the link is down (the Mac went to sleep): don't wait for it for ever.
            if (_link.Connected) _linkSeenAt = now;
            else if (_inCall && now - _linkSeenAt > TimeSpan.FromMinutes(5))
            {
                Log.Write("the Mac has been gone for 5 minutes -> not waiting for its call to end");
                _inCall = _callHandoff = false;
                _runs.UseAll();
            }

            // Like Apple's switching: when the AirPods leave, stop the PC blasting out of its speakers.
            if (_pauseCheckAt != DateTime.MinValue && now >= _pauseCheckAt)
            {
                _pauseCheckAt = DateTime.MinValue;
                if (!Connected && !_inCall && now > _skipPauseCheckUntil)
                {
                    bool wasSounding = sound;
                    Clock.Run(() =>
                    {
                        var paused = MediaControl.PauseAll();
                        if (paused.Count > 0)
                            Log.Write($"AirPods moved to another device while playing -> paused {string.Join(", ", paused)}");
                        else if (wasSounding && MediaControl.PlayPauseKeyIsSafe())
                        {
                            Log.Write("AirPods moved to another device while playing -> Play/Pause key");
                            Interop.Native.SendPlayPause();
                        }
                    });
                }
            }

            // Tell the Mac where the AirPods are and the battery we see: when it changes, and again
            // every 10 s so its view never goes stale.
            if (_link.Connected)
            {
                var p = _lastPods != null && now - _lastPods.SeenAt < TimeSpan.FromMinutes(3) ? _lastPods : null;
                bool playingHere = Connected && now - _airPodsSoundAt < TimeSpan.FromSeconds(4);
                // Invariant: some regional settings write -1 with a Unicode minus sign.
                var state = string.Create(CultureInfo.InvariantCulture, $"STATE {(Connected ? 1 : 0)} {p?.Left ?? -1} {p?.Right ?? -1} {p?.Case ?? -1} {(playingHere ? 1 : 0)} {(_pcCall != null ? 1 : 0)}");
                if ((state != _sentState || now - _sentStateAt > StateRepeat) && _link.Send(state)) { _sentState = state; _sentStateAt = now; }
            }

            if (Volatile.Read(ref _busy) == 1) return;

            // Lock: the locked computer keeps them; the other one never holds them (calls excepted).
            if (!_inCall && LockTo == "pc" && !Connected && Endpoint != null && now >= _lockRetryAt
                && _rule.Decide(now, _ble.Error == null, MacHasThem, needWorn: false) != Take.No)   // not while they sit in the case
            {
                _lockRetryAt = now + TimeSpan.FromSeconds(30);   // (longer when it fails: see RunConnect)
                Log.Write("Locked to this PC -> taking the AirPods back");
                RunConnect(auto: true, forLock: true, why: "kept on this PC");
                return;
            }
            if (!_inCall && LockTo == "mac" && Connected)
            {
                Log.Write("Locked to the Mac -> letting go");
                RunDisconnect();
                return;
            }

            if (!Connected && !_inCall && LockTo != "mac")
            {
                // "Whoever starts playing last wins": only an app that started AFTER the AirPods left this
                // PC brings them back, and only once. This prevents ping-pong when two computers play at
                // the same time.
                foreach (var a in _runs.RuleOutUntil(_lostAt, _settleUntil))
                    Log.Write($"{a} sounds right after letting go -> ignored, not taking the AirPods back");
                if (_s.AutoSwitch && Endpoint != null
                    && (now - _lastAttempt > TimeSpan.FromSeconds(_s.CooldownSeconds) || _rule.PutInAt > _lastAttempt)
                    && _runs.Started(now, _lostAt, _s.SwitchDelaySeconds) is { } run)
                {
                    // Only the AirPods decide: in your ears, they get this PC's sound. Otherwise it stays
                    // wherever you have it (speakers, a monitor, another headset), and nothing is touched.
                    var take = _rule.Decide(now, _ble.Error == null, MacHasThem, macPlaying: MacIsPlaying);
                    if (take == Take.Maybe && now < _maybeRetryAt) take = Take.No;
                    if (now < _failRetryAt && _rule.PutInAt < _failedAt && !(MacHasThem && _failsInARow < 3)) take = Take.No;
                    var age = now - run.Start;
                    bool late = age > TimeSpan.FromSeconds(3 + _runs.Needs(run.App, _s.SwitchDelaySeconds));
                    if (take != Take.No && MacInCall)
                    {
                        run.Used = true;
                        Log.Write($"{run.App} started playing, but the Mac is in a call with the AirPods -> leaving them there");
                    }
                    else if (take != Take.No && late && MacIsPlaying)
                    {
                        run.Used = true;
                        Log.Write($"{run.App} was playing before you put the AirPods in, and the Mac is using them -> leaving them there");
                    }
                    else if (take != Take.No)
                    {
                        _runs.UseAll();
                        LastTriggerApp = run.App;
                        Log.Write($"{run.App} started playing -> switching AirPods to this PC{(take == Take.Maybe ? " (not sure they're in reach)" : "")}");
                        RunConnect(auto: true, why: $"{run.App} started playing", sure: take == Take.Yes);
                    }
                    // Too long ago to count as "just started". (A chat app that dinged a while back can still ring now.)
                    else if (now - (SoundRuns.IsChat(run.App) ? run.Since : run.Start) > SwitchRule.PutInWindow) run.Used = true;
                    else if (_waitLoggedFor != run.Start)
                    {
                        _waitLoggedFor = run.Start;   // once per start
                        Log.Write($"{run.App} playing, {(now < _failRetryAt ? "the last try failed a moment ago" : _rule.WhyNot(now))} -> leaving the sound where it is");
                    }
                }
            }
            // (Not while locked to this PC, or the lock would take them straight back every few
            // minutes; and not during a call, when they're with the Mac/iPhone anyway.)
            else if (Connected && !_inCall && _pcCall == null && LockTo != "pc"
                     && _s.IdleDisconnectMinutes > 0
                     && now - _connectedAt > TimeSpan.FromMinutes(_s.IdleDisconnectMinutes)
                     && now - _airPodsSoundAt > TimeSpan.FromMinutes(_s.IdleDisconnectMinutes)
                     && now - _lastAttempt > TimeSpan.FromMinutes(_s.IdleDisconnectMinutes))
            {
                _lastAttempt = now;
                Log.Write("PC silent for a while -> releasing AirPods");
                RunDisconnect();
            }
        }
        catch (Exception ex) { Log.Write($"tick error: {ex}"); }
        finally { Volatile.Write(ref _inTick, 0); }
    }

    private DateTime _linkSeenAt = Clock.UtcNow;

    /// <param name="forLock">Taking them back because of "Keep AirPods on this PC": stops if that's turned off meanwhile.</param>
    /// <param name="sure">The AirPods are known to be out and yours, so a failure is worth a notice.</param>
    public void RunConnect(bool auto = false, bool forLock = false, string why = "", bool sure = true)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) { Log.Write($"connect ({why}) skipped: already busy"); return; }
        if (why != "") Log.Write($"connecting the AirPods: {why}");
        _lastAttempt = Clock.UtcNow;
        _macWants = false;
        bool fromMac = MacHasThem;
        StateChanged?.Invoke();
        Clock.Run(() =>
        {
            var started = Clock.UtcNow;
            try
            {
                // Ask the Mac to pause and let go first, so Windows doesn't have to fight for them.
                if (_link?.Send("WANT") == true) { Log.Write("asked the Mac to let go"); Clock.Sleep(400); }
                // Stop trying when you turn the lock off, or start playing on the Mac meanwhile (last to play wins).
                // An iPhone call that comes in now goes first.
                bool KeepGoing() => (!forLock || LockTo == "pc") && !(auto && (_inCall || !forLock && _macWants));
                // Requests at 0, 10 and 20 s, then 8 s more for a late finish.
                bool ok = BluetoothAudio.ConnectAndWait(_s.DeviceName, TimeSpan.FromSeconds(24), _s.MakeDefault, KeepGoing);
                if (ok && KeepGoing())
                {
                    ConnectProblem = "";
                    _failNoticeShown = false;
                    (_failsInARow, _failRetryAt) = (0, DateTime.MinValue);
                    _maybeRetryAt = DateTime.MinValue;
                    _lastAttempt = DateTime.MinValue;        // it worked: if the Mac takes them and you play here again, no wait
                    Log.Write($"connected in {(Clock.UtcNow - started).TotalSeconds:F1} s");
                    if (auto && _s.SwitchNotices) Notify?.Invoke($"AirPods switched to this PC{(string.IsNullOrEmpty(LastTriggerApp) ? "" : $" for {LinkText.AppName(LastTriggerApp)}")}.");
                    return;
                }
                if (!KeepGoing())
                {
                    // You changed your mind, or a call came in: no failure notice. What was asked of
                    // Windows can still come through a moment later, so let go again if it does.
                    LetGoIfItStillConnects();
                    return;
                }
                var now = Clock.UtcNow;
                if (auto && !forLock)
                {
                    // In their case with someone else's pair nearby, or busy elsewhere: the next sound
                    // would fail the same way, so wait longer each time. Putting them in starts over.
                    _failedAt = now;
                    _failRetryAt = now.AddMinutes(++_failsInARow switch { 1 => 1, 2 => 5, _ => 15 });
                }
                if (fromMac && !forLock)
                {
                    // Give them back, and don't interrupt the Mac again for what has been playing here since.
                    _runs.UseAll();
                    if (_link?.Send("TAKE") == true) Log.Write("couldn't connect them here -> the Mac takes them back");
                }
                _lastAttempt = now;                          // the wait before the next try starts now
                if (forLock) _lockRetryAt = now.AddMinutes(2);
                if (!sure) _maybeRetryAt = now.AddMinutes(10);
                if (!auto)
                {
                    ConnectProblem = "Couldn't connect. Take them out of the case and try again.";
                    _connectProblemAt = now;
                    Notify?.Invoke("Couldn't connect. Make sure the AirPods are out of the case, and try again.");
                }
                else if (sure && !forLock && _s.SwitchNotices && !_failNoticeShown)
                {
                    // Once, until a switch works again: every sound would fail the same way.
                    _failNoticeShown = true;
                    Notify?.Invoke("Couldn't switch the AirPods to this PC. Another device may be using them.");
                }
            }
            catch (Exception ex) { Log.Write($"connect error: {ex}"); }
            finally
            {
                _lastEndpointCheck = DateTime.MinValue;
                Volatile.Write(ref _busy, 0);
                StateChanged?.Invoke();
            }
        });
    }

    /// <summary>After giving up on a connect: up to 5 s for it to come through anyway.</summary>
    private void LetGoIfItStillConnects()
    {
        for (int i = 0; i < 25; i++)
        {
            if (BluetoothAudio.Find(_s.DeviceName)?.IsConnected == true)
            {
                Log.Write("connected after all, but they're wanted elsewhere -> letting go");
                _skipPauseCheckUntil = Clock.UtcNow.AddSeconds(5);
                BluetoothAudio.Disconnect(_s.DeviceName);
                SettleAfterRelease();
                return;
            }
            Clock.Sleep(200);
        }
    }

    private volatile bool _macWants;         // the Mac asked for the AirPods while we were still connecting them

    public bool Busy => Volatile.Read(ref _busy) == 1;

    /// <summary>Why the last connect you asked for failed, for the Home page (notifications can be hidden). Cleared once connected.</summary>
    public string ConnectProblem { get; private set; } = "";
    private DateTime _connectProblemAt;
    public string RecentConnectProblem => Clock.UtcNow - _connectProblemAt < TimeSpan.FromMinutes(2) ? ConnectProblem : "";

    public void RunDisconnect()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        _lastAttempt = Clock.UtcNow;
        StateChanged?.Invoke();
        Clock.Run(() =>
        {
            try { BluetoothAudio.Disconnect(_s.DeviceName); }
            catch (Exception ex) { Log.Write($"disconnect error: {ex}"); }
            finally
            {
                Clock.Sleep(500);
                SettleAfterRelease();
                _lastEndpointCheck = DateTime.MinValue;
                Volatile.Write(ref _busy, 0);
                StateChanged?.Invoke();
            }
        });
    }

    /// <summary>Hand the AirPods to the Mac: let go here, then tell the Mac to connect them.</summary>
    public void SendToMac()
    {
        if (!Connected || !_link.Connected) return;
        if (LockTo != "off") SetLock("off", "Send to Mac");
        Log.Write("You sent the AirPods to the Mac");
        _runs.UseAll();                         // the sound playing now must not pull them back
        _skipPauseCheckUntil = Clock.UtcNow + TimeSpan.FromSeconds(5);
        if (SoundGoesToAirPods) Clock.Run(() => { try { MediaControl.PauseAll(); } catch { } });
        RunDisconnect();
        Clock.After(700, () => _link.Send("TAKE"));
    }

    /// <summary>The shortcut: send them over when they're here and the Mac is linked; otherwise connect or disconnect.</summary>
    public void HotkeySwitch()
    {
        Log.Write($"Ctrl+Alt+A: {(Connected && _link.Connected ? "sending them to the Mac" : Connected ? "disconnecting" : "connecting")}");
        if (Connected && _link.Connected) SendToMac(); else Toggle(null);
    }

    public bool CanSendToMac => Connected && _link.Connected;

    /// <param name="how">What you used, for the log (null: already logged).</param>
    public void Toggle(string? how = "Connect button")
    {
        // Doing it by hand beats the lock (otherwise the lock would undo it a moment later).
        if (LockTo != "off") SetLock("off", how ?? "Ctrl+Alt+A");
        if (how != null) Log.Write($"{how}: {(Connected ? "disconnecting" : "connecting")}");
        if (Connected) RunDisconnect(); else RunConnect();
    }

    // ---- Lock ----

    private DateTime _lockRetryAt = DateTime.MinValue;
    public string LockTo => IsLockValue(_s.LockTo) ? _s.LockTo : "off";
    private static bool IsLockValue(string v) => v is "off" or "pc" or "mac";
    private static string LockName(string v) => v == "pc" ? "this PC" : v == "mac" ? "the Mac" : "automatic";

    /// <summary>You picked a lock here: save it, tell the Mac, act on it now.</summary>
    /// <param name="how">What set it, for the log.</param>
    public void SetLock(string v, string how)
    {
        if (!IsLockValue(v) || v == LockTo) return;
        _s.LockTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        ApplyLock(v, $"here, {how}");
        _link?.Send(string.Create(CultureInfo.InvariantCulture, $"LOCK {v} {_s.LockTime}"));
    }

    private void ApplyLock(string v, string from)
    {
        _s.LockTo = v;
        _s.Save();
        _lockRetryAt = DateTime.MinValue;   // act on it at the next tick
        // Sound already playing doesn't move them when the lock changes: turning it off leaves
        // the AirPods where they are until something new starts playing.
        _runs.UseAll();
        Log.Write($"Lock: {(v == "off" ? "off (automatic switching)" : $"AirPods stay on {LockName(v)}")} (set on {from})");
        StateChanged?.Invoke();
    }

    private DateTime _modelsAt = DateTime.MinValue;
    private HashSet<ushort> _myModels = new();

    /// <summary>
    /// The broadcast model IDs of YOUR paired AirPods (from their Plug and Play product ID, which is
    /// the broadcast ID byte-swapped: PID 0x2027 = model 0x2720). Empty = unknown, accept any.
    /// </summary>
    private HashSet<ushort> MyModels()
    {
        if (Clock.UtcNow - _modelsAt < TimeSpan.FromMinutes(2)) return _myModels;
        _modelsAt = Clock.UtcNow;
        var set = new HashSet<ushort>();
        try
        {
            foreach (var (name, id) in BluetoothAudio.PairedIds())
                if (id.Vendor == 0x004C && name.Contains(_s.DeviceName, StringComparison.OrdinalIgnoreCase))
                    set.Add((ushort)(((id.Product & 0xFF) << 8) | (id.Product >> 8)));
        }
        catch { }
        _myModels = set;
        return set;
    }

    // ---- Low battery ----
    private readonly Dictionary<string, bool> _lowWarned = new();

    private void CheckLowBattery(PodStatus st)
    {
        if (!_s.LowBatteryAlert || !_s.SetupDone) return;
        foreach (var (name, level, charging) in new[] { ("Left AirPod", st.Left, st.LeftCharging), ("Right AirPod", st.Right, st.RightCharging) })
        {
            if (level is not int v) continue;
            bool warned = _lowWarned.TryGetValue(name, out var w) && w;
            if (!warned && v <= 10 && !charging)
            {
                _lowWarned[name] = true;
                Log.Write($"{name} battery low ({v}%)");
                Notify?.Invoke($"{name} battery is low ({v}%).");
            }
            else if (warned && (v >= 20 || charging)) _lowWarned[name] = false;
        }
    }

    /// <summary>False for someone else's AirPods nearby when they're a different model from yours.</summary>
    private bool IsMyModel(PodStatus st)
    {
        var mine = MyModels();
        return mine.Count == 0 || mine.Contains(st.ModelId);
    }

    private void OnPodStatus(PodStatus st)
    {
        _bleCount++;
        _rule.Seen(st);
        if (st.Rssi > _bleBestRssi) _bleBestRssi = st.Rssi;
        // Same model but a weak signal: probably someone else's AirPods. Their battery isn't yours.
        if (!st.Trusted) return;
        _bleTrusted++;
        _lastPods = st;
        if (Connected) CheckLowBattery(st);

        StateChanged?.Invoke();
    }

    // ---- iPhone calls (signalled by SoundBaton on the Mac) ----

    private volatile bool _inCall;
    private bool _callHandoff;                 // we gave the AirPods up for this call
    private List<string> _callPaused = new();  // apps we paused for the call

    /// <summary>iPhone call started: if this PC has the AirPods, pause and let them go so the
    /// Mac/iPhone can take the call. Returns true if we handed them over.</summary>
    private bool OnCallStart()
    {
        _inCall = true;
        if (!_s.CallHandoff || !Connected || _pcCall != null)
        {
            if (Connected && _pcCall != null) Log.Write($"iPhone call, but {_pcCall} is in a call here -> keeping the AirPods");
            _callHandoff = false; return false;
        }
        _callHandoff = true;
        _runs.UseAll();               // the paused audio must not pull them back
        bool pause = SoundGoesToAirPods;
        // Answer the Mac at once; pause and disconnect in the background. If a connect or disconnect
        // is still running, let it finish first (up to 25 s), so the two never overlap and the
        // other one's "done" can't clear the busy flag in the middle of this.
        Clock.Run(() =>
        {
            for (int i = 0; i < 250 && Interlocked.CompareExchange(ref _busy, 1, 0) != 0; i++) Clock.Sleep(100);
            try
            {
                _callPaused = pause ? MediaControl.PauseAll() : new List<string>();
                Log.Write(_callPaused.Count > 0 ? $"call: paused {string.Join(", ", _callPaused)}, handing AirPods to the Mac" : "call: handing AirPods to the Mac");
                BluetoothAudio.Disconnect(_s.DeviceName);
            }
            catch (Exception ex) { Log.Write($"call disconnect: {ex.Message}"); }
            finally
            {
                _lastEndpointCheck = DateTime.MinValue;
                Volatile.Write(ref _busy, 0);
            }
        });
        return true;
    }

    /// <summary>Call over: take the AirPods back and resume what was playing.</summary>
    private void OnCallEnd()
    {
        // (The Mac also says this each time it links while there's no call.)
        if (_inCall) { Log.Write("Mac: iPhone call ended"); _runs.UseAll(); }   // sound around the call isn't "started playing"
        _inCall = false;
        if (!_callHandoff) return;
        _callHandoff = false;
        if (MacInCall || _rule.Decide(Clock.UtcNow, _ble.Error == null, MacHasThem, needWorn: false) == Take.No)
        {
            Log.Write(MacInCall ? "call over, but the Mac is in another one -> leaving the AirPods there" : "call over, the AirPods are put away -> not taking them back");
            return;
        }
        _skipPauseCheckUntil = Clock.UtcNow.AddSeconds(5);
        _lockRetryAt = Clock.UtcNow.AddSeconds(30);   // the call-end reconnect below does it
        Clock.Run(() =>
        {
            // Wait for the call-start work to finish (it normally has long ago).
            for (int i = 0; i < 50 && Volatile.Read(ref _busy) == 1; i++) Clock.Sleep(100);
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            var apps = _callPaused; _callPaused = new();
            _macWants = false;
            StateChanged?.Invoke();
            try
            {
                var started = Clock.UtcNow;
                // Not if you play something on the Mac meanwhile, keep them there, or get another call.
                bool KeepGoing() => !_macWants && !_inCall && LockTo != "mac";
                bool ok = BluetoothAudio.ConnectAndWait(_s.DeviceName, TimeSpan.FromSeconds(25), _s.MakeDefault, KeepGoing);
                if (!KeepGoing()) { LetGoIfItStillConnects(); return; }
                Log.Write(ok ? $"call over: AirPods back on this PC in {(Clock.UtcNow - started).TotalSeconds:F1} s" : "call over: couldn't get the AirPods back");
                if (ok && apps.Count > 0)
                {
                    Clock.Sleep(800);  // let the audio route settle before playing
                    MediaControl.Resume(apps);
                    Log.Write($"call over: resumed {string.Join(", ", apps)}");
                }
            }
            catch (Exception ex) { Log.Write($"call over: {ex.Message}"); }
            finally
            {
                _lastAttempt = Clock.UtcNow;
                _lastEndpointCheck = DateTime.MinValue;
                Volatile.Write(ref _busy, 0);
                StateChanged?.Invoke();
            }
        });
    }

    private DateTime _skipPauseCheckUntil = DateTime.MinValue;

    /// <summary>The Mac started playing and is about to connect: pause here and let go at once.</summary>
    private void OnMacWants()
    {
        string? why = _inCall ? "in an iPhone call" : LockTo == "pc" ? "kept on this PC" : !Connected ? "not connected here, nothing to release"
            : Volatile.Read(ref _busy) == 1 ? "busy connecting or disconnecting" : null;
        if (!Connected) _macWants = true;   // a connect still running here gives way
        if (why != null) { Log.Write($"Mac wants the AirPods -> {why}"); return; }
        _skipPauseCheckUntil = Clock.UtcNow.AddSeconds(5);   // we pause here ourselves
        _runs.UseAll();
        bool pause = _s.PauseWhenTakenAway && SoundGoesToAirPods;
        bool sounding = Clock.UtcNow - _lastSound < TimeSpan.FromSeconds(1);
        Clock.Run(() =>
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                var paused = pause ? MediaControl.PauseAll() : new List<string>();
                bool key = pause && paused.Count == 0 && sounding && MediaControl.PlayPauseKeyIsSafe();
                if (key) Interop.Native.SendPlayPause();
                Log.Write($"Mac wants the AirPods -> {(paused.Count > 0 ? $"paused {string.Join(", ", paused)}, " : key ? "Play/Pause key, " : "")}letting go");
                BluetoothAudio.Disconnect(_s.DeviceName);
            }
            catch (Exception ex) { Log.Write($"release: {ex.Message}"); }
            finally
            {
                Clock.Sleep(300);
                SettleAfterRelease();
                _lastEndpointCheck = DateTime.MinValue;
                Volatile.Write(ref _busy, 0);
                StateChanged?.Invoke();
            }
        });
    }

    /// <summary>
    /// Letting go can stall Windows' sound for a while (its disconnect call took 10 s); when it
    /// comes back it looks like sound that just started, and the PC took the AirPods straight back
    /// from the Mac. Sound that starts within 8 s of the disconnect calls returning doesn't count.
    /// </summary>
    private void SettleAfterRelease() => _settleUntil = Clock.UtcNow + TimeSpan.FromSeconds(8);

    public string MacLinkStatus => _link.Status;

    public void Dispose()
    {
        _timer.Dispose();
        _ble.Dispose();
        _link?.Dispose();
    }
}
