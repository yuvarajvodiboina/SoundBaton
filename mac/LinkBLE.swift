import CoreBluetooth
import Foundation
import Network

/// One connection the PC link runs over: a TCP socket (Wi-Fi) or a Bluetooth LE central.
protocol LinkWire: AnyObject {
    func write(_ data: Data, then: (() -> Void)?)
    func close()
    var via: String { get }
}

final class TCPWire: LinkWire {
    let c: NWConnection
    init(_ c: NWConnection) { self.c = c }
    var via: String { "Wi-Fi" }
    func write(_ data: Data, then: (() -> Void)?) { c.send(content: data, completion: .contentProcessed { _ in then?() }) }
    func close() { c.cancel() }
}

/// Bluetooth LE link: this Mac is a small GATT server the PC connects to, so the two computers can talk
/// with no Wi-Fi at all (they're always close: both have to be in range of the AirPods).
///   service  SoundBaton link
///     rx    PC writes here (with response): bytes of the same text lines as over Wi-Fi
///     tx    Mac notifies here: bytes of its lines
///     info  read-only: "SOUNDBATON-MAC2 0 macId base64name", so the PC knows which Mac it found
/// Same pairing and HMAC-signed messages as Wi-Fi; Bluetooth is only the pipe.
final class BLELinkServer: NSObject, CBPeripheralManagerDelegate {
    static let service = CBUUID(string: "5B1D0001-2B6E-4C1F-9A0A-50D7B41D6E01")
    static let rxUUID = CBUUID(string: "5B1D0002-2B6E-4C1F-9A0A-50D7B41D6E01")
    static let txUUID = CBUUID(string: "5B1D0003-2B6E-4C1F-9A0A-50D7B41D6E01")
    static let infoUUID = CBUUID(string: "5B1D0004-2B6E-4C1F-9A0A-50D7B41D6E01")

    private let q: DispatchQueue
    private let info: Data
    private var pm: CBPeripheralManager?
    private var tx: CBMutableCharacteristic?
    private var added = false
    private var lastSubLog = Date.distantPast
    private var outQ: [(central: CBCentral, chunk: Data, then: (() -> Void)?)] = []
    var onData: (CBCentral, Data) -> Void = { _, _ in }      // on q
    var onGone: (CBCentral) -> Void = { _ in }               // on q: that PC left (or reconnected fresh)
    var onOff: () -> Void = {}                               // on q: Bluetooth went off, every PC with it
    private var saidReady = false

    init(queue: DispatchQueue, macId: String, macName: String) {
        q = queue
        info = Data("SOUNDBATON-MAC2 0 \(macId) \(Data(macName.utf8).base64EncodedString())".utf8)
    }

    func start() { pm = CBPeripheralManager(delegate: self, queue: q) }

    func peripheralManagerDidUpdateState(_ p: CBPeripheralManager) {
        guard p.state == .poweredOn else {
            if p.state == .unauthorized { Log.write("PC link: Bluetooth permission denied, Bluetooth link off") }
            added = false
            outQ = []
            onOff()
            return
        }
        guard !added else { return }
        added = true
        let rx = CBMutableCharacteristic(type: Self.rxUUID, properties: [.write], value: nil, permissions: [.writeable])
        let tx = CBMutableCharacteristic(type: Self.txUUID, properties: [.notify], value: nil, permissions: [.readable])
        let inf = CBMutableCharacteristic(type: Self.infoUUID, properties: [.read], value: info, permissions: [.readable])
        let s = CBMutableService(type: Self.service, primary: true)
        s.characteristics = [rx, tx, inf]
        self.tx = tx
        p.removeAllServices()
        p.add(s)
    }

    func peripheralManager(_ p: CBPeripheralManager, didAdd service: CBService, error: Error?) {
        if let error { Log.write("PC link: Bluetooth service failed: \(error.localizedDescription)"); return }
        p.startAdvertising([CBAdvertisementDataServiceUUIDsKey: [Self.service]])
    }

    func peripheralManagerDidStartAdvertising(_ p: CBPeripheralManager, error: Error?) {
        if let error { Log.write("PC link: Bluetooth advertising failed: \(error.localizedDescription)"); saidReady = false }
        else if !saidReady { Log.write("PC link: Bluetooth link ready"); saidReady = true }   // once, not after every sleep
    }

    func peripheralManager(_ p: CBPeripheralManager, didReceiveWrite requests: [CBATTRequest]) {
        for r in requests where r.characteristic.uuid == Self.rxUUID {
            if let v = r.value { onData(r.central, v) }
        }
        if let first = requests.first { p.respond(to: first, withResult: .success) }
    }

    func peripheralManager(_ p: CBPeripheralManager, central: CBCentral, didSubscribeTo c: CBCharacteristic) {
        // Logged at most once a minute, so a PC retrying every few seconds doesn't flood the log.
        if Date().timeIntervalSince(lastSubLog) > 60 {
            lastSubLog = Date()
            Log.write("PC link: Bluetooth: a PC connected (\(central.identifier.uuidString.prefix(8)))")
        }
        // A fresh subscribe is a new connection: forget any old one from this PC that never said goodbye.
        outQ.removeAll { $0.central.identifier == central.identifier }
        onGone(central)
    }

    func peripheralManager(_ p: CBPeripheralManager, didReceiveRead r: CBATTRequest) {
        Log.write("PC link: Bluetooth: read of \(r.characteristic.uuid.uuidString.prefix(8))")
        p.respond(to: r, withResult: .attributeNotFound)
    }

    func peripheralManager(_ p: CBPeripheralManager, central: CBCentral, didUnsubscribeFrom c: CBCharacteristic) {
        outQ.removeAll { $0.central.identifier == central.identifier }
        onGone(central)
    }

    /// Drops anything still queued for this PC (it's starting over).
    func reset(_ central: CBCentral) { outQ.removeAll { $0.central.identifier == central.identifier } }

    /// Queues bytes for one central, split to its notification size.
    func send(_ data: Data, to central: CBCentral, then: (() -> Void)?) {
        let n = max(20, central.maximumUpdateValueLength)
        var i = data.startIndex
        while i < data.endIndex {
            let j = min(i + n, data.endIndex)
            outQ.append((central, data.subdata(in: i..<j), j == data.endIndex ? then : nil))
            i = j
        }
        pump()
    }

    private func pump() {
        guard let pm, let tx else { return }
        while let next = outQ.first {
            guard pm.updateValue(next.chunk, for: tx, onSubscribedCentrals: [next.central]) else { return }   // full: wait for ready
            outQ.removeFirst()
            next.then?()
        }
    }

    func peripheralManagerIsReady(toUpdateSubscribers p: CBPeripheralManager) { pump() }
}

final class BLEWire: LinkWire {
    let central: CBCentral
    weak var server: BLELinkServer?
    var buffer = Data()
    var onClose: () -> Void = {}
    var gone = false                          // the PC already left: don't send it anything
    init(_ central: CBCentral, _ server: BLELinkServer) { self.central = central; self.server = server }
    var via: String { "Bluetooth" }
    func write(_ data: Data, then: (() -> Void)?) {
        guard let server else { then?(); return }
        server.send(data, to: central, then: then)
    }
    /// A central can't be disconnected from this side, so say goodbye; the PC closes its end.
    func close() {
        if !gone { server?.send(Data("BYE\n".utf8), to: central, then: nil) }
        onClose()
    }
}
