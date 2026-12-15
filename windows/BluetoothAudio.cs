using System.Runtime.InteropServices;
using SoundBaton.Interop;

namespace SoundBaton;

/// <summary>A Windows audio output endpoint that belongs to a Bluetooth headset.</summary>
internal sealed record BtAudioEndpoint(
    string EndpointId,   // MMDevice id of the render endpoint
    string Name,         // e.g. "Headphones (Alex's AirPods Pro)"
    string DeviceName,   // e.g. "Alex's AirPods Pro"
    string FilterId,     // KS filter the endpoint is wired to (the Bluetooth driver)
    bool IsHandsFree,    // true for the low-quality "Hands-Free" (HFP) endpoint
    bool IsConnected)    // endpoint state == ACTIVE
{
    public override string ToString() => $"{Name} [{(IsConnected ? "connected" : "disconnected")}{(IsHandsFree ? ", hands-free" : "")}]";
}

/// <summary>
/// Bluetooth audio control through the Core Audio + Kernel Streaming APIs.
/// Connecting works by asking the Bluetooth audio driver for a "one-shot reconnect"
/// (KSPROPSETID_BtAudio / KSPROPERTY_ONESHOT_RECONNECT), the same request Windows' own
/// Sound settings "Connect" button sends.
/// All methods create their own COM objects, so they are safe to call from any thread.
/// </summary>
internal static class BluetoothAudio
{
    private static readonly Guid IID_IDeviceTopology = typeof(IDeviceTopology).GUID;
    private static readonly Guid IID_IKsControl = typeof(IKsControl).GUID;
    private static readonly Guid IID_IAudioMeterInformation = typeof(IAudioMeterInformation).GUID;
    private static readonly Guid IID_IAudioSessionManager2 = typeof(IAudioSessionManager2).GUID;
    private static readonly Guid IID_IAudioEndpointVolume = typeof(IAudioEndpointVolume).GUID;
    private static readonly Dictionary<uint, string> ProcessNames = new();

    private static readonly Guid KSPROPSETID_BtAudio = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
    private const uint KSPROPERTY_ONESHOT_RECONNECT = 0;
    private const uint KSPROPERTY_ONESHOT_DISCONNECT = 1;
    private const uint KSPROPERTY_TYPE_GET = 0x1;

    private static PropertyKey PKEY_Device_FriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
    private static PropertyKey PKEY_DeviceInterface_FriendlyName = new(new Guid("026E516E-B814-414B-83CD-856D6FEF4822"), 2);
    private static PropertyKey PKEY_Device_Desc = new(new Guid("B3F8FA53-0004-438E-9003-51A46E139BFC"), 6);

    private static IMMDeviceEnumerator NewEnumerator() => (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

    /// <summary>All Bluetooth audio output endpoints Windows knows about (connected or not).</summary>
    /// <summary>The one of <paramref name="names"/> that SoundBaton manages for this setting: the exact
    /// name if there is one, else the first that contains it (same rule as <see cref="Find"/>).</summary>
    public static string? Managed(IEnumerable<string> names, string setting) =>
        names.FirstOrDefault(n => n.Equals(setting, StringComparison.OrdinalIgnoreCase))
        ?? names.FirstOrDefault(n => n.Contains(setting, StringComparison.OrdinalIgnoreCase));

    /// <summary>Names of the paired AirPods (every generation). Not Beats, not other brands.</summary>
    public static List<string> ListAirPods()
    {
        var ids = PairedIds();
        return ListEndpoints().Select(e => e.DeviceName)
            .Where(n => IsAirPods(n, ids.TryGetValue(n, out var v) ? v : null))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly Dictionary<int, string> AirPodsModels = new()
    {
        [0x2002] = "AirPods (1st generation)", [0x200F] = "AirPods (2nd generation)", [0x2013] = "AirPods (3rd generation)",
        [0x2019] = "AirPods 4", [0x201B] = "AirPods 4 (ANC)",
        [0x200E] = "AirPods Pro", [0x2014] = "AirPods Pro 2", [0x2024] = "AirPods Pro 2 (USB-C)", [0x2027] = "AirPods Pro 3",
        [0x200A] = "AirPods Max", [0x201F] = "AirPods Max (USB-C)",
    };
    /// <summary>Apple-made but not AirPods (Beats): always refused.</summary>
    private static readonly HashSet<int> NotAirPods = new()
        { 0x2003, 0x2005, 0x2006, 0x2009, 0x200B, 0x200C, 0x200D, 0x2010, 0x2011, 0x2012, 0x2016, 0x2017, 0x201D, 0x2025, 0x2026 };

    /// <summary>Apple's vendor ID plus an AirPods product ID. A future generation we don't know yet still
    /// has Apple's ID and "AirPods" in its name. Without IDs, fall back to the name.</summary>
    public static bool IsAirPods(string name, (int Vendor, int Product)? ids)
    {
        bool named = name.Contains("AirPods", StringComparison.OrdinalIgnoreCase);
        if (ids is not { } v) return named && !name.Contains("Beats", StringComparison.OrdinalIgnoreCase);
        if (v.Vendor != 0x004C) return false;
        if (AirPodsModels.ContainsKey(v.Product)) return true;
        if (NotAirPods.Contains(v.Product)) return false;
        return named;
    }

    private static (DateTime At, Dictionary<string, (int Vendor, int Product)> Ids)? _idCache;
    private static readonly System.Text.RegularExpressions.Regex VidPid =
        new(@"VID&000[12]([0-9A-F]{4})_PID&([0-9A-F]{4})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Vendor/product IDs of paired Bluetooth devices by name, from their Plug and Play IDs
    /// (BTHENUM\{service}_VID&amp;0001004C_PID&amp;2027\...). Cached for two minutes.</summary>
    public static Dictionary<string, (int Vendor, int Product)> PairedIds()
    {
        if (_idCache is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(2)) return c.Ids;
        var d = new Dictionary<string, (int Vendor, int Product)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var all = Windows.Devices.Enumeration.DeviceInformation
                .FindAllAsync("", null, Windows.Devices.Enumeration.DeviceInformationKind.Device).AsTask().GetAwaiter().GetResult();
            foreach (var dev in all)
            {
                if (!dev.Id.StartsWith("BTHENUM\\", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(dev.Name)) continue;
                var m = VidPid.Match(dev.Id);
                if (!m.Success) continue;
                d[dev.Name] = (Convert.ToInt32(m.Groups[1].Value, 16), Convert.ToInt32(m.Groups[2].Value, 16));
            }
        }
        catch (Exception ex) { Log.Write($"Bluetooth IDs: {ex.Message}"); }
        _idCache = (DateTime.UtcNow, d);
        return d;
    }

    public static List<BtAudioEndpoint> ListEndpoints() => ListEndpoints(DeviceState.Active | DeviceState.Unplugged);

    private static List<BtAudioEndpoint> ListEndpoints(uint states)
    {
        var result = new List<BtAudioEndpoint>();
        var enumerator = NewEnumerator();
        try
        {
            if (enumerator.EnumAudioEndpoints(EDataFlow.eRender, states, out var collection) != 0)
                return result;
            collection.GetCount(out var count);
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) != 0) continue;
                try
                {
                    var ep = Describe(device);
                    if (ep != null) result.Add(ep);
                }
                catch (Exception ex) { Log.Write($"endpoint {i}: {ex.Message}"); }
                finally { Marshal.ReleaseComObject(device); }
            }
            Marshal.ReleaseComObject(collection);
        }
        finally { Marshal.ReleaseComObject(enumerator); }
        return result;
    }

    private static BtAudioEndpoint? Describe(IMMDevice device)
    {
        device.GetId(out var id);
        device.GetState(out var state);
        var filterId = GetConnectedFilterId(device);
        if (filterId == null || filterId.IndexOf("BTH", StringComparison.OrdinalIgnoreCase) < 0)
            return null; // not Bluetooth

        string name = GetStringProperty(device, PKEY_Device_FriendlyName) ?? id;
        string devName = GetStringProperty(device, PKEY_DeviceInterface_FriendlyName) ?? "";
        // Hands-free endpoints can carry an empty or unexpanded ("@…") interface name; the
        // device description next to it is the plain "<headset> Hands-Free".
        if (devName.Length == 0 || devName.StartsWith('@')) devName = GetStringProperty(device, PKEY_Device_Desc) ?? (devName.Length > 0 ? devName : name);
        bool handsFree = filterId.IndexOf("BTHHFENUM", StringComparison.OrdinalIgnoreCase) >= 0
                         || filterId.IndexOf("0000111e", StringComparison.OrdinalIgnoreCase) >= 0
                         || name.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase);
        return new BtAudioEndpoint(id, name, devName, filterId, handsFree, state == DeviceState.Active);
    }

    private static string? GetConnectedFilterId(IMMDevice device)
    {
        var iid = IID_IDeviceTopology;
        if (device.Activate(ref iid, Native.CLSCTX_ALL, IntPtr.Zero, out var obj) != 0) return null;
        var topology = (IDeviceTopology)obj;
        try
        {
            if (topology.GetConnector(0, out var connector) != 0) return null;
            try
            {
                return connector.GetDeviceIdConnectedTo(out var filterId) == 0 ? filterId : null;
            }
            finally { Marshal.ReleaseComObject(connector); }
        }
        finally { Marshal.ReleaseComObject(topology); }
    }

    private static string? GetStringProperty(IMMDevice device, PropertyKey key)
    {
        if (device.OpenPropertyStore(0 /* STGM_READ */, out var store) != 0) return null;
        try
        {
            if (store.GetValue(ref key, out var pv) != 0) return null;
            try { return pv.vt == 31 /* VT_LPWSTR */ ? Marshal.PtrToStringUni(pv.p1) : null; }
            finally { Native.PropVariantClear(ref pv); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    /// <summary>Finds the stereo (A2DP) endpoint whose name matches the pattern; falls back to hands-free.</summary>
    public static BtAudioEndpoint? Find(string namePattern)
    {
        var all = ListEndpoints().Where(e =>
            e.Name.Contains(namePattern, StringComparison.OrdinalIgnoreCase) ||
            e.DeviceName.Contains(namePattern, StringComparison.OrdinalIgnoreCase)).ToList();
        // "AirPods" also matches "AirPods Pro": a device with exactly this name comes first.
        var exact = all.Where(e => e.DeviceName.Equals(namePattern, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count > 0) all = exact;
        return all.FirstOrDefault(e => !e.IsHandsFree) ?? all.FirstOrDefault();
    }

    /// <summary>
    /// Both halves of the headset: stereo sound (A2DP) first, then hands-free (the mic, HFP).
    /// Windows' own Connect button asks for both at once and connects in about a second. Asking
    /// for stereo alone, Windows (since a Bluetooth update in Dec 2026) waited about 20 s for the
    /// hands-free half before it finished: every switch to the PC took 23 s.
    /// (Not-present endpoints too: the hands-free one can be listed that way while disconnected.)
    /// </summary>
    public static List<BtAudioEndpoint> Parts(BtAudioEndpoint main)
    {
        var parts = ListEndpoints(DeviceState.Active | DeviceState.Unplugged | DeviceState.NotPresent)
            .Where(e => LinkText.SameHeadset(e.DeviceName, main.DeviceName))
            .GroupBy(e => e.FilterId, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(e => e.IsHandsFree).ToList();
        var hf = parts.FirstOrDefault(e => e.IsHandsFree);
        if (hf != null) { HandsFreeSeen?.Invoke(main.DeviceName, hf.FilterId); return parts; }
        // Not found through the sound endpoints (Windows doesn't list it while it's disconnected,
        // and it isn't always wired up the same way): the one remembered, else look for its driver.
        string? known = HandsFreeFilterFor?.Invoke(main.DeviceName);
        if (string.IsNullOrEmpty(known))
        {
            known = AudioFilters(main.DeviceName).Where(f => f.HandsFree).Select(f => f.FilterId).FirstOrDefault();
            if (known != null) HandsFreeSeen?.Invoke(main.DeviceName, known);
        }
        if (!string.IsNullOrEmpty(known))
            parts.Add(new BtAudioEndpoint("", main.DeviceName + " Hands-Free", main.DeviceName + " Hands-Free", known, true, false));
        return parts;
    }

    private static readonly Guid KsCategoryAudio = new("6994AD04-93EF-11D0-A3CC-00A0C9223196");

    /// <summary>
    /// The Bluetooth audio drivers (kernel-streaming filters) of this headset and its hands-free
    /// half, found by name among Windows' audio device interfaces, as ids the audio API accepts.
    /// </summary>
    public static List<(string Name, string FilterId, bool HandsFree)> AudioFilters(string headset)
    {
        var found = new List<(string, string, bool)>();
        try
        {
            var aqs = $"System.Devices.InterfaceClassGuid:=\"{{{KsCategoryAudio}}}\"";
            var all = Windows.Devices.Enumeration.DeviceInformation
                .FindAllAsync(aqs, null, Windows.Devices.Enumeration.DeviceInformationKind.DeviceInterface).AsTask().GetAwaiter().GetResult();
            foreach (var d in all)
            {
                if (d.Id.IndexOf("BTH", StringComparison.OrdinalIgnoreCase) < 0 || !LinkText.SameHeadset(d.Name, headset)) continue;
                bool hf = d.Id.IndexOf("BTHHFENUM", StringComparison.OrdinalIgnoreCase) >= 0 || d.Name.EndsWith("Hands-Free", StringComparison.OrdinalIgnoreCase);
                found.Add((d.Name, "{2}." + d.Id, hf));
            }
        }
        catch (Exception ex) { Log.Write($"audio drivers: {ex.Message}"); }
        return found;
    }

    /// <summary>For the check: every sound output Windows has, Bluetooth or not, as SoundBaton sees it.</summary>
    public static List<string> DescribeAllOutputs()
    {
        var lines = new List<string>();
        var enumerator = NewEnumerator();
        try
        {
            if (enumerator.EnumAudioEndpoints(EDataFlow.eRender, DeviceState.Active | DeviceState.Unplugged | DeviceState.NotPresent, out var collection) != 0) return lines;
            collection.GetCount(out var count);
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) != 0) continue;
                try
                {
                    device.GetState(out var state);
                    string name = GetStringProperty(device, PKEY_Device_FriendlyName) ?? "?";
                    string iface = $"{GetStringProperty(device, PKEY_DeviceInterface_FriendlyName) ?? "?"} / {GetStringProperty(device, PKEY_Device_Desc) ?? "?"}";
                    string filter = "?";
                    try { filter = GetConnectedFilterId(device) ?? "(none)"; } catch (Exception ex) { filter = $"(error {ex.Message})"; }
                    lines.Add($"{name} | {iface} | state {state} | filter {filter}");
                }
                catch (Exception ex) { lines.Add($"endpoint {i}: {ex.Message}"); }
                finally { Marshal.ReleaseComObject(device); }
            }
            Marshal.ReleaseComObject(collection);
        }
        finally { Marshal.ReleaseComObject(enumerator); }
        return lines;
    }

    /// <summary>Remember / look up a headset's hands-free driver (wired to the settings by the engine).</summary>
    public static Action<string, string>? HandsFreeSeen;
    public static Func<string, string?>? HandsFreeFilterFor;

    private static bool _saidNoHandsFree;

    /// <summary>Connect or disconnect every half of the headset; true when at least one request went through.</summary>
    public static bool SendToAllParts(BtAudioEndpoint main, bool connect)
    {
        var parts = Parts(main);
        if (parts.Count == 0) parts.Add(main);
        if (!parts.Any(p => p.IsHandsFree) && !_saidNoHandsFree) { _saidNoHandsFree = true; Log.Write($"'{main.DeviceName}': no hands-free half found, asking for stereo only"); }
        // At the same time: Windows' disconnect call can take 10 s to return, and the other half
        // shouldn't wait behind it.
        var results = parts.Select(p => Task.Run(() => (p, ok: SendConnectRequest(p, connect)))).ToArray();
        Task.WaitAll(results, TimeSpan.FromSeconds(15));
        bool any = false;
        foreach (var t in results.Where(t => t.IsCompletedSuccessfully))
        {
            any |= t.Result.ok;
            // A remembered hands-free driver that no longer works (re-paired AirPods): forget it.
            if (!t.Result.ok && t.Result.p.IsHandsFree && t.Result.p.EndpointId == "") HandsFreeSeen?.Invoke(main.DeviceName, "");
        }
        return any;
    }

    /// <summary>Ask the Bluetooth driver to connect (true) or disconnect (false) the headset.</summary>
    public static bool SendConnectRequest(BtAudioEndpoint endpoint, bool connect)
    {
        var enumerator = NewEnumerator();
        try
        {
            int hr = enumerator.GetDevice(endpoint.FilterId, out var filterDevice);
            if (hr != 0) { Log.Write($"GetDevice(filter) failed 0x{hr:X8}"); return false; }
            try
            {
                var iid = IID_IKsControl;
                hr = filterDevice.Activate(ref iid, Native.CLSCTX_ALL, IntPtr.Zero, out var obj);
                if (hr != 0) { Log.Write($"Activate(IKsControl) failed 0x{hr:X8}"); return false; }
                var ks = (IKsControl)obj;
                try
                {
                    var prop = new KsProperty
                    {
                        Set = KSPROPSETID_BtAudio,
                        Id = connect ? KSPROPERTY_ONESHOT_RECONNECT : KSPROPERTY_ONESHOT_DISCONNECT,
                        Flags = KSPROPERTY_TYPE_GET,
                    };
                    hr = ks.KsProperty(ref prop, (uint)Marshal.SizeOf<KsProperty>(), IntPtr.Zero, 0, out _);
                    Log.Write($"{(connect ? "connect" : "disconnect")} request to '{endpoint.DeviceName}'{(endpoint.IsHandsFree ? " (hands-free)" : "")} -> 0x{hr:X8}");
                    return hr >= 0;
                }
                finally { Marshal.ReleaseComObject(ks); }
            }
            finally { Marshal.ReleaseComObject(filterDevice); }
        }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    private static readonly TimeSpan NudgeEvery = TimeSpan.FromSeconds(10);

    /// <summary>Connects and waits until Windows reports the endpoint active (or the timeout passes).</summary>
    public static bool ConnectAndWait(string namePattern, TimeSpan timeout, bool makeDefault, Func<bool>? keepGoing = null)
    {
        var ep = Find(namePattern);
        if (ep == null) { Log.Write($"No Bluetooth audio device matches '{namePattern}'"); return false; }
        if (!ep.IsConnected && !SendToAllParts(ep, true)) return false;

        var deadline = DateTime.UtcNow + timeout;
        var nextNudge = DateTime.UtcNow + NudgeEvery;
        while (DateTime.UtcNow < deadline)
        {
            if (keepGoing?.Invoke() == false) { Log.Write("connect stopped: no longer wanted"); return false; }
            var now = Find(namePattern);
            if (now is { IsConnected: true })
            {
                if (makeDefault) SetDefault(now.EndpointId);
                return true;
            }
            // Ask again only if nothing happened for a good while. A new request starts Windows'
            // attempt over: asking every 3 s kept a connect that needs 4-7 s from ever finishing,
            // and every switch took 23 s (it only got through once the asking stopped).
            if (DateTime.UtcNow >= nextNudge && now != null)
            {
                nextNudge = DateTime.UtcNow + NudgeEvery;
                Log.Write("not connected yet -> asking again");
                SendToAllParts(now, true);
            }
            Thread.Sleep(120);
        }
        // Windows often finishes a few seconds late: look once more before calling it a failure.
        var grace = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < grace && keepGoing?.Invoke() != false)
        {
            if (Find(namePattern) is { IsConnected: true } late)
            {
                Log.Write("connected (a little late)");
                if (makeDefault) SetDefault(late.EndpointId);
                return true;
            }
            Thread.Sleep(250);
        }
        Log.Write("Connect request sent but the headset did not become active in time");
        return false;
    }

    public static bool Disconnect(string namePattern)
    {
        var ep = Find(namePattern);
        return ep != null && SendToAllParts(ep, false);
    }

    public static void SetDefault(string endpointId)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            policy.SetDefaultEndpoint(endpointId, ERole.eConsole);
            policy.SetDefaultEndpoint(endpointId, ERole.eMultimedia);
            Marshal.ReleaseComObject(policy);
        }
        catch (Exception ex) { Log.Write($"SetDefault failed: {ex.Message}"); }
    }

    /// <summary>Peak level (0..1) of whatever is playing on the current default output.</summary>
    public static float DefaultOutputPeak(out string defaultId)
    {
        defaultId = "";
        var enumerator = NewEnumerator();
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var device) != 0) return 0;
            try
            {
                device.GetId(out defaultId);
                var iid = IID_IAudioMeterInformation;
                if (device.Activate(ref iid, Native.CLSCTX_ALL, IntPtr.Zero, out var obj) != 0) return 0;
                var meter = (IAudioMeterInformation)obj;
                try { return meter.GetPeakValue(out var peak) == 0 ? peak : 0; }
                finally { Marshal.ReleaseComObject(meter); }
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    /// <summary>
    /// What is playing on the default output right now: the loudest app (Windows system sounds such as
    /// notification dings are ignored) and the overall peak. <paramref name="sessionsWork"/> is false
    /// if per-app metering isn't available, in which case callers should fall back to the overall peak.
    /// </summary>
    public static (float overall, float appPeak, string? app, bool sessionsWork) Probe()
    {
        float overall = 0, best = 0;
        string? bestApp = null;
        bool sessionsWork = false;
        var enumerator = NewEnumerator();
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var device) != 0) return (0, 0, null, false);
            try
            {
                var iid = IID_IAudioMeterInformation;
                if (device.Activate(ref iid, Native.CLSCTX_ALL, IntPtr.Zero, out var mobj) == 0)
                {
                    var meter = (IAudioMeterInformation)mobj;
                    meter.GetPeakValue(out overall);
                    Marshal.ReleaseComObject(meter);
                }

                iid = IID_IAudioSessionManager2;
                if (device.Activate(ref iid, Native.CLSCTX_ALL, IntPtr.Zero, out var smObj) == 0)
                {
                    var sm = (IAudioSessionManager2)smObj;
                    try
                    {
                        if (sm.GetSessionEnumerator(out var sessions) == 0)
                        {
                            sessionsWork = true;
                            sessions.GetCount(out int n);
                            for (int i = 0; i < n; i++)
                            {
                                if (sessions.GetSession(i, out var sobj) != 0) continue;
                                try
                                {
                                    if (sobj is not IAudioSessionControl2 ctl) continue;
                                    if (ctl.IsSystemSoundsSession() == 0) continue;           // notification sounds
                                    if (ctl.GetState(out int state) != 0 || state != 1) continue; // not active
                                    if (sobj is not IAudioMeterInformation sm2 || sm2.GetPeakValue(out float p) != 0) continue;
                                    if (p > best)
                                    {
                                        best = p;
                                        ctl.GetProcessId(out uint pid);
                                        bestApp = ProcessName(pid);
                                    }
                                }
                                catch { }
                                finally { Marshal.ReleaseComObject(sobj); }
                            }
                            Marshal.ReleaseComObject(sessions);
                        }
                    }
                    finally { Marshal.ReleaseComObject(sm); }
                }
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        catch (Exception ex) { Log.Write($"probe: {ex.Message}"); }
        finally { Marshal.ReleaseComObject(enumerator); }
        return (overall, best, bestApp, sessionsWork);
    }

    private static string ProcessName(uint pid)
    {
        lock (ProcessNames)
        {
            if (ProcessNames.TryGetValue(pid, out var n)) return n;
            try { n = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { n = $"pid {pid}"; }
            if (ProcessNames.Count > 200) ProcessNames.Clear();
            ProcessNames[pid] = n;
            return n;
        }
    }

    /// <summary>Mutes the current default output. Returns its id if WE muted it (so it can be restored), else null.</summary>
    private static PropertyKey PKEY_AudioEndpoint_FormFactor = new(new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 0);

    private static PropertyKey PKEY_Device_EnumeratorName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 24);
    private static PropertyKey PKEY_Endpoint_DeviceInstance = new(new Guid("B3F8FA53-0004-438E-9003-51A46E139BFC"), 2);

    /// <summary>
    /// The current default output: its name, and whether it's PERSONAL, i.e. something SoundBaton must
    /// never take over from or mute. Only the PC's own sound (onboard / graphics-card HD Audio:
    /// speakers, line out, S/PDIF, monitor audio) counts as shared speakers. USB audio (gaming headset
    /// dongles, which often call themselves "Speakers"), other Bluetooth headphones, virtual devices
    /// and anything worn plugged into the jack are personal.
    /// </summary>
    private static string _lastOutputLogged = "";

    public static (string Name, bool Worn)? DefaultOutput()
    {
        var enumerator = NewEnumerator();
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var device) != 0) return null;
            try
            {
                var name = GetStringProperty(device, PKEY_Device_FriendlyName) ?? "";
                // Which bus the sound hardware sits on, e.g. "HDAUDIO", "USB", "BTHENUM", "ROOT".
                var bus = ((GetStringProperty(device, PKEY_Device_EnumeratorName) ?? "") + " "
                           + (GetStringProperty(device, PKEY_Endpoint_DeviceInstance) ?? "")).ToUpperInvariant();
                uint ff = 10;
                if (device.OpenPropertyStore(0, out var store) == 0)
                {
                    try
                    {
                        var key = PKEY_AudioEndpoint_FormFactor;
                        if (store.GetValue(ref key, out var pv) == 0)
                        {
                            if (pv.vt == 19 /* VT_UI4 */) ff = (uint)(pv.p1.ToInt64() & 0xFFFFFFFF);
                            Native.PropVariantClear(ref pv);
                        }
                    }
                    finally { Marshal.ReleaseComObject(store); }
                }
                bool worn = ff is 3 /* Headphones */ or 5 /* Headset */ or 6 /* Handset */;
                bool builtIn = (bus.Contains("HDAUDIO") || bus.Contains("INTELAUDIO"))
                               && !bus.Contains("USB") && !bus.Contains("BTH") && !bus.Contains("ROOT\\");
                bool shared = builtIn && !worn;
                if (name + bus != _lastOutputLogged)
                {
                    _lastOutputLogged = name + bus;
                    Log.Write($"sound output: {name} [{bus.Trim()}; form {ff}] -> {(shared ? "PC speakers" : "personal device, never taken over or muted")}");
                }
                return (name, !shared);
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        catch { return null; }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    public static string? MuteDefaultOutput()
    {
        var enumerator = NewEnumerator();
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var device) != 0) return null;
            try
            {
                device.GetId(out var id);
                var iid = IID_IAudioEndpointVolume;
                if (device.Activate(ref iid, Native.CLSCTX_ALL, IntPtr.Zero, out var obj) != 0) return null;
                var vol = (IAudioEndpointVolume)obj;
                try
                {
                    if (vol.GetMute(out bool muted) != 0 || muted) return null; // already muted by the user: leave it
                    return vol.SetMute(true, IntPtr.Zero) == 0 ? id : null;
                }
                finally { Marshal.ReleaseComObject(vol); }
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        catch (Exception ex) { Log.Write($"mute: {ex.Message}"); return null; }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    public static void Unmute(string endpointId)
    {
        var enumerator = NewEnumerator();
        try
        {
            if (enumerator.GetDevice(endpointId, out var device) != 0) return;
            try
            {
                var iid = IID_IAudioEndpointVolume;
                if (device.Activate(ref iid, Native.CLSCTX_ALL, IntPtr.Zero, out var obj) != 0) return;
                var vol = (IAudioEndpointVolume)obj;
                vol.SetMute(false, IntPtr.Zero);
                Marshal.ReleaseComObject(vol);
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        catch (Exception ex) { Log.Write($"unmute: {ex.Message}"); }
        finally { Marshal.ReleaseComObject(enumerator); }
    }
}
