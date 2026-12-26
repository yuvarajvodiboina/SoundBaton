// Tests for the Windows app's link crypto, link text handling, release checks and switching.
// The expected values in fixtures/link-vectors.json were made with OpenSSL and Python (the sealed
// messages with a separate CryptoKit script, checked here with Windows' own AES), not with either
// app, and the Mac tests check the same file: if both pass, the two sides agree.
using System.Security.Cryptography;
using System.Text.Json;
using SoundBaton;

// Run under regional settings that write -1 with a Unicode minus sign: the link must not care.
System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("sv-SE");

int failed = 0, passed = 0;
void Check(bool ok, string what) { if (ok) passed++; else { failed++; Console.WriteLine($"FAIL  {what}"); } }
void Same(string got, string want, string what) => Check(got == want, $"{what}: got {got}, want {want}");

var dir = Path.Combine(AppContext.BaseDirectory, "fixtures");
var v = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "link-vectors.json"))).RootElement;
string S(string name) => v.GetProperty(name).GetString()!;
byte[] B(string name) => Convert.FromHexString(S(name));

// Pairing: the PC's side of the ECDH must give the same key the reference computed.
var pcPub = B("pcPublic");
using (var pc = ECDiffieHellman.Create(new ECParameters
       {
           Curve = ECCurve.NamedCurves.nistP256,
           D = B("pcPrivate"),
           Q = new ECPoint { X = pcPub[1..33], Y = pcPub[33..65] },
       }))
{
    var key = LinkCrypto.DeriveKey(pc, pcPub, B("macPublic"));
    Same(LinkCrypto.Hex(key), S("pairKey"), "pair key");
}
try { using var k = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256); LinkCrypto.DeriveKey(k, pcPub, new byte[64]); Check(false, "bad Mac key refused"); }
catch (CryptographicException) { Check(true, "bad Mac key refused"); }

var pairKey = B("pairKey");
string nP = S("nonceP"), nM = S("nonceM");
Same(LinkCrypto.Code(pairKey), S("code"), "6-digit code");
Same(LinkCrypto.Hex(LinkCrypto.Hmac(pairKey, "mac", nP, nM)), S("proofMac"), "Mac proof");
Same(LinkCrypto.Hex(LinkCrypto.Hmac(pairKey, "pc", nP, nM)), S("proofPc"), "PC proof");
Same(LinkCrypto.Hex(LinkCrypto.Hmac(pairKey, "pair-ok", S("macId"), S("pcId"))), S("pairOk"), "PAIROK proof");
var session = LinkCrypto.Hmac(pairKey, "session", nP, nM);
Same(LinkCrypto.Hex(session), S("session"), "session key");
Same(LinkCrypto.Commit(pcPub), S("commit"), "pairing commitment");
foreach (var t in v.GetProperty("sealed").EnumerateArray())
{
    string dirName = t.GetProperty("dir").GetString()!, payload = t.GetProperty("payload").GetString()!, sealedText = t.GetProperty("sealed").GetString()!;
    long seq = t.GetProperty("seq").GetInt64();
    Same(LinkCrypto.Seal(session, dirName, seq, payload), sealedText, $"sealed {payload}");
    Same(LinkCrypto.Open(session, dirName, seq, sealedText) ?? "(refused)", payload, $"opened {payload}");
    Check(LinkCrypto.Open(session, dirName == "p2m" ? "m2p" : "p2m", seq, sealedText) == null, $"{payload} refused in the other direction");
    Check(LinkCrypto.Open(session, dirName, seq + 1, sealedText) == null, $"{payload} refused at another sequence number");
    var bytes = Convert.FromBase64String(sealedText); bytes[0] ^= 1;
    Check(LinkCrypto.Open(session, dirName, seq, Convert.ToBase64String(bytes)) == null, $"changed {payload} refused");
}
Check(LinkCrypto.Open(session, "p2m", 1, "not base64!") == null && LinkCrypto.Open(session, "p2m", 1, "AAAA") == null, "garbage refused");
Check(LinkCrypto.SameText("abc", "abc") && !LinkCrypto.SameText("abc", "abd") && !LinkCrypto.SameText("abc", "ab"), "constant-time compare");
Check(LinkCrypto.NewNonce().Length == 32 && LinkCrypto.NewNonce() != LinkCrypto.NewNonce(), "nonces are 16 random bytes");

// Link text: lines are capped, names cleaned, battery values range-checked.
Same(LinkText.ReadLineMax(new StringReader("E 1 aa\r\nnext"))!, "E 1 aa", "line with CRLF");
Check(LinkText.ReadLineMax(new StringReader("")) == null, "end of stream");
try { LinkText.ReadLineMax(new StringReader(new string('x', 20000))); Check(false, "long line refused"); }
catch (IOException) { Check(true, "long line refused"); }
Same(LinkText.CleanName("Alex\u0007's\nMac"), "Alex'sMac", "control characters removed");
Same(LinkText.CleanName("  "), "Mac", "empty name");
Same(LinkText.CleanName(new string('a', 60)), new string('a', 40), "name capped at 40");
Check(LinkText.Percent("0") == 0 && LinkText.Percent("100") == 100, "battery 0 and 100");
Check(LinkText.TryNumber("17", out var n17) && n17 == 17 && !LinkText.TryNumber("+2", out _) && !LinkText.TryNumber(" 2", out _)
      && !LinkText.TryNumber("-2", out _) && !LinkText.TryNumber("٢", out _), "link numbers: plain ASCII digits only");
Check(LinkText.Percent("-1") == -1 && LinkText.Percent("−1") == -1 && LinkText.Percent("55") == 55, "battery values with any minus sign");
Check(LinkText.Percent("101") == -1 && LinkText.Percent("-5") == -1 && LinkText.Percent("x") == -1, "bad battery values");
// AirPods status broadcasts. Bytes seen from real AirPods Pro 3: left pod in an ear at 90%, right in the closed case.
byte[] Bytes(string hex) => hex.Split('-').Select(h => Convert.ToByte(h, 16)).ToArray();
var pod = PodBroadcast.Parse(Bytes("07-19-01-27-20-22-F9-8F-10-00"), -60);
Check(pod != null && pod.ModelName == "AirPods Pro 3", "broadcast: model");
Check(pod != null && pod.FromLeft && pod.Left == 90 && pod.Right == null && pod.Case == null, "broadcast: the broadcasting pod's own battery is the low half");
Check(pod != null && pod.LeftInEar && !pod.RightInEar, "broadcast: in ear goes with the broadcasting pod");
var rightPod = PodBroadcast.Parse(Bytes("07-19-01-27-20-02-F9-8F-10-00"), -60);
Check(rightPod != null && !rightPod.FromLeft && rightPod.Right == 90 && rightPod.Left == null && rightPod.RightInEar, "broadcast: same from the right pod");
var both = PodBroadcast.Parse(Bytes("07-19-01-27-20-2B-86-55-10-00"), -60);
Check(both != null && both.Left == 60 && both.Right == 80 && both.Case == 50 && both.LeftInEar && both.RightInEar && both.LeftCharging && !both.RightCharging && both.CaseCharging, "broadcast: both pods, case and charging");
Check(PodBroadcast.Parse(Bytes("07-11-06-27-20-22-F9-8F-10-00"), -60) == null, "broadcast: other Apple frames are ignored");
// A nearby stranger's AirPods Pro 3 (seen while the user's own case was closed): one pod 80%.
var stranger = PodBroadcast.Parse(Bytes("07-19-01-27-20-20-F8-8F-11-00-04"), -70);
Check(stranger != null && !stranger.Trusted, "broadcast: a weak signal (someone else's AirPods) isn't trusted for battery");
var ownPair = PodBroadcast.Parse(Bytes("07-19-01-27-20-35-AA-B7-31-00-04"), -40);
Check(ownPair is { Trusted: true, Left: 100, Right: 100, Case: 70 }, "broadcast: your own pair, lid open: 100/100, case 70%");
Check(both!.Worn && !both.BothInCase && !stranger!.Worn && !stranger.BothInCase, "broadcast: in the ears, and out but not in an ear");
Check(ownPair is { BothInCase: true, Worn: false } && PodBroadcast.Parse(Bytes("07-19-01-27-20-55-AA-B7-31-00-04"), -40) is { BothInCase: true, Worn: false, FromLeft: false },
    "broadcast: both in the open case, from either pod");
// The left pod broadcasts from the case while the right one is in an ear: 0x40 (this one in the case) + 0x10 + left + ear bit.
Check(PodBroadcast.Parse(Bytes("07-19-01-27-20-72-9A-8F-10-00"), -40) is { LeftInEar: false, RightInEar: true, Worn: true }, "broadcast: a pod in the case is never the one in the ear");
Check(PodBroadcast.Parse(Bytes("07-19-01-0A-20-20-F8-8F-10-00"), -40) is { ModelName: "AirPods Max", Worn: true }, "broadcast: AirPods Max count as worn while they're out");

// When sound on the PC brings the AirPods over: only the AirPods decide.
var t0 = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
PodStatus At(string hex, short rssi, double seconds) => PodBroadcast.Parse(Bytes(hex), rssi)! with { SeenAt = t0.AddSeconds(seconds) };
const string inEars = "07-19-01-27-20-0B-55-8F-11-00", oneInEar = "07-19-01-27-20-22-F9-8F-10-00", onDesk = "07-19-01-27-20-20-F8-8F-11-00", openCase = "07-19-01-27-20-35-AA-B7-31-00";
SwitchRule Heard(params PodStatus[] all) { var r = new SwitchRule(); foreach (var st in all) r.Seen(st); return r; }
Take When(SwitchRule r, double seconds, bool ble = true, bool mac = false, bool needWorn = true) => r.Decide(t0.AddSeconds(seconds), ble, mac, needWorn);
Check(When(Heard(), 0) == Take.No, "rule: nothing heard (closed case, or not here) -> the PC's sound is left alone");
Check(When(Heard(At(inEars, -44, 0)), 5) == Take.Yes && When(Heard(At(oneInEar, -44, 0)), 5) == Take.Yes, "rule: in your ears (one is enough) -> they come");
Check(When(Heard(At(inEars, -44, 0)), 50) == Take.Yes && When(Heard(At(inEars, -44, 0)), 61) == Take.No, "rule: a broadcast counts for a minute");
Check(When(Heard(At(onDesk, -40, 0)), 1) == Take.No && When(Heard(At(openCase, -40, 0)), 1) == Take.No, "rule: on the desk or in the open case -> they don't");
Check(When(Heard(At(inEars, -44, 0), At(openCase, -40, 20)), 21) == Take.No, "rule: put back in the case -> they don't, straight away");
Check(When(Heard(At(openCase, -40, 0), At(onDesk, -40, 3), At(inEars, -44, 6)), 6.1) == Take.Yes, "rule: put in after pressing play -> they come");
Check(When(Heard(At(inEars, -44, 0), At(onDesk, -45, 2)), 3) == Take.Yes, "rule: another pair of the same model on the desk doesn't stop yours");
Check(When(Heard(At(onDesk, -72, 0)), 1) == Take.No, "rule: a stranger's pair in range -> nothing happens");
Check(When(Heard(At(inEars, -72, 0)), 1) == Take.Maybe, "rule: a weak signal in someone's ears -> only maybe");
Check(When(Heard(At(onDesk, -40, 0), At(inEars, -62, 12)), 13) == Take.Maybe, "rule: strong from the desk, then weaker from your ears -> maybe");
Check(When(Heard(At(onDesk, -40, 0), At(inEars, -72, 12), At(onDesk, -40, 13)), 14) == Take.No, "rule: yours still on the desk while a stranger wears theirs -> they don't");
Check(When(Heard(), 0, mac: true) == Take.Yes && When(Heard(At(onDesk, -40, 0)), 1, mac: true) == Take.No, "rule: connected to the Mac -> they come, unless they're lying here on the desk");
Check(When(Heard(), 0, ble: false) == Take.Maybe, "rule: no Bluetooth LE -> only maybe");
Check(When(Heard(At(onDesk, -40, 0)), 1, needWorn: false) == Take.Yes && When(Heard(At(openCase, -40, 0)), 1, needWorn: false) == Take.No
      && When(Heard(), 0, needWorn: false) == Take.No, "rule: kept on this PC -> out of the case is enough, in the case isn't");
Same(Heard(At(openCase, -40, 0)).WhyNot(t0), "the AirPods are in their case", "rule: why not, for the log");
Check(LinkText.SameHeadset("Sam's AirPods - Find My Hands-Free", "Sam's AirPods - Find My") && LinkText.SameHeadset("Sam's AirPods", "Sam's AirPods"), "a headset's hands-free half belongs to it");
Check(LinkText.SameHeadset("@System32\\drivers\\bthhfenum.sys,#2;%1 Hands-Free%0\r\n;(Sam's AirPods - Find My)", "Sam's AirPods - Find My"), "the hands-free name Windows hands out unexpanded");
Check(!LinkText.SameHeadset("@System32\\drivers\\bthhfenum.sys,#2;%1 Hands-Free%0\r\n;(Sam's AirPods Pro)", "Sam's AirPods"), "an unexpanded name of another headset doesn't match");
Check(!LinkText.SameHeadset("AirPods Pro", "AirPods") && !LinkText.SameHeadset("AirPods Pro Hands-Free", "AirPods"), "another headset whose name starts the same doesn't");
Same(LinkText.AppName("chrome"), "Google Chrome", "app name: chrome");
Same(LinkText.AppName("someplayer.exe"), "Someplayer", "app name: unknown app capitalised");
Same(LinkText.WithoutName("Linked to Sam's MacBook over Wi-Fi", "Sam's MacBook"), "Linked over Wi-Fi", "status without the Mac's name");
Check(LinkText.ShowName("Sam's AirPods - Find My") == "Sam's AirPods" && LinkText.ShowName("AirPods Pro") == "AirPods Pro", "AirPods names without the Find My suffix");
Check(LinkText.TryPort("47821", out var port) && port == 47821, "a port from a discovery answer");
Check(!LinkText.TryPort("0", out _) && !LinkText.TryPort("65536", out _) && !LinkText.TryPort("-1", out _) && !LinkText.TryPort("99999999999999999999", out _) && !LinkText.TryPort("x", out _), "bad ports are refused, not thrown");

// Releases: the real signed 2.7.0 manifest verifies; any change to it doesn't.
var manifest = File.ReadAllBytes(Path.Combine(dir, "latest.json"));
var sig = File.ReadAllText(Path.Combine(dir, "latest.json.sig")).Trim();
Check(ReleaseCheck.Verify(manifest, sig), "signed manifest verifies");
var tampered = (byte[])manifest.Clone(); tampered[^5] ^= 1;
Check(!ReleaseCheck.Verify(tampered, sig), "changed manifest refused");
Check(!ReleaseCheck.Verify(manifest, "not base64!"), "garbage signature refused");

// What the Mac says about itself; an older Mac app leaves the end off.
var full = PeerState.Parse("STATE 1 50 60 170 1 1".Split(' ')); var older = PeerState.Parse("STATE 1 50 60 -1 1".Split(' '));
Check(full is { HasAirPods: true, Left: 50, Right: 60, Case: -1, Playing: true, InCall: true }, "STATE from the Mac");
Check(older is { HasAirPods: true, Playing: true, InCall: false } && !PeerState.Parse("STATE 0 -1 -1 -1".Split(' ')).Playing, "STATE from an older Mac app");

// Everyday situations, through the whole switching engine. ("-v" prints the log of the ones that fail.)
Settings.Folder = Path.Combine(Path.GetTempPath(), $"soundbaton-tests-{Environment.ProcessId}");
// "--chaos 2/4" runs only the second quarter of the random rounds, so four can run side by side;
// "--chaos 2/4/1000" does the same with 1000 rounds.
if (Array.IndexOf(args, "--chaos") is >= 0 and var c && args.Length > c + 1)
{
    (failed, passed) = (0, 0);
    var share = args[c + 1].Split('/').Select(int.Parse).ToArray();
    Situations.Chaos(Check, args.Contains("-v"), share[0], share[1], share.Length > 2 ? share[2] : 250);
}
else
{
    Situations.Run(Check, args.Contains("-v"));
    if (!args.Contains("--no-chaos")) Situations.Chaos(Check, args.Contains("-v"));
}
if (Directory.Exists(Settings.Folder)) Directory.Delete(Settings.Folder, true);

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
