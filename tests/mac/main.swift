// Tests for the Mac app's link crypto, local-network check, update checks and link server.
// The expected values in tests/fixtures/link-vectors.json were made with OpenSSL and Python (the sealed
// messages with a separate CryptoKit script, which Windows checks with its own AES), not with either
// app, and the Windows tests check the same file: if both pass, the two sides agree.
// Run: tests/mac/run.sh
import Foundation
import CryptoKit

enum Log { static func write(_ s: String) {} }     // the app's Log lives in main.swift

var passed = 0, failed = 0
func check(_ ok: Bool, _ what: String) { if ok { passed += 1 } else { failed += 1; print("FAIL  \(what)") } }
func same(_ got: String, _ want: String, _ what: String) { check(got == want, "\(what): got \(got), want \(want)") }
func hex(_ s: String) -> Data {
    var d = Data(); var i = s.startIndex
    while i < s.endIndex { let j = s.index(i, offsetBy: 2); d.append(UInt8(s[i..<j], radix: 16)!); i = j }
    return d
}

let fixtures = URL(fileURLWithPath: CommandLine.arguments[1])
let v = try! JSONSerialization.jsonObject(with: Data(contentsOf: fixtures.appendingPathComponent("link-vectors.json"))) as! [String: Any]
func s(_ k: String) -> String { v[k] as! String }

// Pairing: the Mac's side of the ECDH must give the same key the reference computed.
let mac = try! P256.KeyAgreement.PrivateKey(rawRepresentation: hex(s("macPrivate")))
same(LinkCrypto.hex(mac.publicKey.x963Representation), s("macPublic"), "Mac public key")
let key = try! LinkCrypto.pairKey(mac, pcPub: hex(s("pcPublic")))
same(LinkCrypto.hex(key), s("pairKey"), "pair key")
check((try? LinkCrypto.pairKey(mac, pcPub: Data(count: 65))) == nil, "bad PC key refused")

let nP = s("nonceP"), nM = s("nonceM")
same(LinkCrypto.code(key), s("code"), "6-digit code")
same(LinkCrypto.hex(LinkCrypto.hmac(key, "mac", nP, nM)), s("proofMac"), "Mac proof")
same(LinkCrypto.hex(LinkCrypto.hmac(key, "pc", nP, nM)), s("proofPc"), "PC proof")
same(LinkCrypto.hex(LinkCrypto.hmac(key, "pair-ok", s("macId"), s("pcId"))), s("pairOk"), "PAIROK proof")
let session = LinkCrypto.hmac(key, "session", nP, nM)
same(LinkCrypto.hex(session), s("session"), "session key")
same(LinkCrypto.commit(hex(s("pcPublic"))), s("commit"), "pairing commitment")
for t in v["sealed"] as! [[String: Any]] {
    let dir = t["dir"] as! String, seq = t["seq"] as! Int, payload = t["payload"] as! String, sealed = t["sealed"] as! String
    same(LinkCrypto.seal(session, dir, seq, payload), sealed, "sealed \(payload)")
    same(LinkCrypto.open(session, dir, seq, sealed) ?? "(refused)", payload, "opened \(payload)")
    check(LinkCrypto.open(session, dir == "p2m" ? "m2p" : "p2m", seq, sealed) == nil, "\(payload) refused in the other direction")
    check(LinkCrypto.open(session, dir, seq + 1, sealed) == nil, "\(payload) refused at another sequence number")
    var bytes = Data(base64Encoded: sealed)!; bytes[0] ^= 1
    check(LinkCrypto.open(session, dir, seq, bytes.base64EncodedString()) == nil, "changed \(payload) refused")
}
check(LinkCrypto.open(session, "p2m", 1, "not base64!") == nil && LinkCrypto.open(session, "p2m", 1, "AAAA") == nil, "garbage refused")
check(LinkCrypto.same("abc", "abc") && !LinkCrypto.same("abc", "abd") && !LinkCrypto.same("abc", "ab"), "constant-time compare")
check(LinkCrypto.random(16).count == 32 && LinkCrypto.random(16) != LinkCrypto.random(16), "nonces are 16 random bytes")

// Local network only.
for ip: [UInt8] in [[192, 168, 0, 7], [10, 1, 2, 3], [172, 16, 0, 1], [172, 31, 255, 1], [169, 254, 3, 4], [127, 0, 0, 1], [100, 64, 0, 1]] {
    check(LocalNetwork.allows(ip), "allows \(ip)")
}
for ip: [UInt8] in [[8, 8, 8, 8], [172, 32, 0, 1], [100, 128, 0, 1], [192, 169, 0, 1], [1, 2, 3]] {
    check(!LocalNetwork.allows(ip), "refuses \(ip)")
}
let v6 = { (p: [UInt8]) in p + [UInt8](repeating: 0, count: 16 - p.count) }
check(LocalNetwork.allows(v6([0xFE, 0x80])), "allows fe80::")
check(LocalNetwork.allows(v6([0xFD, 0x12])), "allows fd12::")
check(LocalNetwork.allows([UInt8](repeating: 0, count: 15) + [1]), "allows ::1")
check(LocalNetwork.allows([UInt8](repeating: 0, count: 10) + [0xFF, 0xFF, 192, 168, 1, 2]), "allows ::ffff:192.168.1.2")
check(!LocalNetwork.allows([UInt8](repeating: 0, count: 10) + [0xFF, 0xFF, 8, 8, 8, 8]), "refuses ::ffff:8.8.8.8")
check(!LocalNetwork.allows(v6([0x20, 0x01, 0x0d, 0xb8])), "refuses 2001:db8::")

// Releases: the real signed 2.7.0 manifest verifies; any change to it doesn't.
let manifest = try! Data(contentsOf: fixtures.appendingPathComponent("latest.json"))
let sig = try! String(contentsOf: fixtures.appendingPathComponent("latest.json.sig"), encoding: .utf8)
check(Updater.verify(manifest, signature: sig), "signed manifest verifies")
var tampered = manifest; tampered[tampered.count - 5] ^= 1
check(!Updater.verify(tampered, signature: sig), "changed manifest refused")
check(!Updater.verify(manifest, signature: "not base64!"), "garbage signature refused")
check(Updater.newer("2.7.1", than: "2.7.0") && Updater.newer("2.10.0", than: "2.9.9") && Updater.newer("3.0", than: "2.99.99"), "newer versions")
check(!Updater.newer("2.7.0", than: "2.7.0") && !Updater.newer("2.6.9", than: "2.7.0") && !Updater.newer("2.7", than: "2.7.0"), "same or older versions")

runSoundRunsTests()
runLinkServerTests()

print("\(passed) passed, \(failed) failed")
exit(failed == 0 ? 0 : 1)
