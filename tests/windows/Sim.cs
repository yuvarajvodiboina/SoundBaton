// A pretend desk for the real switching code (Engine, BluetoothConnect, SwitchRule): a clock that
// jumps ahead, AirPods, apps making sound on the PC, and a Mac. Hours of use run in a moment, the same
// way every time. The classes below stand in for the ones that need Windows.
namespace SoundBaton;

internal sealed class Sim
{
    public DateTime Now { get; private set; } = new(2026, 1, 5, 9, 0, 0, DateTimeKind.Utc);
    private readonly PriorityQueue<Action, (DateTime, long)> _queue = new();
    private long _n;
    private readonly SemaphoreSlim _back = new(0);
    [ThreadStatic] private static SemaphoreSlim? _mine;
    public Exception? Error;

    public void At(DateTime when, Action what) => _queue.Enqueue(what, (when, _n++));

    /// <summary>Background work: a thread of its own, but only one thing ever runs at a time.</summary>
    public void Job(DateTime when, Action work) => At(when, () =>
    {
        var go = new SemaphoreSlim(0);
        new Thread(() =>
        {
            _mine = go; go.Wait();
            try { work(); } catch (Exception ex) { Error ??= ex; }
            _back.Release();
        }, 256 * 1024) { IsBackground = true }.Start();
        go.Release(); _back.Wait();
    });

    public void Sleep(int ms)
    {
        var go = _mine ?? throw new InvalidOperationException("sleeping on the timer's thread");
        At(Now.AddMilliseconds(ms), () => { go.Release(); _back.Wait(); });
        _back.Release(); go.Wait();
    }

    public void RunFor(double seconds)
    {
        var end = Now.AddSeconds(seconds);
        while (_queue.TryPeek(out _, out var p) && p.Item1 <= end)
        {
            var what = _queue.Dequeue();
            if (p.Item1 > Now) Now = p.Item1;
            what();
            if (Error != null) throw new Exception("in background work: " + Error, Error);
        }
        Now = end;
    }

    /// <summary>The PC sleeps: time passes, nothing runs, what was due happens late.</summary>
    public void Suspend(double seconds) => Now = Now.AddSeconds(seconds);
}

internal static class Clock
{
    public static Sim? Sim;
    public static DateTime UtcNow => Sim?.Now ?? DateTime.UtcNow;
    public static void Sleep(int ms) => Sim!.Sleep(ms);
    public static void Run(Action work) => Sim!.Job(UtcNow, work);
    public static void After(int ms, Action work) => Sim!.Job(UtcNow.AddMilliseconds(ms), work);
    public static IDisposable Every(int firstMs, int ms, Action work)
    {
        var r = new Repeat();
        var sim = Sim!;
        void Go() { if (r.Off) return; work(); sim.At(sim.Now.AddMilliseconds(ms), Go); }
        sim.At(sim.Now.AddMilliseconds(firstMs), Go);
        return r;
    }
    private sealed class Repeat : IDisposable { public bool Off; public void Dispose() => Off = true; }
}

internal static class Log
{
    public static readonly List<string> Lines = new();
    public static void Write(string s) => Lines.Add($"{Clock.UtcNow:HH:mm:ss.f}  {s}");
}

internal enum Place { ClosedCase, OpenCase, Desk, Ears }
internal enum With { Nobody, Pc, Mac, Phone }

internal sealed class App
{
    public string Name = "";
    public bool Media;              // shows media controls (a video or music), so it can be paused
    public bool Playing;
    public bool Mic;                // using the microphone too: a call
    public string Output = "";      // set by hand in the app; "" = the PC's default output
    public float Level = 0.2f;
    public double On = 1e9, Off;    // sounds for On seconds, then quiet for Off, and so on
    public DateTime Since;
    public bool Audible(DateTime now) => Playing && (now - Since).TotalSeconds % (On + Off) < On;
}

/// <summary>The desk: who has the AirPods, where they are, what plays.</summary>
internal sealed class World
{
    public static World W = null!;
    public const string Pods = "airpods", Speakers = "speakers";

    public readonly Sim Sim = new();
    public readonly Engine Engine;
    public readonly Settings Settings = new() { SetupDone = true, DeviceName = "AirPods" };
    public readonly List<App> Apps = new();
    public readonly List<string> Notices = new();
    public readonly List<string> PausedOnPc = new();
    public readonly List<(DateTime At, With To)> Moves = new();
    public int Requests;                 // times the PC asked Windows to connect them

    public With Holder = With.Nobody;
    public Place Place = Place.ClosedCase;
    public short Rssi = -45;
    public bool EarDetection = true;     // off: they never say they're in your ears
    public bool PcCanConnect = true;
    public bool Bluetooth = true;
    public bool PodsAreOutput = true;    // the PC plays through them while they're connected
    public short? StrangerRssi;          // someone else's pair of the same model, being worn
    public string Output => Holder == With.Pc && PodsAreOutput ? Pods : Speakers;

    // The Mac
    public bool Mac = true, MacPlaying, MacInCall, MacObeysCalls = true;
    private string _macSent = ""; private DateTime _macSentAt;
    public string PcState = "";          // the last STATE the PC sent

    public World(Action<World>? setup = null)
    {
        if (!Settings.Folder.StartsWith(Path.GetTempPath())) throw new Exception("tests must not write to the real settings folder");
        W = this; Clock.Sim = Sim; Log.Lines.Clear(); BluetoothAudio.Reset();
        setup?.Invoke(this);
        Engine = new Engine(Settings);
        Engine.Notify += t => Notices.Add(t);
        Clock.Every(350, 1000, Broadcast);
        Clock.Every(700, 500, MacTick);
        if (Mac) Engine.Link.SetConnected(true);
        Run(3);
    }

    public World Run(double seconds) { Sim.RunFor(seconds); return this; }

    public void Move(With to)
    {
        if (Holder == to) return;
        var from = Holder;
        Holder = to; Moves.Add((Sim.Now, to));
        Log.Write($"    [AirPods: {from} -> {to}]");
        if (from == With.Mac) MacPlaying = false;   // the Mac pauses when they leave
    }

    public void Put(Place p)
    {
        Place = p;
        if (p is Place.ClosedCase or Place.OpenCase) Clock.After(400, () => Move(With.Nobody));
    }

    public App Play(string name, bool media = true, double seconds = 0, double on = 1e9, double off = 0, bool mic = false, float level = 0.2f, string output = "")
    {
        var a = Apps.FirstOrDefault(x => x.Name == name);
        if (a == null) Apps.Add(a = new App { Name = name });
        (a.Media, a.Playing, a.Since, a.On, a.Off, a.Mic, a.Level, a.Output) = (media, true, Sim.Now, on, off, mic, level, output);
        if (seconds > 0) Sim.At(Sim.Now.AddSeconds(seconds), () => { if (a.Since <= Sim.Now) { a.Playing = false; a.Mic = false; } });
        return a;
    }

    private void Broadcast()
    {
        if (!Bluetooth) return;
        if (Place != Place.ClosedCase)
        {
            bool worn = Place == Place.Ears && EarDetection;
            AirPodsBle.Current!.Hear(new PodStatus(0x2720, "AirPods Pro 3", 80, 80, null, false, false, false, worn, worn, Rssi, Sim.Now, BothInCase: Place == Place.OpenCase));
        }
        if (StrangerRssi is { } r)
            AirPodsBle.Current!.Hear(new PodStatus(0x2720, "AirPods Pro 3", 50, 50, null, false, false, false, true, true, r, Sim.Now));
    }

    // ---- the Mac, as SoundBaton behaves there ----

    private void MacTick()
    {
        if (!Mac || !Engine.Link.Connected) return;
        var s = $"STATE {(Holder == With.Mac ? 1 : 0)} -1 -1 -1 {(Holder == With.Mac && MacPlaying ? 1 : 0)} {(Holder == With.Mac && MacInCall ? 1 : 0)}";
        if (s != _macSent || (Sim.Now - _macSentAt).TotalSeconds > 10) { _macSent = s; _macSentAt = Sim.Now; Engine.Link.Receive(s); }
    }

    /// <summary>Something starts playing on the Mac.</summary>
    /// <param name="press">You press Connect there yourself.</param>
    public void PlayOnMac(bool press = false)
    {
        MacPlaying = true;
        if (Holder == With.Mac) return;
        var pc = PcState.Split(' ');
        if (!press && MacObeysCalls && pc.Length >= 7 && pc[6] == "1") { Log.Write("    [Mac: the PC is in a call, leaving them]"); return; }
        if (!press && Settings.LockTo == "pc") return;
        Clock.After(500, () =>
        {
            Engine.Link.Receive("WANT");
            Clock.Sleep(1600);
            if (Place is Place.Desk or Place.Ears) { bool was = MacPlaying; Move(With.Mac); MacPlaying = was; }
        });
    }

    /// <summary>A message from the PC.</summary>
    public void MacHears(string m)
    {
        if (m.StartsWith("STATE")) { PcState = m; return; }
        Log.Write($"    [to the Mac: {m}]");
        if (m == "WANT" && Holder == With.Mac && !MacInCall) { MacPlaying = false; Clock.After(200, () => { if (Holder == With.Mac) Move(With.Nobody); }); }
        if (m == "TAKE") Clock.After(1200, () => { if (Place is Place.Desk or Place.Ears) Move(With.Mac); });
    }

    public int MovesTo(With w) => Moves.Count(m => m.To == w);
}

// ---- stand-ins for the parts that need Windows ----

internal static partial class BluetoothAudio
{
    public static Action<string, string>? HandsFreeSeen;
    public static Func<string, string?>? HandsFreeFilterFor;
    private static World W => World.W;
    public static void Reset() { }
    public static BtAudioEndpoint? Find(string name) => new(World.Pods, "Headphones (AirPods Pro)", "AirPods Pro", "bth", false, W.Holder == With.Pc);
    public static List<BtAudioEndpoint> Parts(BtAudioEndpoint main) => [main];
    public static Dictionary<string, (int Vendor, int Product)> PairedIds() => new();
    public static void Unmute(string id) { }
    public static void SetDefault(string id) { }
    public static bool SendToAllParts(BtAudioEndpoint main, bool connect)
    {
        Log.Write($"    [Windows: {(connect ? "connect" : "disconnect")}]");
        if (connect)
        {
            W.Requests++;
            if (W.PcCanConnect && W.Bluetooth && W.Place is Place.Desk or Place.Ears) Clock.After(1100, () => { if (W.PcCanConnect && W.Place is Place.Desk or Place.Ears) W.Move(With.Pc); });
        }
        else Clock.After(150, () => { if (W.Holder == With.Pc) W.Move(With.Nobody); });
        Clock.Sleep(100);
        return true;
    }
    public static (List<string> Apps, float Overall, bool SessionsWork, string OutputId) Probe(Func<string, bool> ignored, float threshold)
    {
        var loud = Sounding().Where(a => a.Level >= threshold).ToList();
        return (loud.Select(a => a.Name).Where(n => !ignored(n)).ToList(), loud.Count == 0 ? 0 : loud.Max(a => a.Level), true, W.Output);
    }
    private static IEnumerable<App> Sounding() => W.Apps.Where(a => a.Audible(W.Sim.Now) && (a.Output == "" || a.Output == W.Output));
    public static string? CallApp() => W.Apps.FirstOrDefault(a => a.Mic && a.Playing)?.Name;
}

internal static class MediaControl
{
    private static World W => World.W;
    public static List<string> Playing() => W.Apps.Where(a => a.Media && a.Playing).Select(a => a.Name).ToList();
    public static bool PlayPauseKeyIsSafe() => !W.Apps.Any(a => a.Media) || Playing().Count > 0;
    public static List<string> PauseAll()
    {
        var l = W.Apps.Where(a => a.Media && a.Playing).ToList();
        foreach (var a in l) { a.Playing = false; W.PausedOnPc.Add(a.Name); }
        return l.Select(a => a.Name).ToList();
    }
    public static void Resume(IEnumerable<string> apps)
    {
        foreach (var a in W.Apps.Where(a => a.Media && apps.Contains(a.Name))) { a.Playing = true; a.Since = W.Sim.Now; }
    }
}

internal sealed class AirPodsBle : IDisposable
{
    public static AirPodsBle? Current;
    public short MinRssi { get; set; }
    public Func<PodStatus, bool>? IsMine { get; set; }
    public event Action<PodStatus>? StatusReceived;
    public bool Started;
    public bool IsRunning { get { if (!World.W.Bluetooth) Started = false; return Started; } }
    public string? Error => World.W.Bluetooth ? null : "RadioNotAvailable";
    public AirPodsBle() => Current = this;
    public void Start() => Started = World.W.Bluetooth;
    public void Hear(PodStatus st) { if (IsRunning) StatusReceived?.Invoke(st); }
    public void Dispose() => Started = false;
}

internal sealed class MacLink(Settings settings, Func<bool> onCallStart, Action onCallEnd, Action onWant) : IDisposable
{
    public event Action? TakeReceived, StatusChanged, Linked;
    public event Action<PeerState>? PeerStateReceived;
    public event Action<string, long>? LockReceived;
    public bool Connected { get; private set; }
    public string Status => settings.MacName;
    public bool Send(string m) { if (!Connected) return false; World.W.MacHears(m); return true; }
    public void SetConnected(bool on) { if (Connected == on) return; Connected = on; Log.Write($"    [link {(on ? "up" : "down")}]"); StatusChanged?.Invoke(); if (on) Linked?.Invoke(); }
    public bool Receive(string m)
    {
        if (!Connected) return false;
        var a = m.Split(' ');
        if (a[0] != "STATE") Log.Write($"    [from the Mac: {m}]");
        switch (a[0])
        {
            case "CALL-START": return onCallStart();
            case "CALL-END": onCallEnd(); break;
            case "WANT": onWant(); break;
            case "TAKE": TakeReceived?.Invoke(); break;
            case "LOCK": LockReceived?.Invoke(a[1], long.Parse(a[2])); break;
            case "STATE": PeerStateReceived?.Invoke(PeerState.Parse(a)); break;
        }
        return true;
    }
    public void Dispose() { }
}

internal static class Installer { public static string ExePath => "SoundBaton.exe"; }
internal static class Interop { internal static class Native { public static void SendPlayPause() { foreach (var a in World.W.Apps.Where(a => !a.Media && a.Name == "vlc")) { a.Playing = !a.Playing; World.W.PausedOnPc.Add(a.Name); } } } }
