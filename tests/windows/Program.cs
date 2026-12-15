// Tests for the Windows app's link crypto, link text handling and release checks.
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
// Your own headset keeps its sound unless you're wearing the AirPods (nobody wears both).
const string razer = "Speakers (Razer Barracuda X 2.4)";
Check(SwitchRule.HeadsetKeepsSound(true, razer, "AirPods", true, false, ""), "headset: gaming on it, AirPods not worn -> not taken");
Check(!SwitchRule.HeadsetKeepsSound(true, razer, "AirPods", true, true, ""), "headset: AirPods in your ears -> taken, even the first time");
Check(!SwitchRule.HeadsetKeepsSound(false, "Speakers (Realtek(R) Audio)", "AirPods", true, false, ""), "PC speakers never keep the sound");
Check(!SwitchRule.HeadsetKeepsSound(true, "Headphones (Sam's AirPods)", "AirPods", true, false, ""), "the AirPods themselves aren't another headset");
Check(SwitchRule.HeadsetKeepsSound(true, razer, "AirPods", false, false, "") && !SwitchRule.HeadsetKeepsSound(true, razer, "AirPods", false, false, razer), "no Bluetooth LE: only the fallback output gives way");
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

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
