// Secure link to SoundBaton on the Windows PC, over Wi-Fi (TCP) or Bluetooth LE (see LinkBLE.swift).
//
// Discovery: the PC broadcasts "SOUNDBATON-DISCOVER2 <pcId>" on UDP 47820; this Mac answers
//            "SOUNDBATON-MAC2 47821 <macId> <base64 name>".
// Pairing (once per PC): "PAIR pcId name pcPub" -> "PAIRKEY macId macPub" (P-256 ECDH). Both screens
//            show the same 6-digit code; you click Link here -> "PAIROK proof". The key is kept in a private file (LinkKeys).
// Every connection: "HELLO2 pcId nonceP" -> "CHALLENGE macId nonceM proofMac" -> "PROVE proofPc".
// After that every line is "M <seq> <hmac> <payload>", so nobody else on the network can send
// commands or replay old ones. Payloads: CALL-START, CALL-END, PING/PONG, HANDOFF yes|no, WANT,
// TAKE, LOCK v ms, STATE has L R C playing, VIA auto|wifi|bluetooth ms, UNPAIR.
// Unknown payloads are ignored, so an older app on the other side keeps working.

import Foundation
import Network
import CryptoKit
import Security

enum LinkCrypto {
    static let pairLabel = "SoundBaton pair v1"

    static func hmac(_ key: Data, _ parts: String...) -> Data {
        Data(HMAC<SHA256>.authenticationCode(for: Data(parts.joined(separator: "|").utf8), using: SymmetricKey(data: key)))
    }
    static func hex(_ d: Data) -> String { d.map { String(format: "%02x", $0) }.joined() }
    static func random(_ n: Int) -> String {
        var b = [UInt8](repeating: 0, count: n)
        _ = SecRandomCopyBytes(kSecRandomDefault, n, &b)
        return hex(Data(b))
    }
    /// Constant-time string compare.
    static func same(_ a: String, _ b: String) -> Bool {
        let x = Array(a.utf8), y = Array(b.utf8)
        guard x.count == y.count else { return false }
        var diff: UInt8 = 0
        for i in 0..<x.count { diff |= x[i] ^ y[i] }
        return diff == 0
    }
    /// The 6-digit code both screens show while pairing.
    static func code(_ key: Data) -> String {
        let v = hmac(key, "code").prefix(4).reduce(UInt32(0)) { $0 << 8 | UInt32($1) }
        return String(format: "%06u", v % 1_000_000)
    }
    static func tag(_ session: Data, _ dir: String, _ seq: Int, _ payload: String) -> String {
        String(hex(hmac(session, dir, String(seq), payload)).prefix(32))
    }
    /// Same derivation as the PC: SHA256(ECDH x || label || macPub || pcPub).
    static func pairKey(_ mine: P256.KeyAgreement.PrivateKey, pcPub: Data) throws -> Data {
        let other = try P256.KeyAgreement.PublicKey(x963Representation: pcPub)
        let z = try mine.sharedSecretFromKeyAgreement(with: other).withUnsafeBytes { Data($0) }
        var h = SHA256()
        h.update(data: z)
        h.update(data: Data(pairLabel.utf8))
        h.update(data: mine.publicKey.x963Representation)
        h.update(data: pcPub)
        return Data(h.finalize())
    }
}

/// Pairing keys, one Keychain item per PC.
/// The PC link keys. Kept in a file only this user can read (~/Library/Application Support/
/// SoundBaton/link-keys), not the Keychain: the Keychain ties each item to the exact app signature,
/// so every update of a build that isn't signed with an Apple Developer ID showed an "allow access?"
/// prompt and stalled the link until someone answered it. Keys saved by older versions in the
/// Keychain are moved over once.
enum LinkKeys {
    private static let service = "SoundBaton PC link"          // old Keychain location (migration only)
    private static func query(_ pcId: String) -> [CFString: Any] {
        [kSecClass: kSecClassGenericPassword, kSecAttrService: service, kSecAttrAccount: pcId]
    }

    private static var folder: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("SoundBaton/link-keys", isDirectory: true)
    }
    private static func file(_ pcId: String) -> URL {
        let safe = pcId.filter { $0.isLetter || $0.isNumber || $0 == "-" }
        return folder.appendingPathComponent((safe.isEmpty ? "pc" : safe) + ".key")
    }

    private static func writeFile(_ key: Data, _ pcId: String) -> Bool {
        let fm = FileManager.default
        do {
            try fm.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
            try fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
            let url = file(pcId)
            try? fm.removeItem(at: url)
            guard fm.createFile(atPath: url.path, contents: key, attributes: [.posixPermissions: 0o600]) else { return false }
            return true
        } catch { Log.write("PC link: couldn't save the link key (\(error.localizedDescription))"); return false }
    }

    static func save(_ key: Data, for pcId: String) {
        lock.lock(); cache[pcId] = key; known[pcId] = nil; lock.unlock()
        if !writeFile(key, pcId) { Log.write("PC link: link key kept in memory only") }
        SecItemDelete(query(pcId) as CFDictionary)              // no stale Keychain copy
    }

    enum Result { case key(Data), missing, unavailable(OSStatus) }
    private static var cache: [String: Data] = [:]
    private static let lock = NSLock()
    private static var fetching: Set<String> = []
    private static var known: [String: Result] = [:]

    /// Never blocks. `.missing` only when there's really no key for this PC; never unlink over anything else.
    static func read(_ pcId: String) -> Result {
        lock.lock()
        if let k = cache[pcId] { lock.unlock(); return .key(k) }
        lock.unlock()
        if let d = try? Data(contentsOf: file(pcId)), !d.isEmpty {
            lock.lock(); cache[pcId] = d; lock.unlock()
            return .key(d)
        }
        // Not in a file yet: an older version may have it in the Keychain. Move it over in the
        // background (that one read may still need an "allow access?" answer, once).
        lock.lock()
        if let r = known.removeValue(forKey: pcId) { lock.unlock(); return r }
        let start = fetching.insert(pcId).inserted
        lock.unlock()
        if start { migrate(pcId) }
        return .unavailable(errSecInteractionNotAllowed)
    }

    /// Kept for callers that warm the cache at launch.
    static func prefetch(_ pcId: String) { _ = read(pcId) }

    private static func migrate(_ pcId: String) {
        DispatchQueue.global(qos: .userInitiated).async {
            var q = query(pcId)
            q[kSecReturnData] = true
            q[kSecMatchLimit] = kSecMatchLimitOne
            var out: CFTypeRef?
            let r = SecItemCopyMatching(q as CFDictionary, &out)
            var moved: Data?
            lock.lock()
            fetching.remove(pcId)
            if r == errSecSuccess, let d = out as? Data { cache[pcId] = d; moved = d }
            else if r == errSecItemNotFound { known[pcId] = .missing }
            else { Log.write("PC link: couldn't read the old link key from the Keychain (\(r))") }
            lock.unlock()
            if let d = moved, writeFile(d, pcId) {
                SecItemDelete(query(pcId) as CFDictionary)
                Log.write("PC link: moved the link key out of the Keychain")
            }
        }
    }

    static func load(_ pcId: String) -> Data? { if case .key(let k) = read(pcId) { return k }; return nil }
    static func delete(_ pcId: String) {
        lock.lock(); cache[pcId] = nil; known[pcId] = nil; lock.unlock()
        try? FileManager.default.removeItem(at: file(pcId))
        SecItemDelete(query(pcId) as CFDictionary)
    }
}

/// playing = the PC is playing sound through the AirPods right now.
struct PeerState { let hasAirPods: Bool; let left: Int?; let right: Int?; let caseLevel: Int?; let at: Date; var playing = false }

struct PairRequest: Identifiable, Equatable { let id: String; let pcName: String; let code: String }

final class PCLink {
    static let udpPort: UInt16 = 47820, tcpPort: UInt16 = 47821

    private struct Conn {
        let conn: LinkWire
        var pcId = "", name = ""
        var nonceP = "", nonceM = ""
        var key: Data?
        var session: Data?
        var sendSeq = 0, recvSeq = 0
        var pairing = false
    }

    private let q = DispatchQueue(label: "pclink")
    private var listener: NWListener?
    private var conns: [ObjectIdentifier: Conn] = [:]          // q only
    private var pinger: DispatchSourceTimer?
    private var pairingOpen = false                            // q only
    private var lastPairDenied = Date.distantPast              // q only
    private var pending: ((Bool) -> Void)?                     // main only
    private var pendingNo = 0

    let macId: String
    let macName: String
    private(set) var peers: [String] = []                      // main only: names of linked PCs online
    private(set) var peerVia = ""                              // main only: "Wi-Fi" / "Bluetooth" for the live link
    private(set) var pairedPCs: [String: String]               // main only: pcId -> name

    var onChange: () -> Void = {}
    var onWant: () -> Void = {}
    var onTake: () -> Void = {}
    var onLock: (String, Double) -> Void = { _, _ in }
    var onVia: (String, Double) -> Void = { _, _ in }          // the PC changed "Connect over"
    var onPeerState: (PeerState) -> Void = { _ in }
    var onLinked: () -> Void = {}                              // a PC just linked: send it our state
    /// A PC asks to link. Show the code; call the answer with true to link. Main thread.
    var onPairRequest: (PairRequest, @escaping (Bool) -> Void) -> Void = { _, a in a(false) }
    var onPairRequestGone: (String) -> Void = { _ in }

    init() {
        let d = UserDefaults.standard
        if let id = d.string(forKey: "macId") { macId = id } else { macId = LinkCrypto.random(8); d.set(macId, forKey: "macId") }
        macName = Host.current().localizedName ?? "Mac"
        pairedPCs = d.dictionary(forKey: "pairedPCs") as? [String: String] ?? [:]
    }

    private var pairedSnapshot: [String: String] = [:]          // q copy of pairedPCs

    func start() {
        q.sync { pairedSnapshot = pairedPCs }
        for id in pairedPCs.keys { LinkKeys.prefetch(id) }      // read keys now, off the link queue
        startDiscoveryResponder()
        q.async { self.startBluetooth() }
        do {
            let l = try NWListener(using: .tcp, on: NWEndpoint.Port(rawValue: Self.tcpPort)!)
            l.newConnectionHandler = { [weak self] c in self?.accept(c) }
            l.stateUpdateHandler = { st in if case .failed(let e) = st { Log.write("PC link: listener failed: \(e)") } }
            l.start(queue: q)
            listener = l
        } catch { Log.write("PC link: can't listen on \(Self.tcpPort): \(error)") }
        let t = DispatchSource.makeTimerSource(queue: q)
        t.schedule(deadline: .now() + 10, repeating: 10)
        t.setEventHandler { [weak self] in self?.sendNow("PING") }
        t.resume()
        pinger = t
    }

    // MARK: Sending

    /// Asks the PC to give up the AirPods for a call; completion(true) if it had them and let go.
    func requestHandoff(_ completion: @escaping (Bool) -> Void) {
        guard !peers.isEmpty else { completion(false); return }
        pending = completion; pendingNo = 0
        send("CALL-START")
        DispatchQueue.main.asyncAfter(deadline: .now() + 6) { [weak self] in
            if let p = self?.pending { self?.pending = nil; p(false) }
        }
    }

    func send(_ payload: String) { q.async { self.sendNow(payload) } }

    private func sendNow(_ payload: String) {
        for (id, var c) in conns {
            guard let s = c.session else { continue }
            c.sendSeq += 1
            conns[id] = c
            raw(c.conn, "M \(c.sendSeq) \(LinkCrypto.tag(s, "m2p", c.sendSeq, payload)) \(payload)")
        }
    }

    private func raw(_ c: LinkWire, _ line: String, then: (() -> Void)? = nil) {
        c.write(Data((line + "\n").utf8), then: then)
    }

    /// Unlinks a PC: tells it (if online) and forgets its key.
    func forget(_ pcId: String) {
        q.async {
            for (id, var c) in self.conns where c.pcId == pcId {
                if let s = c.session {
                    c.sendSeq += 1
                    self.conns[id] = c
                    self.raw(c.conn, "M \(c.sendSeq) \(LinkCrypto.tag(s, "m2p", c.sendSeq, "UNPAIR")) UNPAIR") { self.q.async { self.drop(c.conn) } }
                }
            }
            self.unpair(pcId)
        }
    }

    private func unpair(_ pcId: String) {          // q
        LinkKeys.delete(pcId)
        pairedSnapshot[pcId] = nil
        let snap = pairedSnapshot
        DispatchQueue.main.async {
            self.pairedPCs = snap
            UserDefaults.standard.set(snap, forKey: "pairedPCs")
            self.onChange()
        }
    }

    // MARK: Connections

    private func accept(_ c: NWConnection) {
        guard conns.count < 8 else { c.cancel(); return }
        let w = TCPWire(c)
        register(w)
        c.stateUpdateHandler = { [weak self] st in
            switch st { case .failed, .cancelled: self?.drop(w); default: break }
        }
        c.start(queue: q)
        receive(w, Data())
    }

    private func register(_ w: LinkWire) {
        conns[ObjectIdentifier(w)] = Conn(conn: w)
        // Anyone who hasn't proved themselves (or started pairing) within 15 s is dropped.
        q.asyncAfter(deadline: .now() + 15) { [weak self, weak w] in
            guard let self, let w, let x = self.conns[ObjectIdentifier(w)], x.session == nil, !x.pairing else { return }
            self.drop(w)
        }
    }

    /// Splits incoming bytes into lines and handles them. False once the connection is gone.
    private func feed(_ w: LinkWire, _ buf: inout Data) -> Bool {
        if buf.count > 16384 { drop(w); return false }
        while let nl = buf.firstIndex(of: 0x0A) {
            let line = String(decoding: buf.subdata(in: buf.startIndex..<nl), as: UTF8.self)
                .trimmingCharacters(in: .whitespacesAndNewlines)
            buf = buf.subdata(in: (nl + 1)..<buf.endIndex)
            handle(line, w)
            if conns[ObjectIdentifier(w)] == nil { return false }
        }
        return true
    }

    private func receive(_ w: TCPWire, _ buffer: Data) {
        w.c.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] data, _, done, err in
            guard let self else { return }
            var buf = buffer
            if let data { buf.append(data) }
            guard self.feed(w, &buf) else { return }
            if done || err != nil { self.drop(w); return }
            self.receive(w, buf)
        }
    }

    // MARK: Bluetooth

    private var ble: BLELinkServer?
    private var bleWires: [UUID: BLEWire] = [:]                 // q only, by central

    private func startBluetooth() {
        let server = BLELinkServer(queue: q, macId: macId, macName: macName)
        server.onData = { [weak self, weak server] central, data in
            guard let self, let server else { return }
            var w = self.bleWires[central.identifier]
            // A PC that left without unsubscribing and came back starts with HELLO2 / PAIR:
            // that's a new connection, so retire the old one quietly and drop what was queued for it.
            if let old = w, old.buffer.isEmpty,
               data.starts(with: Data("HELLO2 ".utf8)) || data.starts(with: Data("PAIR ".utf8)),
               let x = self.conns[ObjectIdentifier(old)], x.session != nil || x.pairing || !x.nonceM.isEmpty {
                self.bleWires[central.identifier] = nil
                old.gone = true
                server.reset(central)
                self.drop(old)
                w = nil
            }
            if w == nil || self.conns[ObjectIdentifier(w!)] == nil {
                guard self.conns.count < 8 else { return }
                let nw = BLEWire(central, server)
                nw.onClose = { [weak self] in self?.bleWires[central.identifier] = nil }
                self.bleWires[central.identifier] = nw
                self.register(nw)
                w = nw
            }
            guard let wire = w else { return }
            wire.buffer.append(data)
            var buf = wire.buffer
            if self.feed(wire, &buf) { wire.buffer = buf }
        }
        server.onGone = { [weak self] central in
            guard let self, let w = self.bleWires.removeValue(forKey: central.identifier) else { return }
            w.gone = true
            self.drop(w)
        }
        server.start()
        ble = server
    }

    private func handle(_ line: String, _ c: LinkWire) {
        let id = ObjectIdentifier(c)
        guard var x = conns[id] else { return }

        if let s = x.session {
            let p = line.split(separator: " ", maxSplits: 3).map(String.init)
            guard p.count == 4, p[0] == "M", let seq = Int(p[1]), seq == x.recvSeq + 1,
                  LinkCrypto.same(p[2], LinkCrypto.tag(s, "p2m", seq, p[3])) else {
                Log.write("PC link: dropped a message from \(x.name) that failed the security check")
                drop(c); return
            }
            x.recvSeq = seq
            conns[id] = x
            payload(p[3], from: x)
            return
        }

        let p = line.split(separator: " ").map(String.init)
        switch p.first ?? "" {
        case "HELLO2" where p.count == 3:
            guard pairedSnapshot[p[1]] != nil else {
                raw(c, "UNPAIRED") { self.q.async { self.drop(c) } }
                return
            }
            let key: Data
            switch LinkKeys.read(p[1]) {
            case .key(let k): key = k
            case .missing:
                Log.write("PC link: no Keychain key for \(pairedSnapshot[p[1]] ?? "a PC"); it has to link again")
                raw(c, "UNPAIRED") { self.q.async { self.drop(c) } }
                return
            case .unavailable(let r):
                // Key still being read (maybe behind an "allow access?" prompt): drop, the PC retries.
                if r != errSecInteractionNotAllowed { Log.write("PC link: couldn't read the link key from the Keychain (\(r)); will retry") }
                drop(c)
                return
            }
            x.pcId = p[1]; x.nonceP = p[2]; x.nonceM = LinkCrypto.random(16); x.key = key
            x.name = pairedSnapshot[p[1]] ?? "PC"
            conns[id] = x
            raw(c, "CHALLENGE \(macId) \(x.nonceM) \(LinkCrypto.hex(LinkCrypto.hmac(key, "mac", x.nonceP, x.nonceM)))")

        case "PROVE" where p.count == 2:
            guard let key = x.key, !x.nonceM.isEmpty,
                  LinkCrypto.same(p[1], LinkCrypto.hex(LinkCrypto.hmac(key, "pc", x.nonceP, x.nonceM))) else {
                Log.write("PC link: a connection failed the security check")
                drop(c); return
            }
            x.session = LinkCrypto.hmac(key, "session", x.nonceP, x.nonceM)
            conns[id] = x
            Log.write("PC link: \(x.name) connected over \(c.via)")
            publish()
            DispatchQueue.main.async { self.onLinked() }

        case "PAIR" where p.count == 4:
            startPairing(c, pcId: p[1], nameB64: p[2], pubB64: p[3])

        default:
            drop(c)
        }
    }

    private func startPairing(_ c: LinkWire, pcId: String, nameB64: String, pubB64: String) {
        let id = ObjectIdentifier(c)
        guard !pairingOpen, Date().timeIntervalSince(lastPairDenied) > 20 else {
            raw(c, "PAIRBUSY") { self.q.async { self.drop(c) } }
            return
        }
        guard pcId.count <= 32, pcId.allSatisfy({ $0.isHexDigit }),
              let pub = Data(base64Encoded: pubB64),
              let nameData = Data(base64Encoded: nameB64) else { drop(c); return }
        let name = String(String(decoding: nameData, as: UTF8.self).filter { !$0.isNewline }.prefix(40))
        let mine = P256.KeyAgreement.PrivateKey()
        guard let key = try? LinkCrypto.pairKey(mine, pcPub: pub) else { drop(c); return }

        pairingOpen = true
        conns[id]?.pairing = true
        raw(c, "PAIRKEY \(macId) \(mine.publicKey.x963Representation.base64EncodedString())")
        Log.write("PC link: \(name) asks to link")

        let req = PairRequest(id: LinkCrypto.random(4), pcName: name.isEmpty ? "A PC" : name, code: LinkCrypto.code(key))
        var answered = false
        let answer: (Bool) -> Void = { ok in
            self.q.async {
                guard !answered else { return }
                answered = true
                self.pairingOpen = false
                DispatchQueue.main.async { self.onPairRequestGone(req.id) }
                guard self.conns[id] != nil else { return }
                if ok {
                    LinkKeys.save(key, for: pcId)
                    self.pairedSnapshot[pcId] = req.pcName
                    let snap = self.pairedSnapshot
                    DispatchQueue.main.async {
                        self.pairedPCs = snap
                        UserDefaults.standard.set(snap, forKey: "pairedPCs")
                        self.onChange()
                    }
                    Log.write("PC link: linked with \(req.pcName)")
                    self.raw(c, "PAIROK \(LinkCrypto.hex(LinkCrypto.hmac(key, "pair-ok", self.macId, pcId)))") { self.q.async { self.drop(c) } }
                } else {
                    self.lastPairDenied = Date()
                    Log.write("PC link: link with \(req.pcName) declined")
                    self.raw(c, "PAIRNO") { self.q.async { self.drop(c) } }
                }
            }
        }
        DispatchQueue.main.async { self.onPairRequest(req, answer) }
        q.asyncAfter(deadline: .now() + 110) { answer(false) }   // nobody answered
        // If the PC gives up first, close the prompt.
        pairWatch[id] = { answer(false) }
    }

    private var pairWatch: [ObjectIdentifier: () -> Void] = [:]   // q

    private func payload(_ p: String, from x: Conn) {
        let a = p.split(separator: " ").map(String.init)
        switch a.first ?? "" {
        case "HANDOFF" where a.count == 2:
            let yes = a[1] == "yes"
            DispatchQueue.main.async {
                guard let done = self.pending else { return }
                if yes { self.pending = nil; done(true) }
                else { self.pendingNo += 1; if self.pendingNo >= self.peers.count { self.pending = nil; done(false) } }
            }
        case "WANT":
            DispatchQueue.main.async { self.onWant() }
        case "TAKE":                    // the PC sent the AirPods over ("Send to Mac")
            DispatchQueue.main.async { self.onTake() }
        case "LOCK" where a.count >= 3:
            if let t = Double(a[2]) { let v = a[1]; DispatchQueue.main.async { self.onLock(v, t) } }
        case "STATE" where a.count >= 5:
            func n(_ s: String) -> Int? { Int(s).flatMap { $0 >= 0 && $0 <= 100 ? $0 : nil } }
            let st = PeerState(hasAirPods: a[1] == "1", left: n(a[2]), right: n(a[3]), caseLevel: n(a[4]), at: Date(),
                               playing: a.count >= 6 && a[5] == "1")
            DispatchQueue.main.async { self.onPeerState(st) }
        case "VIA" where a.count >= 3:
            if let t = Double(a[2]), a[1] == "auto" || a[1] == "wifi" || a[1] == "bluetooth" { let v = a[1]; DispatchQueue.main.async { self.onVia(v, t) } }
        case "UNPAIR":
            Log.write("PC link: \(x.name) unlinked itself")
            unpair(x.pcId)
            drop(x.conn)
        default:
            break   // PONG and anything newer
        }
    }

    private func drop(_ c: LinkWire) {
        let id = ObjectIdentifier(c)
        guard let gone = conns.removeValue(forKey: id) else { return }
        c.close()
        if let w = pairWatch.removeValue(forKey: id) { w() }
        if gone.session != nil {
            Log.write("PC link: \(gone.name) disconnected")
            publish()
        }
    }

    private func publish() {
        let live = conns.values.filter { $0.session != nil }
        let names = live.map(\.name).sorted()
        let via = live.first?.conn.via ?? ""
        DispatchQueue.main.async { self.peers = names; self.peerVia = via; self.onChange() }
    }

    /// Answers "SOUNDBATON-DISCOVER2" broadcasts so the PC can find this Mac without any setup.
    private func startDiscoveryResponder() {
        let reply = Array("SOUNDBATON-MAC2 \(PCLink.tcpPort) \(macId) \(Data(macName.utf8).base64EncodedString())".utf8)
        Thread.detachNewThread {
            let fd = socket(AF_INET, SOCK_DGRAM, 0)
            var one: Int32 = 1
            setsockopt(fd, SOL_SOCKET, SO_REUSEADDR, &one, socklen_t(MemoryLayout<Int32>.size))
            var addr = sockaddr_in()
            addr.sin_family = sa_family_t(AF_INET)
            addr.sin_port = PCLink.udpPort.bigEndian
            addr.sin_addr.s_addr = in_addr_t(0)
            let ok = withUnsafePointer(to: &addr) {
                $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { bind(fd, $0, socklen_t(MemoryLayout<sockaddr_in>.size)) }
            }
            guard ok == 0 else { Log.write("PC link: discovery port busy (\(errno))"); return }
            var buf = [UInt8](repeating: 0, count: 512)
            while true {
                var from = sockaddr_in()
                var len = socklen_t(MemoryLayout<sockaddr_in>.size)
                let n = withUnsafeMutablePointer(to: &from) {
                    $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { recvfrom(fd, &buf, buf.count, 0, $0, &len) }
                }
                guard n > 0, String(decoding: buf[0..<n], as: UTF8.self).hasPrefix("SOUNDBATON-DISCOVER2") else { continue }
                _ = withUnsafePointer(to: &from) {
                    $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { sendto(fd, reply, reply.count, 0, $0, len) }
                }
            }
        }
    }
}
