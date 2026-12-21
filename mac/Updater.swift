import Cocoa
import CryptoKit

/// Self-updating from GitHub Releases. The newest release carries latest.json (version + SHA-256 of
/// each download) and latest.json.sig (ECDSA P-256, made with the release key). An update is installed
/// only if the signature matches the public key below AND the download's SHA-256 matches the manifest.
/// The download is SoundBaton.dmg, the same disk image people install from (2.7.2 and older read a
/// zip, which still works). Installing swaps the app bundle in place and relaunches it.
final class Updater: @unchecked Sendable {   // state is only touched on the main queue
    // Public half of the release signing key (tools/release-sign.swift). Raw X||Y, base64.
    private static let publicKey = "kif98H67u2Zpsa8uws/AudHXNoLT00qrMMUfRDu+nNZJitmrvud8OffDgOpvU13wEPATCZAAjxZkvTG3Ana54A=="

    static var feed: String { (Bundle.main.object(forInfoDictionaryKey: "SoundBatonUpdateFeed") as? String ?? "").trimmingCharacters(in: .whitespaces) }
    static var enabled: Bool { feed.hasPrefix("https://") || feed.hasPrefix("http://127.0.0.1") }
    static var current: String { Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0" }

    var onStatus: (String) -> Void = { _ in }
    var onNotice: (String) -> Void = { _ in }
    private let busy: () -> Bool                 // true while listening on the AirPods here
    private var timer: Timer?
    private var running = false
    private let defaults = UserDefaults.standard

    var auto: Bool {
        get { defaults.object(forKey: "autoUpdate") as? Bool ?? true }
        set { defaults.set(newValue, forKey: "autoUpdate") }
    }

    init(busy: @escaping () -> Bool) {
        self.busy = busy
        let last = defaults.string(forKey: "lastVersion")
        if let last, last != Self.current {
            DispatchQueue.main.asyncAfter(deadline: .now() + 4) { self.onNotice("SoundBaton was updated to \(Self.current).") }
        }
        defaults.set(Self.current, forKey: "lastVersion")
        Self.removeOldDownloads()
        guard Self.enabled else { return }
        // First check 2 minutes after launch (SOUNDBATON_UPDATE_DELAY=seconds overrides it, for testing).
        let delay = Double(ProcessInfo.processInfo.environment["SOUNDBATON_UPDATE_DELAY"] ?? "") ?? 120
        DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in
            guard let self else { return }
            if self.auto { self.check(manual: false) }
            self.timer = Timer.scheduledTimer(withTimeInterval: 6 * 3600, repeats: true) { [weak self] _ in
                if self?.auto == true { self?.check(manual: false) }
            }
        }
    }

    /// 2.7.2 and older left each downloaded update in the temporary folder.
    private static func removeOldDownloads() {
        let fm = FileManager.default, tmp = fm.temporaryDirectory
        for name in (try? fm.contentsOfDirectory(atPath: tmp.path)) ?? [] where name.hasPrefix("SoundBaton-update-") {
            try? fm.removeItem(at: tmp.appendingPathComponent(name))
        }
    }

    private func status(_ s: String) { DispatchQueue.main.async { self.onStatus(s) } }

    static func newer(_ a: String, than b: String) -> Bool {
        let x = a.split(separator: ".").map { Int($0) ?? 0 }, y = b.split(separator: ".").map { Int($0) ?? 0 }
        for i in 0..<max(x.count, y.count) {
            let p = i < x.count ? x[i] : 0, q = i < y.count ? y[i] : 0
            if p != q { return p > q }
        }
        return false
    }

    static func verify(_ data: Data, signature: String) -> Bool {
        guard let pubRaw = Data(base64Encoded: publicKey),
              let pub = try? P256.Signing.PublicKey(rawRepresentation: pubRaw),
              let raw = Data(base64Encoded: signature.trimmingCharacters(in: .whitespacesAndNewlines)),
              let sig = try? P256.Signing.ECDSASignature(rawRepresentation: raw) else { return false }
        return pub.isValidSignature(sig, for: data)
    }

    func check(manual: Bool) {
        guard Self.enabled else { status("Updates are off in this build."); return }
        guard !running else { return }
        running = true
        status("Checking for updates…")
        Task.detached { [self] in
            defer { DispatchQueue.main.async { self.running = false } }
            do {
                let base = Self.feed
                let manifest = try await Self.get(base + "latest.json")
                let sigData = try await Self.get(base + "latest.json.sig")
                guard Self.verify(manifest, signature: String(decoding: sigData, as: UTF8.self)) else {
                    Log.write("update: manifest signature does NOT match, ignoring it")
                    status("Couldn't verify the update. Try again later."); return
                }
                struct File: Decodable { let file: String; let sha256: String }
                struct Manifest: Decodable { let version: String; let mac: File }
                let m = try JSONDecoder().decode(Manifest.self, from: manifest)
                guard Self.newer(m.version, than: Self.current) else { status("SoundBaton is up to date (\(Self.current))."); return }
                guard !m.mac.file.contains("/"), !m.mac.file.isEmpty else { status("Update info was unreadable."); return }

                status("Downloading SoundBaton \(m.version)…")
                let download = try await Self.get(base + m.mac.file)
                let hash = SHA256.hash(data: download).map { String(format: "%02x", $0) }.joined()
                guard hash == m.mac.sha256.lowercased() else {
                    Log.write("update: \(m.mac.file) doesn't match the signed SHA-256, not installing")
                    status("The download was damaged. Try again later."); return
                }
                let fm = FileManager.default
                let dir = fm.temporaryDirectory.appendingPathComponent("SoundBaton-update-\(UUID().uuidString)")
                try fm.createDirectory(at: dir, withIntermediateDirectories: true)
                let newApp = dir.appendingPathComponent("SoundBaton.app")
                if m.mac.file.lowercased().hasSuffix(".dmg") {
                    // Open the image out of sight (no Finder window), copy the app out, close it.
                    let image = dir.appendingPathComponent("SoundBaton.dmg"), mount = dir.appendingPathComponent("image")
                    try download.write(to: image)
                    try Self.run("/usr/bin/hdiutil", ["attach", "-nobrowse", "-readonly", "-noautoopen", "-quiet", "-mountpoint", mount.path, image.path])
                    defer { try? Self.run("/usr/bin/hdiutil", ["detach", "-force", "-quiet", mount.path]) }
                    try Self.run("/usr/bin/ditto", [mount.appendingPathComponent("SoundBaton.app").path, newApp.path])
                } else {
                    let zipURL = dir.appendingPathComponent("SoundBaton-mac.zip")
                    try download.write(to: zipURL)
                    try Self.run("/usr/bin/ditto", ["-x", "-k", zipURL.path, dir.path])
                }
                guard Bundle(url: newApp)?.bundleIdentifier == Bundle.main.bundleIdentifier else {
                    status("The update didn't contain SoundBaton."); return
                }
                Log.write("update: SoundBaton \(m.version) downloaded and verified")
                // busy() looks at Bluetooth and the app's state: ask it on the main thread only.
                if !manual {
                    for _ in 0..<360 {
                        guard await MainActor.run(body: { self.busy() }) else { break }
                        try await Task.sleep(nanoseconds: 30_000_000_000)
                    }
                }
                status("Installing SoundBaton \(m.version)…")
                try await MainActor.run { try self.install(newApp) }
            } catch {
                Log.write(error is NotPublished ? "update check: no release published yet" : "update check: \(error.localizedDescription)")
                status(!manual ? "" : error is NotPublished
                       ? "No release to update from yet. You have the newest version you can get."
                       : "Couldn't check for updates. Are you online?")
            }
        }
    }

    private static func run(_ tool: String, _ args: [String]) throws {
        let p = Process(); p.executableURL = URL(fileURLWithPath: tool); p.arguments = args
        try p.run(); p.waitUntilExit()
        if p.terminationStatus != 0 { throw NSError(domain: "SoundBaton", code: Int(p.terminationStatus), userInfo: [NSLocalizedDescriptionKey: "\(tool) failed"]) }
    }

    /// Swaps the bundle once this process has quit, then opens the new one.
    private func install(_ newApp: URL) throws {
        let target = Bundle.main.bundleURL
        guard FileManager.default.isWritableFile(atPath: target.deletingLastPathComponent().path) else {
            status("Can't replace SoundBaton in \(target.deletingLastPathComponent().path). Download the new version from the releases page.")
            return
        }
        // Paths go in as arguments ($1..$3), never pasted into the script, so no folder name can
        // change what the script does.
        let script = """
        while kill -0 "$1" 2>/dev/null; do sleep 0.3; done
        /usr/bin/rsync -a --delete "$2/" "$3/" && /usr/bin/xattr -dr com.apple.quarantine "$3" 2>/dev/null
        /usr/bin/open "$3"
        /bin/rm -rf "$(dirname "$2")"
        """
        let p = Process(); p.executableURL = URL(fileURLWithPath: "/bin/bash")
        p.arguments = ["-c", script, "soundbaton-update", String(ProcessInfo.processInfo.processIdentifier), newApp.path, target.path]
        try p.run()
        Log.write("update: installing, SoundBaton restarts in a moment")
        NSApp.terminate(nil)
    }

    /// The server answered, but there's no release there (404/403, e.g. a private repository).
    private struct NotPublished: Error {}

    private static func get(_ url: String) async throws -> Data {
        let (data, resp) = try await URLSession.shared.data(from: URL(string: url)!)
        let code = (resp as? HTTPURLResponse)?.statusCode ?? 200
        if code == 404 || code == 403 { throw NotPublished() }
        guard (200..<300).contains(code) else { throw URLError(.badServerResponse) }
        return data
    }
}
