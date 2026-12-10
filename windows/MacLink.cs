using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace SoundBaton;

/// <summary>A Mac running SoundBaton that answered on this network.</summary>
/// <summary>A Mac running SoundBaton: found on the network (EndPoint) or over Bluetooth (BleAddress).</summary>
internal sealed record FoundMac(string Id, string Name, IPEndPoint? EndPoint, ulong BleAddress = 0);

/// <summary>What SoundBaton on the Mac last reported: whether it has the AirPods, and the battery it reads.</summary>
/// <summary>Playing = the other computer is playing sound through the AirPods right now.</summary>
internal sealed record PeerState(bool HasAirPods, int Left, int Right, int Case, DateTime At, bool Playing = false);

/// <summary>
/// Secure link to SoundBaton on the Mac, over Wi-Fi (TCP) or Bluetooth LE (BleStream); "Automatic" tries Bluetooth first. The PC only makes OUTGOING connections, so no
/// Windows Firewall rule is needed.
///   Discovery: UDP broadcast "SOUNDBATON-DISCOVER2 pcId" on 47820; Macs answer
///              "SOUNDBATON-MAC2 tcpPort macId base64name".
///   Pairing (once): "PAIR pcId name pcPub" → "PAIRKEY macId macPub"; both screens show a 6-digit code;
///              you approve on the Mac → "PAIROK proof".
///   Every connection: "HELLO2 pcId nonceP" → "CHALLENGE macId nonceM proofMac" → "PROVE proofPc".
///   Then every line is "M seq hmac payload"; payloads: CALL-START, CALL-END, PING/PONG,
///   HANDOFF yes|no, WANT, TAKE, LOCK v ms, STATE has L R C playing, VIA auto|wifi|bluetooth ms, UNPAIR.
///   Unknown payloads are ignored, so an older app on the other side keeps working.
///   Lines are capped at 16 KB (ReadLineMax).
/// </summary>
internal sealed class MacLink : IDisposable
{
    public const int DiscoveryPort = 47820;
    private readonly Settings _s;
    private readonly Func<bool> _onCallStart;
    private readonly Action _onCallEnd;
    private readonly Action _onWant;
    /// <summary>The Mac sent the AirPods to this PC ("Send to PC").</summary>
    public event Action? TakeReceived;
    private readonly CancellationTokenSource _cts = new();
    private readonly AutoResetEvent _wake = new(false);

    private readonly object _writeLock = new();
    private StreamWriter? _writer;
    private Stream? _conn;                     // the live connection (TCP stream or Bluetooth), to close it
    private byte[]? _session;
    private long _sendSeq;

    public string Status { get; private set; } = "Looking for your Mac…";
    public bool Connected { get; private set; }
    public bool Paired => !string.IsNullOrEmpty(_s.MacId) && LinkCrypto.Unprotect(_s.MacKey) != null;
    public string MacName => string.IsNullOrEmpty(_s.MacName) ? "your Mac" : _s.MacName;
    public IReadOnlyList<FoundMac> Found { get; private set; } = Array.Empty<FoundMac>();

    public event Action? StatusChanged;
    public event Action<string, long>? LockReceived;
    public event Action? Linked;
    public event Action<PeerState>? PeerStateReceived;

    private bool UseBluetooth => _s.LinkVia != "wifi";            // "auto" tries Bluetooth first
    private ulong _lastBle;                                     // the Mac's Bluetooth address, last time it worked
    public string Via { get; private set; } = "";             // "Wi-Fi" / "Bluetooth" while linked

    public MacLink(Settings settings, Func<bool> onCallStart, Action onCallEnd, Action onWant)
    {
        _s = settings;
        _onCallStart = onCallStart;
        _onCallEnd = onCallEnd;
        _onWant = onWant;
        var t = new Thread(Run) { IsBackground = true, Name = "MacLink" };
        t.Start();
    }

    private void SetStatus(string s, bool connected)
    {
        if (connected || Connected) { _s.MacLastSeen = DateTime.UtcNow; if (Connected && !connected) _s.Save(); }
        if (s == Status && connected == Connected) return;
        Status = s; Connected = connected;
        Log.Write($"Mac link: {s}");
        StatusChanged?.Invoke();
    }

    /// <summary>For people: what's wrong while linked but not connected, and what to check.</summary>
    public string OfflineHint()
    {
        var seen = _s.MacLastSeen == default ? "" : _s.MacLastSeen.ToLocalTime() is var t && t.Date == DateTime.Today
            ? $"Offline since {t:HH:mm}. " : $"Offline since {_s.MacLastSeen.ToLocalTime():ddd HH:mm}. ";
        return seen + $"Switching with the Mac is paused. Check that {MacName} is awake, SoundBaton is open on it, and it's within Bluetooth range"
            + (_s.LinkVia == "wifi" ? " and on the same Wi-Fi as this PC." : ".");
    }

    /// <summary>Look again now (e.g. the setup window just opened).</summary>
    public void Refresh() => _wake.Set();

    private void Wait(int seconds) => WaitHandle.WaitAny(new[] { _cts.Token.WaitHandle, _wake }, TimeSpan.FromSeconds(seconds));

    private void Run()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var key = LinkCrypto.Unprotect(_s.MacKey);
                if (string.IsNullOrEmpty(_s.MacId) || key == null)
                {
                    if (!string.IsNullOrEmpty(_s.UnpairMacId)) DeliverUnpair();
                    Found = DiscoverBoth();
                    StatusChanged?.Invoke();
                    SetStatus(Found.Count == 0 ? "No Mac found yet. Open SoundBaton on your Mac." : $"Not linked yet. Found {Found[0].Name}.", false);
                    Wait(8);
                    continue;
                }
                bool auto = _s.LinkVia == "auto", usedBle = false;
                if (UseBluetooth)
                {
                    // Straight to the Mac's last Bluetooth address (fast); scan only if that fails.
                    BleStream? ble = null;
                    if (_lastBle != 0) try { ble = BleStream.Open(_lastBle); } catch { _lastBle = 0; }
                    if (ble == null)
                    {
                        FoundMac? mac = null;
                        try { mac = BleStream.Discover(_s.MacId).FirstOrDefault(); }
                        catch (Exception ex) { if (!auto) throw; Log.Write($"Mac link: Bluetooth search failed ({ex.Message}), trying Wi-Fi"); }
                        if (mac != null)
                        {
                            try { ble = BleStream.Open(mac.BleAddress); _lastBle = mac.BleAddress; }
                            catch (Exception ex) { if (!auto) throw; Log.Write($"Mac link: Bluetooth failed ({ex.Message}), trying Wi-Fi"); }
                        }
                        else if (!auto) { SetStatus($"Looking for {MacName} over Bluetooth…", false); Wait(5); continue; }
                    }
                    if (ble != null) { usedBle = true; using (ble) Session(ble, key, "Bluetooth"); }
                }
                if (!UseBluetooth || auto && !usedBle)
                {
                    var target = !string.IsNullOrWhiteSpace(_s.MacHost) ? ResolveFixed(_s.MacHost) : Discover(_s.MacId).FirstOrDefault()?.EndPoint;
                    if (target == null)
                    {
                        SetStatus(auto ? $"Looking for {MacName} over Bluetooth and Wi-Fi…" : $"Looking for {MacName}…", false);
                        Wait(auto ? 3 : 8); continue;
                    }
                    using var tcp = new TcpClient();
                    if (!tcp.ConnectAsync(target.Address, target.Port).Wait(4000)) throw new Exception("no answer");
                    tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                    using var ns = tcp.GetStream();
                    Session(ns, key, "Wi-Fi");
                }
            }
            catch (Exception ex) { Log.Write($"Mac link error: {ex.Message}"); SetStatus($"Can't reach {MacName} — retrying", false); }
            Wait(5);
        }
    }

    /// <summary>While not linked, look on the network and over Bluetooth, so linking works either way.</summary>
    private List<FoundMac> DiscoverBoth()
    {
        var all = new List<FoundMac>();
        try { all.AddRange(Discover(null)); } catch (Exception ex) { Log.Write($"Wi-Fi search: {ex.Message}"); }
        try
        {
            foreach (var b in BleStream.Discover(null))
            {
                int i = all.FindIndex(f => f.Id == b.Id);
                if (i >= 0) all[i] = all[i] with { BleAddress = b.BleAddress };
                else all.Add(b);
            }
        }
        catch (Exception ex) { Log.Write($"Bluetooth search: {ex.Message}"); }
        return all;
    }

    /// <summary>Opens a raw connection to a found Mac: Wi-Fi if it was found there, else Bluetooth.</summary>
    private static Stream Open(FoundMac mac, bool preferBluetooth)
    {
        if (mac.EndPoint != null && !(preferBluetooth && mac.BleAddress != 0))
        {
            var tcp = new TcpClient();
            try
            {
                if (!tcp.ConnectAsync(mac.EndPoint.Address, mac.EndPoint.Port).Wait(4000)) throw new Exception("no answer");
                return new OwningStream(tcp.GetStream(), tcp);
            }
            catch { tcp.Dispose(); throw; }
        }
        if (mac.BleAddress != 0) return BleStream.Open(mac.BleAddress);
        throw new Exception("no way to reach that Mac");
    }

    /// <summary>
    /// This PC was unlinked while the Mac was out of reach. Prove we still hold the old key once more,
    /// just to send UNPAIR, so the Mac drops this PC from its list too. Then forget the old key.
    /// </summary>
    private void DeliverUnpair()
    {
        var key = LinkCrypto.Unprotect(_s.UnpairKey);
        if (key == null) { ClearUnpair(); return; }
        var mac = Discover(_s.UnpairMacId).FirstOrDefault();
        if (mac == null)
            try { mac = BleStream.Discover(_s.UnpairMacId).FirstOrDefault(); } catch { }
        if (mac == null) return;                    // try again next round
        try
        {
            using var stream = Open(mac, false);
            using var reader = new StreamReader(stream, Encoding.ASCII);
            using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };
            string nP = LinkCrypto.NewNonce();
            writer.WriteLine($"HELLO2 {_s.PcId} {nP}");
            stream.ReadTimeout = 8000;
            var c = (ReadLineMax(reader) ?? "").Split(' ');
            if (c[0] == "UNPAIRED") { ClearUnpair(); return; }       // already forgotten there
            if (c.Length != 4 || c[0] != "CHALLENGE" || c[1] != _s.UnpairMacId
                || !LinkCrypto.SameText(c[3], LinkCrypto.Hex(LinkCrypto.Hmac(key, "mac", nP, c[2])))) return;
            writer.WriteLine($"PROVE {LinkCrypto.Hex(LinkCrypto.Hmac(key, "pc", nP, c[2]))}");
            var session = LinkCrypto.Hmac(key, "session", nP, c[2]);
            writer.WriteLine($"M 1 {Tag(session, "p2m", 1, "UNPAIR")} UNPAIR");
            Thread.Sleep(500);
            Log.Write($"Mac link: told {mac.Name} this PC was unlinked");
            ClearUnpair();
        }
        catch (Exception ex) { Log.Write($"Mac link: couldn't tell the Mac about the unlink yet: {ex.Message}"); }
    }

    private void ClearUnpair() { _s.UnpairMacId = ""; _s.UnpairKey = ""; _s.Save(); }

    private static IPEndPoint? ResolveFixed(string host)
    {
        var parts = host.Trim().Split(':');
        int port = parts.Length > 1 && int.TryParse(parts[1], out var p) ? p : DiscoveryPort + 1;
        var addr = IPAddress.TryParse(parts[0], out var ip) ? ip
            : Dns.GetHostAddresses(parts[0]).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
        return addr == null ? null : new IPEndPoint(addr, port);
    }

    /// <summary>Broadcasts on every IPv4 network this PC is on and collects the Macs that answer.</summary>
    private List<FoundMac> Discover(string? onlyId)
    {
        var found = new List<FoundMac>();
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
        var msg = Encoding.ASCII.GetBytes("SOUNDBATON-DISCOVER2 " + _s.PcId);
        var targets = new HashSet<IPAddress> { IPAddress.Broadcast };
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                var a = ua.Address.GetAddressBytes(); var m = ua.IPv4Mask.GetAddressBytes();
                var b = new byte[4];
                for (int i = 0; i < 4; i++) b[i] = (byte)(a[i] | ~m[i]);
                targets.Add(new IPAddress(b));
            }
        }
        foreach (var t in targets)
            try { udp.Send(msg, msg.Length, new IPEndPoint(t, DiscoveryPort)); } catch { }

        var until = DateTime.UtcNow.AddMilliseconds(1500);
        while (DateTime.UtcNow < until)
        {
            udp.Client.ReceiveTimeout = Math.Max(1, (int)(until - DateTime.UtcNow).TotalMilliseconds);
            try
            {
                var from = new IPEndPoint(IPAddress.Any, 0);
                var r = Encoding.ASCII.GetString(udp.Receive(ref from)).Trim().Split(' ');
                if (r.Length < 4 || r[0] != "SOUNDBATON-MAC2" || !int.TryParse(r[1], out var port)) continue;
                if (onlyId != null && r[2] != onlyId) continue;
                if (found.Any(f => f.Id == r[2])) continue;
                string name;
                try { name = CleanName(Encoding.UTF8.GetString(Convert.FromBase64String(r[3]))); } catch { name = "Mac"; }
                found.Add(new FoundMac(r[2], name, new IPEndPoint(from.Address, port)));
                if (onlyId != null) break;
            }
            catch (SocketException) { break; }
        }
        return found;
    }

    /// <summary>
    /// ReadLine with a 16 KB cap: nothing the other side sends (or something pretending to be the
    /// Mac) can make this PC buffer an endless line. Returns null at the end of the stream.
    /// </summary>
    internal static string? ReadLineMax(TextReader r, int max = 16384)
    {
        var sb = new StringBuilder();
        while (true)
        {
            int c = r.Read();
            if (c < 0) return sb.Length == 0 ? null : sb.ToString();
            if (c == '\n') return sb.ToString().TrimEnd('\r');
            if (sb.Length >= max) throw new IOException("line too long from the Mac");
            sb.Append((char)c);
        }
    }

    /// <summary>A Mac name received over the network, made safe to show: no control characters, 40 chars max.</summary>
    internal static string CleanName(string? n)
    {
        var t = new string((n ?? "").Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        return t.Length == 0 ? "Mac" : t.Length > 40 ? t[..40] : t;
    }

    private static string Tag(byte[] session, string dir, long seq, string payload) =>
        LinkCrypto.Hex(LinkCrypto.Hmac(session, dir, seq.ToString(), payload))[..32];

    private void Session(Stream stream, byte[] key, string via)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII);
        using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };

        // Both sides prove they hold the pairing key, without sending it.
        string nP = LinkCrypto.NewNonce();
        writer.WriteLine($"HELLO2 {_s.PcId} {nP}");
        stream.ReadTimeout = 8000;
        // Skip anything left over from an earlier connection (old signed lines, a goodbye) before the answer.
        string first;
        do first = ReadLineMax(reader) ?? throw new Exception("the Mac closed the connection");
        while (first.Length == 0 || first == "BYE" || first.StartsWith("M "));
        if (first == "UNPAIRED")
        {
            // This answer isn't signed (the Mac no longer has a key to sign it with), so anything on the
            // network could send it. Keep the key: a fake "Mac" can't unlink this PC. If the Mac really
            // forgot us, the user unlinks here and links again, which replaces the key.
            Log.Write("Mac link: the Mac says it doesn't know this PC");
            SetStatus($"{MacName} doesn't recognise this PC. If you unlinked it there, choose Unlink here, then link again.", false);
            Wait(30);
            return;
        }
        var c = first.Split(' ');
        if (c.Length != 4 || c[0] != "CHALLENGE") throw new Exception("unexpected answer");
        if (c[1] != _s.MacId) throw new Exception("a different Mac answered");
        string nM = c[2];
        if (!LinkCrypto.SameText(c[3], LinkCrypto.Hex(LinkCrypto.Hmac(key, "mac", nP, nM))))
        {
            Log.Write("Mac link: the Mac failed the security check; not linking");
            throw new Exception("security check failed");
        }
        writer.WriteLine($"PROVE {LinkCrypto.Hex(LinkCrypto.Hmac(key, "pc", nP, nM))}");
        var session = LinkCrypto.Hmac(key, "session", nP, nM);

        lock (_writeLock) { _writer = writer; _conn = stream; _session = session; _sendSeq = 0; }
        long recvSeq = 0;
        Via = via;
        SetStatus($"Linked to {MacName} over {via}", true);
        try { Linked?.Invoke(); } catch (Exception ex) { Log.Write($"linked: {ex.Message}"); }

        stream.ReadTimeout = 30000; // the Mac sends PING every 10 s
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                string? line;
                try { line = ReadLineMax(reader); } catch (IOException) { break; } catch (ObjectDisposedException) { break; }
                if (line == null || line == "BYE") break;
                var p = line.Split(' ', 4);
                if (p.Length < 4 || p[0] != "M" || !long.TryParse(p[1], out var seq) || seq != recvSeq + 1
                    || !LinkCrypto.SameText(p[2], Tag(session, "m2p", seq, p[3])))
                {
                    Log.Write("Mac link: dropped a message that failed the security check");
                    break;
                }
                recvSeq = seq;
                if (!Handle(p[3])) break;
            }
        }
        finally
        {
            lock (_writeLock) { _writer = null; _conn = null; _session = null; }
            Via = "";
        }
        if (Paired) SetStatus($"Lost the link to {MacName}, retrying…", false);
    }

    /// <summary>Handles one verified message. Returns false to end the session.</summary>
    private bool Handle(string payload)
    {
        var a = payload.Split(' ');
        switch (a[0])
        {
            case "CALL-START":
                Log.Write("Mac: iPhone call started");
                bool handed = false;
                try { handed = _onCallStart(); } catch (Exception ex) { Log.Write($"call start: {ex.Message}"); }
                Send(handed ? "HANDOFF yes" : "HANDOFF no");
                break;
            case "CALL-END":
                Log.Write("Mac: iPhone call ended");
                try { _onCallEnd(); } catch (Exception ex) { Log.Write($"call end: {ex.Message}"); }
                break;
            case "PING":
                Send("PONG");
                break;
            case "WANT":
                try { _onWant(); } catch (Exception ex) { Log.Write($"want: {ex.Message}"); }
                break;
            case "TAKE":            // the Mac sent the AirPods over: connect them here
                try { TakeReceived?.Invoke(); } catch (Exception ex) { Log.Write($"take: {ex.Message}"); }
                break;
            case "LOCK" when a.Length >= 3 && long.TryParse(a[2], out var t):
                LockReceived?.Invoke(a[1], t);
                break;
            case "STATE" when a.Length >= 5:
                PeerStateReceived?.Invoke(new PeerState(a[1] == "1", Num(a[2]), Num(a[3]), Num(a[4]), DateTime.UtcNow, a.Length >= 6 && a[5] == "1"));
                break;
            case "VIA" when a.Length >= 3 && long.TryParse(a[2], out var vt) && (a[1] == "auto" || a[1] == "wifi" || a[1] == "bluetooth"):
                if (vt > _s.LinkViaTime)
                {
                    _s.LinkViaTime = vt;
                    if (a[1] != _s.LinkVia)
                    {
                        _s.LinkVia = a[1]; _s.Save();
                        Log.Write($"Mac link: connect over {a[1]} (set on Mac)");
                        StatusChanged?.Invoke();
                        _wake.Set();           // reconnect the new way right away, no retry pause
                        return false;
                    }
                    _s.Save();
                }
                else if (vt < _s.LinkViaTime) Send($"VIA {_s.LinkVia} {_s.LinkViaTime}");   // ours is newer
                break;
            case "UNPAIR":
                Log.Write("Mac link: the Mac unlinked this PC");
                ForgetLocal();
                SetStatus("Unlinked from your Mac.", false);
                return false;
        }
        return true;
    }

    private static int Num(string s) => int.TryParse(s, out var v) && v is >= 0 and <= 100 ? v : -1;   // battery percent, -1 = unknown

    /// <summary>Sends one signed line to the Mac; false if not linked.</summary>
    public bool Send(string payload)
    {
        lock (_writeLock)
        {
            if (_writer == null || _session == null) return false;
            try
            {
                _sendSeq++;
                _writer.WriteLine($"M {_sendSeq} {Tag(_session, "p2m", _sendSeq, payload)} {payload}");
                return true;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// Links this PC to a Mac. <paramref name="showCode"/> gets the 6-digit code to show while the
    /// user approves on the Mac. Returns null on success, or a message saying what went wrong.
    /// </summary>
    public Task<string?> PairAsync(FoundMac mac, Action<string> showCode) => Task.Run<string?>(() =>
    {
        try
        {
            Stream stream;
            bool viaBle = UseBluetooth && mac.BleAddress != 0 || mac.EndPoint == null;
            try { stream = Open(mac, UseBluetooth); }
            catch (Exception ex) { Log.Write($"Mac link: couldn't reach {mac.Name} to link ({ex.Message})"); return "Your Mac didn't answer."; }
            Log.Write($"Mac link: linking with {mac.Name} over {(viaBle ? "Bluetooth" : "Wi-Fi")}");
            using var _stream = stream;
            using var reader = new StreamReader(stream, Encoding.ASCII);
            using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };
            var (mine, pcPub) = LinkCrypto.NewKeyPair();
            using (mine)
            {
                var name = Convert.ToBase64String(Encoding.UTF8.GetBytes(Environment.MachineName));
                writer.WriteLine($"PAIR {_s.PcId} {name} {Convert.ToBase64String(pcPub)}");
                stream.ReadTimeout = 10000;
                var r = (ReadLineMax(reader) ?? "").Split(' ');
                if (r[0] == "PAIRBUSY") return "Your Mac is already showing a link request. Answer it, then try again.";
                if (r.Length != 3 || r[0] != "PAIRKEY" || r[1] != mac.Id) return "Your Mac gave an unexpected answer.";
                var key = LinkCrypto.DeriveKey(mine, pcPub, Convert.FromBase64String(r[2]));
                showCode(LinkCrypto.Code(key));

                stream.ReadTimeout = 120000; // time to click Link on the Mac
                var answer = (ReadLineMax(reader) ?? "").Split(' ');
                if (answer[0] == "PAIRNO") return "The link was declined on your Mac.";
                if (answer.Length != 2 || answer[0] != "PAIROK"
                    || !LinkCrypto.SameText(answer[1], LinkCrypto.Hex(LinkCrypto.Hmac(key, "pair-ok", mac.Id, _s.PcId))))
                    return "The link didn't complete. Try again.";

                _s.MacId = mac.Id;
                _s.MacName = mac.Name;
                _s.MacKey = LinkCrypto.Protect(key);
                if (mac.EndPoint == null && _s.LinkVia == "wifi")
                {   // only reachable over Bluetooth: keep using it
                    _s.LinkVia = "bluetooth";
                    _s.LinkViaTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                }
                if (_s.UnpairMacId == mac.Id) { _s.UnpairMacId = ""; _s.UnpairKey = ""; }
                if (viaBle) _lastBle = mac.BleAddress;     // reconnect straight to it, no second scan
                _s.Save();
                Log.Write($"Mac link: linked with {mac.Name}");
                _wake.Set();
                return null;
            }
        }
        catch (IOException) { return "No answer from your Mac in time. Try again."; }
        catch (Exception ex) { return $"Couldn't link: {ex.Message}"; }
    });

    /// <summary>Choose Wi-Fi or Bluetooth for the Mac link: tell the Mac, then reconnect the new way.</summary>
    public void SetVia(string via)
    {
        if (via != "auto" && via != "wifi" && via != "bluetooth" || via == _s.LinkVia) return;
        _s.LinkVia = via;
        _s.LinkViaTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _s.Save();
        Log.Write($"Mac link: connect over {via} (set here)");
        Send($"VIA {via} {_s.LinkViaTime}");
        Task.Delay(400).ContinueWith(_ => { lock (_writeLock) { try { _conn?.Dispose(); } catch { } } _wake.Set(); });
        StatusChanged?.Invoke();
    }

    /// <summary>Unlinks: tells the Mac (if connected) and forgets the key here.</summary>
    public void Forget()
    {
        if (!Send("UNPAIR") && !string.IsNullOrEmpty(_s.MacId))
        {   // the Mac isn't connected: remember to tell it, so it doesn't keep showing this PC
            _s.UnpairMacId = _s.MacId;
            _s.UnpairKey = _s.MacKey;
        }
        ForgetLocal();
        lock (_writeLock) { try { _conn?.Dispose(); } catch { } }
        SetStatus("Not linked to a Mac.", false);
        _wake.Set();
    }

    private void ForgetLocal()
    {
        _s.MacId = ""; _s.MacName = ""; _s.MacKey = "";
        _s.Save();
    }

    public void Dispose()
    {
        _cts.Cancel();
        lock (_writeLock) { try { _conn?.Dispose(); } catch { } }
    }
}

/// <summary>A network stream that also closes its TcpClient.</summary>
internal sealed class OwningStream : Stream
{
    private readonly Stream _s; private readonly IDisposable _owner;
    public OwningStream(Stream s, IDisposable owner) { _s = s; _owner = owner; }
    public override bool CanRead => true; public override bool CanWrite => true; public override bool CanSeek => false;
    public override bool CanTimeout => _s.CanTimeout;
    public override int ReadTimeout { get => _s.ReadTimeout; set => _s.ReadTimeout = value; }
    public override int Read(byte[] b, int o, int c) => _s.Read(b, o, c);
    public override void Write(byte[] b, int o, int c) => _s.Write(b, o, c);
    public override void Flush() => _s.Flush();
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long o, SeekOrigin so) => throw new NotSupportedException();
    public override void SetLength(long v) => throw new NotSupportedException();
    protected override void Dispose(bool d) { if (d) { try { _s.Dispose(); } catch { } try { _owner.Dispose(); } catch { } } base.Dispose(d); }
}
