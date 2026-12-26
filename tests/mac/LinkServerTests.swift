// End-to-end tests of the Mac's link server (PCLink): the real server runs on a spare local port, with
// its own settings and key folder, and these tests act as a PC over TCP. Covers pairing, the
// handshake, encrypted messages, replays and tampering, limits, and unlinking from either side.
// (Discovery and Bluetooth are off here: the installed app may be using them.)
import Foundation
import CryptoKit

/// A minimal PC: one TCP connection, line by line, with a read timeout.
final class TestPC {
    private let fd: Int32
    private var buf = Data()

    init?(port: UInt16) {
        fd = socket(AF_INET, SOCK_STREAM, 0)
        var addr = sockaddr_in()
        addr.sin_family = sa_family_t(AF_INET)
        addr.sin_port = port.bigEndian
        addr.sin_addr.s_addr = inet_addr("127.0.0.1")
        let ok = withUnsafePointer(to: &addr) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { connect(fd, $0, socklen_t(MemoryLayout<sockaddr_in>.size)) }
        }
        guard ok == 0 else { close(fd); return nil }
    }
    deinit { close(fd) }

    func send(_ line: String) { _ = (line + "\n").withCString { write(fd, $0, strlen($0)) } }
    func sendRaw(_ d: Data) { _ = d.withUnsafeBytes { write(fd, $0.baseAddress, d.count) } }

    /// The next line, or nil if the server closed the connection or nothing came in time.
    func line(timeout: Double = 3) -> String? {
        let end = Date().addingTimeInterval(timeout)
        while true {
            if let nl = buf.firstIndex(of: 0x0A) {
                let l = String(decoding: buf[buf.startIndex..<nl], as: UTF8.self)
                buf = Data(buf[(nl + 1)...])
                return l
            }
            let left = end.timeIntervalSinceNow
            guard left > 0 else { return nil }
            var tv = timeval(tv_sec: Int(left), tv_usec: Int32((left - Double(Int(left))) * 1_000_000))
            setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))
            var chunk = [UInt8](repeating: 0, count: 4096)
            let n = read(fd, &chunk, chunk.count)
            if n <= 0 { return nil }
            buf.append(contentsOf: chunk[0..<n])
        }
    }

    /// True once the server has closed this connection (reads end), skipping lines it sent first.
    func closedByServer(timeout: Double = 3) -> Bool {
        let end = Date().addingTimeInterval(timeout)
        while end.timeIntervalSinceNow > 0 {
            var tv = timeval(tv_sec: 0, tv_usec: 200_000)
            setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))
            var chunk = [UInt8](repeating: 0, count: 4096)
            let n = read(fd, &chunk, chunk.count)
            if n == 0 { return true }
            if n < 0 && errno != EAGAIN && errno != EWOULDBLOCK { return true }
        }
        return false
    }
}

/// Settings kept in memory only, so tests never write to macOS preferences.
final class MemoryDefaults: UserDefaults, @unchecked Sendable {
    private var store: [String: Any] = [:]
    private let lock = NSLock()
    override func object(forKey k: String) -> Any? { lock.withLock { store[k] } }
    override func set(_ v: Any?, forKey k: String) { lock.withLock { store[k] = v } }
    override func removeObject(forKey k: String) { lock.withLock { store[k] = nil } }
    override func string(forKey k: String) -> String? { object(forKey: k) as? String }
    override func dictionary(forKey k: String) -> [String: Any]? { object(forKey: k) as? [String: Any] }
}

/// What the PC side computes while pairing: same formula as windows/LinkCrypto.DeriveKey.
func pcPairKey(_ pc: P256.KeyAgreement.PrivateKey, macPub: Data) -> Data {
    let mac = try! P256.KeyAgreement.PublicKey(x963Representation: macPub)
    let z = try! pc.sharedSecretFromKeyAgreement(with: mac).withUnsafeBytes { Data($0) }
    var h = SHA256()
    h.update(data: z)
    h.update(data: Data(LinkCrypto.pairLabel.utf8))
    h.update(data: macPub)
    h.update(data: pc.publicKey.x963Representation)
    return Data(h.finalize())
}

/// Thread-safe box for what the server reports on the main thread.
final class Seen: @unchecked Sendable {
    private let lock = NSLock()
    private var _pair: (PairRequest, (Bool) -> Void)?
    private var _state: PeerState?
    private var _lock: (String, Double)?
    private var _take = 0
    var pair: (PairRequest, (Bool) -> Void)? { get { lock.withLock { _pair } } set { lock.withLock { _pair = newValue } } }
    var state: PeerState? { get { lock.withLock { _state } } set { lock.withLock { _state = newValue } } }
    var lockMsg: (String, Double)? { get { lock.withLock { _lock } } set { lock.withLock { _lock = newValue } } }
    var take: Int { get { lock.withLock { _take } } set { lock.withLock { _take = newValue } } }
}

/// Waits (off the main thread) until the condition holds.
func waitFor(_ timeout: Double = 3, _ cond: () -> Bool) -> Bool {
    let end = Date().addingTimeInterval(timeout)
    while Date() < end { if cond() { return true }; usleep(20_000) }
    return cond()
}

func onMain<T>(_ f: @escaping () -> T) -> T {
    var r: T!
    DispatchQueue.main.sync { r = f() }
    return r
}

func runLinkServerTests() {
    let defaults = MemoryDefaults(suiteName: nil)!
    let keys = FileManager.default.temporaryDirectory.appendingPathComponent("soundbaton-link-tests-\(getpid())")
    LinkKeys.folderOverride = keys
    defer { try? FileManager.default.removeItem(at: keys) }

    let port = UInt16(40000 + Int(getpid()) % 20000)
    let link = PCLink(defaults: defaults, tcpPort: port)
    let seen = Seen()
    link.onPairRequest = { req, answer in seen.pair = (req, answer) }
    link.onPairRequestGone = { _ in seen.pair = nil }
    link.onPeerState = { seen.state = $0 }
    link.onLock = { v, t in seen.lockMsg = (v, t) }
    link.onTake = { seen.take += 1 }
    link.start(discovery: false, bluetooth: false)

    var done = false
    DispatchQueue.global().async {
        defer { DispatchQueue.main.async { done = true } }
        guard waitFor(3, { TestPC(port: port) != nil }) else { check(false, "link server listening"); return }
        let macId = link.macId

        // Strangers.
        do {
            let pc = TestPC(port: port)!
            pc.send("HELLO2 0123456789abcdef \(LinkCrypto.random(16))")
            same(pc.line() ?? "(nothing)", "UNPAIRED", "unknown PC is told it isn't linked")
            check(pc.closedByServer(), "and is disconnected")
        }
        do {
            let pc = TestPC(port: port)!
            pc.send("HELLO")
            check(pc.closedByServer(), "unknown first line closes the connection")
        }
        do {
            let pc = TestPC(port: port)!
            pc.sendRaw(Data(repeating: 0x41, count: 17_000))
            check(pc.closedByServer(), "a line over 16 KB closes the connection")
        }

        let name = Data("Test\u{7}PC\nnext".utf8).base64EncodedString()
        func pub(_ k: P256.KeyAgreement.PrivateKey) -> Data { k.publicKey.x963Representation }

        // A PC that reveals a different key from the one it committed to is dropped, and nothing shows.
        do {
            let cheat = TestPC(port: port)!
            cheat.send("PAIR2 0f0f0f0f0f0f0f0f \(name) \(LinkCrypto.commit(pub(P256.KeyAgreement.PrivateKey())))")
            check((cheat.line() ?? "").hasPrefix("PAIRKEY "), "PAIR2 is answered with PAIRKEY")
            cheat.send("PAIRPUB \(pub(P256.KeyAgreement.PrivateKey()).base64EncodedString())")
            check(cheat.closedByServer(), "a key that doesn't match the commitment closes the connection")
            check(seen.pair == nil, "and no link request is shown")
        }
        do {
            let old = TestPC(port: port)!
            old.send("PAIR 0f0f0f0f0f0f0f0f \(name) \(pub(P256.KeyAgreement.PrivateKey()).base64EncodedString())")
            check(old.closedByServer(), "the old PAIR without a commitment is refused")
        }

        // Pairing, approved.
        let pcId = "a1b2c3d4e5f60718"
        let pcKey = P256.KeyAgreement.PrivateKey()
        let pairing = TestPC(port: port)!
        pairing.send("PAIR2 \(pcId) \(name) \(LinkCrypto.commit(pub(pcKey)))")
        let pk = (pairing.line() ?? "").split(separator: " ").map(String.init)
        check(pk.count == 3 && pk[0] == "PAIRKEY" && pk[1] == macId, "PAIR2 is answered with PAIRKEY")
        guard pk.count == 3, let macPub = Data(base64Encoded: pk[2]) else { return }
        check(seen.pair == nil, "no link request before the PC reveals its key")
        pairing.send("PAIRPUB \(pub(pcKey).base64EncodedString())")
        let key = pcPairKey(pcKey, macPub: macPub)
        check(waitFor { seen.pair != nil }, "the Mac shows a link request")
        if let (req, _) = seen.pair {
            same(req.code, LinkCrypto.code(key), "both sides show the same code")
            same(req.pcName, "TestPCnext", "control characters are removed from the PC's name")
        }
        do {
            let other = TestPC(port: port)!
            other.send("PAIR2 99887766 \(name) \(LinkCrypto.commit(pub(P256.KeyAgreement.PrivateKey())))")
            same(other.line() ?? "(nothing)", "PAIRBUSY", "a second request while one is open is refused")
        }
        if let (_, answer) = seen.pair { DispatchQueue.main.async { answer(true) } }
        same(pairing.line() ?? "(nothing)", "PAIROK \(LinkCrypto.hex(LinkCrypto.hmac(key, "pair-ok", macId, pcId)))", "approved: PAIROK with proof")
        check(waitFor { onMain { link.pairedPCs[pcId] != nil } }, "the PC is listed as linked")
        check(LinkKeys.load(pcId) == key, "the key is saved")
        let keyFile = keys.appendingPathComponent("\(pcId).key")
        let perms = (try? FileManager.default.attributesOfItem(atPath: keyFile.path))?[.posixPermissions] as? Int
        check(perms == 0o600, "the key file is readable by this user only")

        // A full session.
        func session() -> (TestPC, Data)? {
            let pc = TestPC(port: port)!
            let nP = LinkCrypto.random(16)
            pc.send("HELLO2 \(pcId) \(nP)")
            let c = (pc.line() ?? "").split(separator: " ").map(String.init)
            guard c.count == 4, c[0] == "CHALLENGE", c[1] == macId,
                  LinkCrypto.same(c[3], LinkCrypto.hex(LinkCrypto.hmac(key, "mac", nP, c[2]))) else { return nil }
            pc.send("PROVE \(LinkCrypto.hex(LinkCrypto.hmac(key, "pc", nP, c[2])))")
            return (pc, LinkCrypto.hmac(key, "session", nP, c[2]))
        }
        func signed(_ s: Data, _ seq: Int, _ payload: String) -> String { "E \(seq) \(LinkCrypto.seal(s, "p2m", seq, payload))" }

        guard let (pc, s) = session() else { check(false, "handshake: the Mac proves it holds the key"); return }
        check(true, "handshake: the Mac proves it holds the key")
        check(waitFor { onMain { !link.peers.isEmpty } }, "the PC shows as online")
        pc.send(signed(s, 1, "STATE 1 50 60 170 1 1"))
        check(waitFor { seen.state != nil }, "signed STATE arrives")
        if let st = seen.state {
            check(st.hasAirPods && st.left == 50 && st.right == 60 && st.caseLevel == nil && st.playing && st.inCall, "STATE values (and 170% refused)")
        }
        pc.send(signed(s, 2, "LOCK pc 1765432100000"))
        check(waitFor { seen.lockMsg?.0 == "pc" && seen.lockMsg?.1 == 1765432100000 }, "signed LOCK arrives")
        DispatchQueue.main.async { link.send("TAKE") }
        let takeLine = pc.line() ?? ""
        let take = takeLine.split(separator: " ").map(String.init)
        check(take.count == 3 && take[0] == "E" && LinkCrypto.open(s, "m2p", Int(take[1]) ?? -1, take[2]) == "TAKE", "the Mac's messages are sealed with the session key")
        check(!takeLine.contains("TAKE"), "and can't be read on the network")
        pc.send(signed(s, 3, "TAKE"))
        check(waitFor { seen.take == 1 }, "signed TAKE arrives")
        pc.send(signed(s, 3, "TAKE"))
        check(pc.closedByServer(), "a replayed message closes the session")
        check(seen.take == 1, "and isn't acted on")

        if let (newer, _) = session() {
            check(waitFor { onMain { link.peers.count == 1 } }, "one session per PC")
            if let (newest, _) = session() {
                check(newer.closedByServer(), "a new session from the same PC replaces the old one")
                check(waitFor { onMain { link.peers.count == 1 } }, "the PC is counted once")
                _ = newest
            }
        }
        if let (pc2, s2) = session() {
            pc2.send("E 1 \(LinkCrypto.seal(Data(repeating: 7, count: 32), "p2m", 1, "TAKE"))")
            check(pc2.closedByServer(), "a message sealed with another key closes the session")
            _ = s2
        }
        if let (pc3, s3) = session() {
            pc3.send(signed(s3, 2, "TAKE"))
            check(pc3.closedByServer(), "a skipped sequence number closes the session")
        }
        do {
            let bad = TestPC(port: port)!
            bad.send("HELLO2 \(pcId) \(LinkCrypto.random(16))")
            _ = bad.line()
            bad.send("PROVE \(String(repeating: "ab", count: 32))")
            check(bad.closedByServer(), "a wrong PROVE closes the connection")
        }

        // At most 8 connections at once, but idle ones can't lock the PC out: the oldest makes way.
        var idle: [TestPC] = []
        for _ in 0..<8 { if let c = TestPC(port: port) { idle.append(c) } }
        usleep(300_000)
        if let (full, _) = session() {
            check(true, "with 8 idle connections open, the PC still gets in")
            check(idle.first?.closedByServer() == true, "the oldest idle connection made way")
            _ = full
        } else { check(false, "with 8 idle connections open, the PC still gets in") }
        idle.removeAll()
        usleep(500_000)

        // Unlinked from the PC.
        if let (pc4, s4) = session() {
            pc4.send(signed(s4, 1, "UNPAIR"))
            check(waitFor { onMain { link.pairedPCs[pcId] == nil } }, "UNPAIR from the PC removes it on the Mac")
            check(LinkKeys.load(pcId) == nil, "and deletes its key")
            let again = TestPC(port: port)!
            again.send("HELLO2 \(pcId) \(LinkCrypto.random(16))")
            same(again.line() ?? "(nothing)", "UNPAIRED", "it's then a stranger")
        } else { check(false, "session for UNPAIR") }

        // Declined, then a pause before the next request.
        let decl = TestPC(port: port)!
        let declKey = P256.KeyAgreement.PrivateKey()
        decl.send("PAIR2 1122334455667788 \(name) \(LinkCrypto.commit(pub(declKey)))")
        _ = decl.line()
        decl.send("PAIRPUB \(pub(declKey).base64EncodedString())")
        check(waitFor { seen.pair != nil }, "second link request shown")
        if let (_, answer) = seen.pair { DispatchQueue.main.async { answer(false) } }
        same(decl.line() ?? "(nothing)", "PAIRNO", "declined: PAIRNO")
        let soon = TestPC(port: port)!
        soon.send("PAIR2 1122334455667788 \(name) \(LinkCrypto.commit(pub(P256.KeyAgreement.PrivateKey())))")
        same(soon.line() ?? "(nothing)", "PAIRBUSY", "a new request right after declining waits")
        check(onMain { link.pairedPCs["1122334455667788"] == nil }, "a declined PC isn't linked")

        // A PC that goes silent (asleep, out of range) without a goodbye stops showing as online; one
        // that answers its pings stays. A second server, pinging every 0.2 s.
        let quietId = "00112233445566aa", quietKey = Data(repeating: 9, count: 32)
        LinkKeys.save(quietKey, for: quietId)
        let quietDefaults = MemoryDefaults(suiteName: nil)!
        quietDefaults.set([quietId: "Quiet PC"], forKey: "pairedPCs")
        let port2 = port - 20000                                 // away from the ports of tests running at the same time
        let link2 = onMain { () -> PCLink in
            let l = PCLink(defaults: quietDefaults, tcpPort: port2, pingEvery: 0.2)
            l.start(discovery: false, bluetooth: false)
            return l
        }
        _ = waitFor(3) { TestPC(port: port2) != nil }
        func quietSession() -> (TestPC, Data)? {
            guard let pc = TestPC(port: port2) else { return nil }
            let nP = LinkCrypto.random(16)
            pc.send("HELLO2 \(quietId) \(nP)")
            let c = (pc.line() ?? "").split(separator: " ").map(String.init)
            guard c.count == 4 else { return nil }
            pc.send("PROVE \(LinkCrypto.hex(LinkCrypto.hmac(quietKey, "pc", nP, c[2])))")
            return (pc, LinkCrypto.hmac(quietKey, "session", nP, c[2]))
        }
        if let (alive, k) = quietSession() {
            var seq = 0
            let end = Date().addingTimeInterval(1.6)          // eight pings
            while Date() < end, alive.line(timeout: 1) != nil { seq += 1; alive.send(signed(k, seq, "PONG")) }
            check(seq >= 6 && onMain { link2.peers == ["Quiet PC"] }, "a PC that answers its pings stays online")
            check(alive.closedByServer(timeout: 2), "once it goes silent it's disconnected")
            check(waitFor { onMain { link2.peers.isEmpty } }, "and no longer shows as online")
        } else { check(false, "session with the second server") }
    }
    while !done { RunLoop.main.run(until: Date().addingTimeInterval(0.05)) }
}
