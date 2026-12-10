import CoreBluetooth
import Foundation

/// Test listener (off unless `defaults write local.soundbaton.mac NearbyProbe -bool true`).
///
/// iPhones broadcast an Apple "Nearby Info" BLE advertisement (manufacturer 0x004C, type 0x10) all the
/// time. Its first byte's low nibble is an activity code that, per published research, changes with what
/// the phone is doing (screen on, audio playing, on a call...). This logs every change per device so we
/// can see whether "your iPhone started playing music" is visible from the Mac with no app on the phone.
/// Writes to ~/Library/Logs/SoundBaton-nearby.log. Nothing is sent anywhere.
final class NearbyProbe: NSObject, CBCentralManagerDelegate {
    private var central: CBCentralManager?
    private var last: [UUID: String] = [:]          // per device: last logged state
    private var seen: [UUID: (rssi: Int, count: Int, kind: String)] = [:]
    private var names: [UUID: String] = [:]
    private var timer: Timer?
    private let url = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Logs/SoundBaton-nearby.log")
    private let fmt: DateFormatter = { let f = DateFormatter(); f.dateFormat = "HH:mm:ss.SSS"; return f }()

    static var enabled: Bool { UserDefaults.standard.bool(forKey: "NearbyProbe") }

    func start() {
        write("---- probe started")
        central = CBCentralManager(delegate: self, queue: .main)
        timer = Timer.scheduledTimer(withTimeInterval: 60, repeats: true) { [weak self] _ in self?.summary() }
    }

    func centralManagerDidUpdateState(_ c: CBCentralManager) {
        write("bluetooth state \(c.state.rawValue) (5 = on), authorization \(CBCentralManager.authorization.rawValue) (3 = allowed)")
        if c.state == .poweredOn {
            c.scanForPeripherals(withServices: nil, options: [CBCentralManagerScanOptionAllowDuplicatesKey: true])
        }
    }

    func centralManager(_ c: CBCentralManager, didDiscover p: CBPeripheral, advertisementData ad: [String: Any], rssi: NSNumber) {
        guard let md = ad[CBAdvertisementDataManufacturerDataKey] as? Data, md.count >= 4,
              md[md.startIndex] == 0x4C, md[md.startIndex + 1] == 0x00 else { return }
        let b = [UInt8](md)
        var i = 2
        var parts: [String] = []
        var kinds: [String] = []
        while i + 1 < b.count {
            let type = b[i], len = Int(b[i + 1])
            guard i + 2 + len <= b.count else { break }
            let v = Array(b[(i + 2)..<(i + 2 + len)])
            switch type {
            case 0x10 where v.count >= 2:       // Nearby Info
                let action = v[0] & 0x0F, status = v[0] >> 4
                parts.append(String(format: "nearby action=0x%X(%@) status=0x%X flags=0x%02X", action, Self.actionName(action), status, v[1]))
                kinds.append("nearby")
            case 0x0F where v.count >= 2:       // Nearby Action
                parts.append(String(format: "nearby-action type=0x%02X", v[1]))
                kinds.append("action")
            case 0x0C:                          // Handoff
                kinds.append("handoff")
            case 0x07 where v.count >= 9:       // AirPods proximity pairing (cleartext part)
                // v[1..2] model, v[3] status, v[4] battery, v[5] charging/case, v[6] lid, v[7] colour,
                // v[8] connection state per LibrePods/LinuxPods notes (0x00 none, 0x04 idle, 0x05 music, 0x06 call...)
                parts.append(String(format: "airpods model=%02X%02X status=0x%02X conn=0x%02X(%@) raw=%@", v[1], v[2], v[3], v[8],
                                    Self.connName(v[8]), v.prefix(10).map { String(format: "%02X", $0) }.joined()))
                kinds.append("airpods")
            default:
                kinds.append(String(format: "0x%02X", type))
            }
            i += 2 + len
        }
        let r = rssi.intValue
        if let n = p.name ?? (ad[CBAdvertisementDataLocalNameKey] as? String), names[p.identifier] != n {
            names[p.identifier] = n
            write("\(p.identifier.uuidString.prefix(8)) is named \"\(n)\"")
        }
        let k = kinds.joined(separator: "+")
        let prev = seen[p.identifier]
        seen[p.identifier] = (max(prev?.rssi ?? -127, r), (prev?.count ?? 0) + 1, k)
        guard !parts.isEmpty else { return }
        let state = parts.joined(separator: " | ")
        if last[p.identifier] != state, r >= -80 {
            last[p.identifier] = state
            write("\(p.identifier.uuidString.prefix(8)) rssi=\(r) \(state)")
        }
    }

    private func summary() {
        let rows = seen.filter { $0.value.rssi >= -80 }.sorted { $0.value.rssi > $1.value.rssi }.prefix(8)
        write("summary: " + rows.map { "\($0.key.uuidString.prefix(8))\(names[$0.key].map { " (\($0))" } ?? "") \($0.value.kind) best=\($0.value.rssi) n=\($0.value.count)" }.joined(separator: "; "))
        seen.removeAll()
    }

    static func connName(_ c: UInt8) -> String {
        switch c {
        case 0x00: return "disconnected"
        case 0x04: return "idle"
        case 0x05: return "music"
        case 0x06: return "call"
        case 0x07: return "ringing"
        case 0x08: return "connecting"
        case 0x09: return "hanging-up"
        default: return "?"
        }
    }

    /// Names from public research (Celosia & Cunche 2020, furiousMAC/continuity); may be wrong on new iOS.
    static func actionName(_ a: UInt8) -> String {
        switch a {
        case 0x0: return "activity-unknown"
        case 0x1: return "disabled"
        case 0x3: return "idle"
        case 0x5: return "audio-screen-off"
        case 0x7: return "screen-on"
        case 0x9: return "screen-on-video"
        case 0xA: return "watch-unlocked"
        case 0xB: return "recent-interaction"
        case 0xD: return "driving"
        case 0xE: return "call"
        default: return "?"
        }
    }

    private func write(_ s: String) {
        let line = "\(fmt.string(from: Date()))  \(s)\n"
        if let h = try? FileHandle(forWritingTo: url) { h.seekToEndOfFile(); h.write(line.data(using: .utf8)!); try? h.close() }
        else { try? line.write(to: url, atomically: true, encoding: .utf8) }
    }
}
