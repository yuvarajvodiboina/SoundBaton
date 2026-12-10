// Release signing for SoundBaton updates (ECDSA P-256, raw r||s signatures).
//
//   swift tools/release-sign.swift keygen          new key pair: private key (keep secret) + public key
//   swift tools/release-sign.swift sign <file>     signature of <file>, base64; key from RELEASE_SIGNING_KEY
//   swift tools/release-sign.swift verify <file> <sig-file> <public-key-base64>
//
// The apps embed the public key and refuse any update whose manifest signature doesn't match.
import CryptoKit
import Foundation

func fail(_ s: String) -> Never { FileHandle.standardError.write((s + "\n").data(using: .utf8)!); exit(1) }
let args = CommandLine.arguments
guard args.count >= 2 else { fail("usage: keygen | sign <file> | verify <file> <sig-file> <public-key>") }

switch args[1] {
case "keygen":
    let k = P256.Signing.PrivateKey()
    print("private: \(k.rawRepresentation.base64EncodedString())")
    print("public:  \(k.publicKey.rawRepresentation.base64EncodedString())")
case "sign" where args.count == 3:
    guard let b64 = ProcessInfo.processInfo.environment["RELEASE_SIGNING_KEY"],
          let raw = Data(base64Encoded: b64.trimmingCharacters(in: .whitespacesAndNewlines)),
          let key = try? P256.Signing.PrivateKey(rawRepresentation: raw) else { fail("RELEASE_SIGNING_KEY missing or invalid") }
    guard let data = FileManager.default.contents(atPath: args[2]) else { fail("can't read \(args[2])") }
    print((try! key.signature(for: data)).rawRepresentation.base64EncodedString())
case "verify" where args.count == 5:
    guard let data = FileManager.default.contents(atPath: args[2]),
          let sigText = try? String(contentsOfFile: args[3], encoding: .utf8),
          let sig = Data(base64Encoded: sigText.trimmingCharacters(in: .whitespacesAndNewlines)),
          let pubRaw = Data(base64Encoded: args[4]),
          let pub = try? P256.Signing.PublicKey(rawRepresentation: pubRaw),
          let s = try? P256.Signing.ECDSASignature(rawRepresentation: sig) else { fail("bad input") }
    if pub.isValidSignature(s, for: data) { print("OK") } else { fail("signature does NOT match") }
default:
    fail("usage: keygen | sign <file> | verify <file> <sig-file> <public-key>")
}
