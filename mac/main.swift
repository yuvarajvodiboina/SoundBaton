// SoundBaton for Mac — pulls your AirPods back to this Mac when it starts playing sound,
// even if they're currently connected to a Windows PC (which Apple's own switching ignores).
//
// Build: ./build.sh   →  SoundBaton.app (menu bar only, no Dock icon)

import Cocoa
import IOBluetooth
import CoreAudio
import ServiceManagement
import UserNotifications
import SwiftUI
import Carbon.HIToolbox
import Network

import CryptoKit

// MARK: - Core Audio helpers

enum Audio {
    static func defaultOutputDevice() -> AudioDeviceID? {
        var id = AudioDeviceID(0)
        var size = UInt32(MemoryLayout<AudioDeviceID>.size)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultOutputDevice,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        let st = AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size, &id)
        return st == noErr && id != 0 ? id : nil
    }

    /// True while any app is actively sending audio to the device.
    static func isRunning(_ dev: AudioDeviceID) -> Bool {
        var running = UInt32(0)
        var size = UInt32(MemoryLayout<UInt32>.size)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyDeviceIsRunningSomewhere,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        return AudioObjectGetPropertyData(dev, &addr, 0, nil, &size, &running) == noErr && running != 0
    }

    /// Apps currently sending audio to an output (macOS 14+). System alert sounds are excluded.
    /// Returns nil if the per-process API isn't available, so callers fall back to the device flag.
    /// Emulators and VMs keep a (usually silent) sound stream opening and closing all day; never
    /// treat them as "started playing", or the Mac keeps pulling the AirPods back from the PC.
    static let alwaysIgnored = ["qemu-system", "android emulator", "com.android.emulator"]

    /// Apps the user chose to ignore (Switching page), lowercased names or bundle IDs.
    static var ignoredApps: [String] {
        get { UserDefaults.standard.stringArray(forKey: "ignoredApps") ?? [] }
        set { UserDefaults.standard.set(newValue, forKey: "ignoredApps") }
    }

    static func playingApps(all: Bool = false) -> [String]? {
        guard #available(macOS 14.0, *) else { return nil }
        var size = UInt32(0)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyProcessObjectList,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        let sys = AudioObjectID(kAudioObjectSystemObject)
        guard AudioObjectGetPropertyDataSize(sys, &addr, 0, nil, &size) == noErr else { return nil }
        var ids = [AudioObjectID](repeating: 0, count: Int(size) / MemoryLayout<AudioObjectID>.size)
        guard AudioObjectGetPropertyData(sys, &addr, 0, nil, &size, &ids) == noErr else { return nil }

        let me = ProcessInfo.processInfo.processIdentifier
        let ignored = ignoredApps.map { $0.lowercased() }
        var result: [String] = []
        for id in ids {
            var running = UInt32(0)
            var rsize = UInt32(MemoryLayout<UInt32>.size)
            var raddr = AudioObjectPropertyAddress(mSelector: kAudioProcessPropertyIsRunningOutput,
                                                   mScope: kAudioObjectPropertyScopeGlobal,
                                                   mElement: kAudioObjectPropertyElementMain)
            guard AudioObjectGetPropertyData(id, &raddr, 0, nil, &rsize, &running) == noErr, running != 0 else { continue }

            var pid = pid_t(0)
            var psize = UInt32(MemoryLayout<pid_t>.size)
            var paddr = AudioObjectPropertyAddress(mSelector: kAudioProcessPropertyPID,
                                                   mScope: kAudioObjectPropertyScopeGlobal,
                                                   mElement: kAudioObjectPropertyElementMain)
            _ = AudioObjectGetPropertyData(id, &paddr, 0, nil, &psize, &pid)
            if pid == me { continue }

            var bid: Unmanaged<CFString>?
            var bsize = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
            var baddr = AudioObjectPropertyAddress(mSelector: kAudioProcessPropertyBundleID,
                                                   mScope: kAudioObjectPropertyScopeGlobal,
                                                   mElement: kAudioObjectPropertyElementMain)
            let bundle = AudioObjectGetPropertyData(id, &baddr, 0, nil, &bsize, &bid) == noErr
                ? (bid?.takeRetainedValue() as String?) ?? "" : ""
            let app = NSRunningApplication(processIdentifier: pid)
            let name = app?.localizedName ?? (bundle.isEmpty ? "pid \(pid)" : bundle)
            let lower = (bundle + " " + name).lowercased()
            if all { result.append(bundle.isEmpty ? name : bundle); continue }
            // Alert / UI sounds come from system daemons, not from apps.
            if lower.contains("systemsound") || lower.contains("coreaudiod") || lower.contains("com.apple.audio.")
                || lower.contains("powerchime") || lower.contains("notificationcenterui")      // charger chime, notification sounds
                || lower.contains("universalaccess") || lower.contains("accessibility") { continue }
            if app == nil && bundle.hasPrefix("com.apple.") { continue }   // other Apple background daemons
            if alwaysIgnored.contains(where: { lower.contains($0) }) { continue }
            if ignored.contains(where: { $0 == name.lowercased() || (!bundle.isEmpty && $0 == bundle.lowercased()) }) { continue }
            result.append(name)
        }
        return result
    }

    /// "Phone out, avconferenced in+out": which processes use sound right now, for the log.
    static func inUse() -> String {
        guard #available(macOS 14.0, *) else { return "?" }
        func u32(_ id: AudioObjectID, _ sel: AudioObjectPropertySelector) -> UInt32 {
            var v = UInt32(0), size = UInt32(MemoryLayout<UInt32>.size)
            var addr = AudioObjectPropertyAddress(mSelector: sel, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
            return AudioObjectGetPropertyData(id, &addr, 0, nil, &size, &v) == noErr ? v : 0
        }
        var size = UInt32(0)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyProcessObjectList,
                                              mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
        let sys = AudioObjectID(kAudioObjectSystemObject)
        guard AudioObjectGetPropertyDataSize(sys, &addr, 0, nil, &size) == noErr else { return "?" }
        var ids = [AudioObjectID](repeating: 0, count: Int(size) / MemoryLayout<AudioObjectID>.size)
        guard AudioObjectGetPropertyData(sys, &addr, 0, nil, &size, &ids) == noErr else { return "?" }
        let list = ids.compactMap { id -> String? in
            let out = u32(id, kAudioProcessPropertyIsRunningOutput) != 0, mic = u32(id, kAudioProcessPropertyIsRunningInput) != 0
            guard out || mic else { return nil }
            let pid = pid_t(bitPattern: u32(id, kAudioProcessPropertyPID))
            var path = [CChar](repeating: 0, count: 4096)
            let name = proc_pidpath(pid, &path, UInt32(path.count)) > 0 ? (String(cString: path) as NSString).lastPathComponent : "pid \(pid)"
            return "\(name) \(out && mic ? "in+out" : mic ? "in" : "out")"
        }
        return list.isEmpty ? "nothing" : list.sorted().joined(separator: ", ")
    }

    /// The app that's in a call on this Mac: one that plays sound and has the microphone open at the same
    /// time (Zoom, Teams, FaceTime, a meeting in the browser). Something that only listens isn't a call.
    /// Nothing is recorded: macOS only says which apps use the microphone.
    static func callApp() -> String? {
        guard #available(macOS 14.0, *) else { return nil }
        func get<T>(_ id: AudioObjectID, _ sel: AudioObjectPropertySelector, _ v: inout T) -> Bool {
            var size = UInt32(MemoryLayout<T>.size)
            var addr = AudioObjectPropertyAddress(mSelector: sel, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
            return AudioObjectGetPropertyData(id, &addr, 0, nil, &size, &v) == noErr
        }
        var size = UInt32(0)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyProcessObjectList,
                                              mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)
        let sys = AudioObjectID(kAudioObjectSystemObject)
        guard AudioObjectGetPropertyDataSize(sys, &addr, 0, nil, &size) == noErr else { return nil }
        var ids = [AudioObjectID](repeating: 0, count: Int(size) / MemoryLayout<AudioObjectID>.size)
        guard AudioObjectGetPropertyData(sys, &addr, 0, nil, &size, &ids) == noErr else { return nil }
        for id in ids {
            var on = UInt32(0), talking = UInt32(0), pid = pid_t(0)
            guard get(id, kAudioProcessPropertyIsRunningInput, &talking), talking != 0,
                  get(id, kAudioProcessPropertyIsRunningOutput, &on), on != 0,
                  get(id, kAudioProcessPropertyPID, &pid), pid != ProcessInfo.processInfo.processIdentifier else { continue }
            let app = NSRunningApplication(processIdentifier: pid)
            let name = app?.localizedName ?? "a call"
            let lower = ((app?.bundleIdentifier ?? "") + " " + name).lowercased()
            if alwaysIgnored.contains(where: { lower.contains($0) }) { continue }
            return name
        }
        return nil
    }

    static func name(_ dev: AudioDeviceID) -> String? {
        var name: Unmanaged<CFString>?
        var size = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioObjectPropertyName,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        guard AudioObjectGetPropertyData(dev, &addr, 0, nil, &size, &name) == noErr, let n = name else { return nil }
        return n.takeRetainedValue() as String
    }

    static func hasOutput(_ dev: AudioDeviceID) -> Bool {
        var size = UInt32(0)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyStreams,
                                              mScope: kAudioDevicePropertyScopeOutput,
                                              mElement: kAudioObjectPropertyElementMain)
        return AudioObjectGetPropertyDataSize(dev, &addr, 0, nil, &size) == noErr && size > 0
    }

    static func allDevices() -> [AudioDeviceID] {
        var size = UInt32(0)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDevices,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        guard AudioObjectGetPropertyDataSize(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size) == noErr else { return [] }
        var ids = [AudioDeviceID](repeating: 0, count: Int(size) / MemoryLayout<AudioDeviceID>.size)
        guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size, &ids) == noErr else { return [] }
        return ids
    }

    static func uid(_ dev: AudioDeviceID) -> String? {
        var uid: Unmanaged<CFString>?
        var size = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
        var addr = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyDeviceUID,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        guard AudioObjectGetPropertyData(dev, &addr, 0, nil, &size, &uid) == noErr, let u = uid else { return nil }
        return u.takeRetainedValue() as String
    }

    /// Bluetooth audio devices have UIDs like "20-52-1D-7F-7A-87:output"; match on the hardware address,
    /// because macOS may show the same AirPods under different names.
    static func isDevice(_ dev: AudioDeviceID, btAddress: String) -> Bool {
        let want = btAddress.lowercased().filter(\.isHexDigit)
        return !want.isEmpty && (uid(dev)?.lowercased().filter(\.isHexDigit).contains(want) ?? false)
    }

    static func setDefaultOutput(btAddress: String) -> Bool {
        guard var id = allDevices().first(where: { hasOutput($0) && isDevice($0, btAddress: btAddress) }) else { return false }
        var addr = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultOutputDevice,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        return AudioObjectSetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil,
                                          UInt32(MemoryLayout<AudioDeviceID>.size), &id) == noErr
    }

    /// Makes the output device with exactly this name the default output. Returns false if not found.
    @discardableResult
    static func setDefaultOutput(named target: String) -> Bool {
        guard var id = allDevices().first(where: { hasOutput($0) && name($0) == target }) else { return false }
        var addr = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultOutputDevice,
                                              mScope: kAudioObjectPropertyScopeGlobal,
                                              mElement: kAudioObjectPropertyElementMain)
        return AudioObjectSetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil,
                                          UInt32(MemoryLayout<AudioDeviceID>.size), &id) == noErr
    }
}

// MARK: - Media control (pause whatever is playing)

enum Media {
    private typealias SendCommand = @convention(c) (Int32, CFDictionary?) -> Bool
    private typealias IsPlaying = @convention(c) (DispatchQueue, @escaping @convention(block) (Bool) -> Void) -> Void
    private static let lib = dlopen("/System/Library/PrivateFrameworks/MediaRemote.framework/MediaRemote", RTLD_LAZY)
    private static let send: SendCommand? = {
        guard let lib, let s = dlsym(lib, "MRMediaRemoteSendCommand") else { return nil }
        return unsafeBitCast(s, to: SendCommand.self)
    }()
    private static let isPlayingFn: IsPlaying? = {
        guard let lib, let s = dlsym(lib, "MRMediaRemoteGetNowPlayingApplicationIsPlaying") else { return nil }
        return unsafeBitCast(s, to: IsPlaying.self)
    }()

    /// Whether the Now Playing app reports it is playing (nil = can't tell).
    static func nowPlayingIsPlaying(_ done: @escaping (Bool?) -> Void) {
        guard let f = isPlayingFn else { done(nil); return }
        f(DispatchQueue.main) { done($0) }
    }

    /// Asks the Now Playing app (Chrome, Safari, Music, Spotify…) to pause. Pause is not a toggle,
    /// so it can never start something that was already stopped.
    @discardableResult static func pause() -> Bool { send?(1 /* kMRPause */, nil) ?? false }
    @discardableResult static func play() -> Bool { send?(0 /* kMRPlay */, nil) ?? false }

    static var canPressKeys: Bool { CGPreflightPostEventAccess() }
    static func askForKeyPermission() { _ = CGRequestPostEventAccess() }

    /// Presses the keyboard's Play/Pause key (needs Accessibility permission).
    static func pressPlayPause() {
        for down in [true, false] {
            let flags = NSEvent.ModifierFlags(rawValue: down ? 0xA00 : 0xB00)
            let data1 = (16 /* NX_KEYTYPE_PLAY */ << 16) | ((down ? 0xA : 0xB) << 8)
            NSEvent.otherEvent(with: .systemDefined, location: .zero, modifierFlags: flags, timestamp: 0,
                               windowNumber: 0, context: nil, subtype: 8, data1: data1, data2: -1)?
                .cgEvent?.post(tap: .cghidEventTap)
        }
    }
}

// MARK: - iPhone calls (relayed to this Mac by Continuity)

enum Calls {
    /// CallKit's call observer. Apple marks it iOS-only in the headers, but the class works on macOS
    /// and sees the calls macOS knows about, including iPhone calls ringing on this Mac.
    private static let observer: NSObject? = {
        _ = dlopen("/System/Library/Frameworks/CallKit.framework/CallKit", RTLD_NOW)
        return (NSClassFromString("CXCallObserver") as? NSObject.Type)?.init()
    }()
    static var available: Bool { observer != nil }

    static func current() -> (active: Bool, info: String) {
        guard let calls = observer?.value(forKey: "calls") as? [NSObject] else { return (false, "") }
        let live = calls.filter { !(($0.value(forKey: "hasEnded") as? Bool) ?? true) }
        let info = live.map { c -> String in
            let out = (c.value(forKey: "isOutgoing") as? Bool) == true
            let up = (c.value(forKey: "hasConnected") as? Bool) == true
            return "\(out ? "outgoing" : "incoming") \(up ? "in progress" : "ringing")"
        }.joined(separator: ", ")
        return (!live.isEmpty, info)
    }
}

// MARK: - Log

/// Which Bluetooth devices count as AirPods: Apple's vendor ID plus an AirPods product ID.
enum AirPodsModels {
    static let airPods: [Int: String] = [
        0x2002: "AirPods (1st generation)", 0x200F: "AirPods (2nd generation)", 0x2013: "AirPods (3rd generation)",
        0x2019: "AirPods 4", 0x201B: "AirPods 4 (ANC)", 0x2030: "AirPods 5",
        0x200E: "AirPods Pro", 0x2014: "AirPods Pro 2", 0x2024: "AirPods Pro 2 (USB-C)", 0x2027: "AirPods Pro 3",
        0x200A: "AirPods Max", 0x201F: "AirPods Max (USB-C)",
    ]
    /// Apple-made but not AirPods (Beats), always refused.
    static let notAirPods: Set<Int> = [0x2003, 0x2005, 0x2006, 0x2009, 0x200B, 0x200C, 0x200D, 0x2010, 0x2011,
                                       0x2012, 0x2016, 0x2017, 0x201D, 0x2025, 0x2026]

    /// A future AirPods generation we don't know yet still has Apple's ID and "AirPods" in its name.
    static func isAirPods(name: String?, ids: (vendor: Int, product: Int)?) -> Bool {
        let named = (name ?? "").localizedCaseInsensitiveContains("AirPods")
        guard let ids else { return named && !(name ?? "").localizedCaseInsensitiveContains("Beats") }
        guard ids.vendor == 0x004C else { return false }
        if airPods[ids.product] != nil { return true }
        if notAirPods.contains(ids.product) { return false }
        return named
    }

    private static var cache: (at: Date, ids: [String: (vendor: Int, product: Int)])?
    private static var refreshing = false
    /// Vendor/product IDs of paired Bluetooth devices by address ("20:52:1D:7F:7A:87"). Main thread only.
    /// Reading them takes a moment, so after the first time that happens in the background and this
    /// answers with what it knew.
    static func pairedIDs() -> [String: (vendor: Int, product: Int)] {
        guard let c = cache else {
            let ids = readPairedIDs()
            cache = (Date(), ids)
            return ids
        }
        if Date().timeIntervalSince(c.at) >= 120, !refreshing {
            refreshing = true
            DispatchQueue.global(qos: .utility).async {
                let ids = readPairedIDs()
                DispatchQueue.main.async { cache = (Date(), ids); refreshing = false }
            }
        }
        return c.ids
    }

    /// Asks system_profiler.
    private static func readPairedIDs() -> [String: (vendor: Int, product: Int)] {
        var out: [String: (vendor: Int, product: Int)] = [:]
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/sbin/system_profiler")
        p.arguments = ["SPBluetoothDataType", "-json"]
        let pipe = Pipe(); p.standardOutput = pipe; p.standardError = FileHandle.nullDevice
        if (try? p.run()) != nil {
            let data = pipe.fileHandleForReading.readDataToEndOfFile()
            p.waitUntilExit()
            if let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
               let bt = (root["SPBluetoothDataType"] as? [[String: Any]])?.first {
                for (k, v) in bt where k.hasPrefix("device_") {
                    for entry in (v as? [[String: Any]]) ?? [] {
                        for info in entry.values.compactMap({ $0 as? [String: Any] }) {
                            guard let addr = info["device_address"] as? String,
                                  let ven = (info["device_vendorID"] as? String).flatMap({ Int($0.dropFirst(2), radix: 16) }),
                                  let pro = (info["device_productID"] as? String).flatMap({ Int($0.dropFirst(2), radix: 16) }) else { continue }
                            out[addr.uppercased()] = (ven, pro)
                        }
                    }
                }
            }
        }
        return out
    }
}

enum Log {
    static let url: URL = {
        let dir = FileManager.default.urls(for: .libraryDirectory, in: .userDomainMask)[0].appendingPathComponent("Logs")
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir.appendingPathComponent("SoundBaton.log")
    }()
    static let fmt: DateFormatter = {
        // Fixed format whatever the Mac's region or calendar settings (e.g. a Buddhist calendar year).
        let f = DateFormatter(); f.locale = Locale(identifier: "en_US_POSIX"); f.calendar = Calendar(identifier: .gregorian)
        f.dateFormat = "yyyy-MM-dd HH:mm:ss.SSS"; return f
    }()

    private static let lock = NSLock()
    /// Set once uninstalling has deleted the log, so nothing writes a new one.
    nonisolated(unsafe) static var off = false

    /// Thread-safe: the link queue and the main thread both log, and two unlocked writers
    /// overwrite each other's lines.
    /// The previous log, kept when the current one passes 512 KB (same as the PC).
    static var oldURL: URL { url.deletingPathExtension().appendingPathExtension("old.log") }

    static func write(_ s: String) {
        lock.lock(); defer { lock.unlock() }
        if off { return }
        let line = "\(fmt.string(from: Date()))  \(s)\n"
        let fm = FileManager.default
        if let size = (try? fm.attributesOfItem(atPath: url.path))?[.size] as? Int, size > 512 * 1024 {
            try? fm.removeItem(at: oldURL)
            try? fm.moveItem(at: url, to: oldURL)
        }
        if let h = try? FileHandle(forWritingTo: url) {
            h.seekToEndOfFile(); h.write(line.data(using: .utf8)!); try? h.close()
        } else {
            try? line.write(to: url, atomically: true, encoding: .utf8)
        }
    }
}

// MARK: - App

final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate, NSWindowDelegate, UNUserNotificationCenterDelegate {
    // MARK: Notices

    /// "Switch notices": a small notification when the AirPods switch, can't, or the PC is using them.
    private var switchNotices: Bool {
        get { defaults.object(forKey: "switchNotices") as? Bool ?? true }
        set { defaults.set(newValue, forKey: "switchNotices"); model.switchNotices = newValue }
    }
    private var failNoticeShown = false
    private var lowWarned: [String: Bool] = [:]
    private var updater: Updater?
    private var lastBatteryCheck = Date.distantPast

    /// Notice when an AirPod drops to 10% (once, until it's charged back above 20%).
    private func checkLowBattery(_ d: IOBluetoothDevice) {
        guard defaults.object(forKey: "lowBatteryAlert") as? Bool ?? true else { return }
        let b = battery(d)
        for (name, level) in [("Left AirPod", b.l), ("Right AirPod", b.r), ("AirPods", b.s)] {
            guard let v = level else { continue }
            let warned = lowWarned[name] ?? false
            if !warned, v <= 10 {
                lowWarned[name] = true
                Log.write("\(name) battery low (\(v)%)")
                post("\(name) battery is low (\(v)%).")
            } else if warned, v >= 20 { lowWarned[name] = false }
        }
    }

    /// "Release after 5 minutes of silence" (same as the PC's option): 0 = off.
    private var idleReleaseMinutes: Double {
        get { defaults.double(forKey: "idleReleaseMinutes") }
        set { defaults.set(newValue, forKey: "idleReleaseMinutes"); model.idleRelease = newValue > 0 }
    }
    private var connectedSince = Date()

    private func setUpNotices() {
        let c = UNUserNotificationCenter.current()
        c.delegate = self
        c.requestAuthorization(options: [.alert, .sound]) { [weak self] ok, error in
            // macOS refuses Notification Center to apps not signed with an Apple developer ID:
            // then SoundBaton shows its own banners instead.
            if let error { DispatchQueue.main.async { self?.ncRefused = true }; Log.write("notifications: macOS refused the request: \(error.localizedDescription) (\((error as NSError).domain) \((error as NSError).code)), using SoundBaton's own banners") }
            else if !ok { Log.write("notifications: turned off for SoundBaton in System Settings") }
            else { Log.write("notifications: allowed") }
            self?.refreshNoticePermission()
        }
    }

    /// Whether macOS lets SoundBaton show notifications; the Settings page shows a fix when it doesn't.
    private func refreshNoticePermission() {
        UNUserNotificationCenter.current().getNotificationSettings { [weak self] s in
            let state: String
            switch s.authorizationStatus {
            case .authorized, .provisional: state = s.alertSetting == .disabled ? "banners off" : "on"
            case .denied: state = "off"
            default: state = "not asked"
            }
            DispatchQueue.main.async {
                guard let self else { return }
                let shown = self.ncRefused && state != "on" ? "own" : state
                if self.model.noticePermission != shown { Log.write("notifications: \(shown)") }
                self.model.noticePermission = shown
            }
        }
    }

    private var ncRefused = false

    /// Low battery, switch and update notices. Each kind has its own on/off in Settings.
    private func post(_ text: String) {
        guard Thread.isMainThread else { DispatchQueue.main.async { self.post(text) }; return }
        Log.write("notice: \(text)")
        switch model.noticePermission {
        case "on": break
        case "off", "banners off": return   // turned off in System Settings: that's the user's choice
        default:
            MainActor.assumeIsolated { Banner.shared.show(text, icon: AppDelegate.bundleIcon) }
            return
        }
        let n = UNMutableNotificationContent()
        n.title = "SoundBaton"
        n.body = text
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: UUID().uuidString, content: n, trigger: nil)) { error in
            if let error { Log.write("notification not shown: \(error.localizedDescription)") }
        }
    }

    private func notice(_ text: String) {
        guard switchNotices else { return }
        post(text)
    }

    func userNotificationCenter(_ c: UNUserNotificationCenter, willPresent n: UNNotification, withCompletionHandler done: @escaping (UNNotificationPresentationOptions) -> Void) {
        done([.banner, .list])
    }

    private var item: NSStatusItem!
    private var timer: Timer?
    private var window: NSWindow?
    private let model = Model()
    private let defaults = UserDefaults.standard

    private var runs = SoundRuns()               // which app just started playing?
    private var lastPlaying = Date.distantPast  // last tick that had audio
    private var waitLoggedFor: Date?            // run we said "waiting" about
    private var onAirPodsAt = Date.distantPast  // this Mac's sound output last seen being the AirPods
    private var airPodsSoundAt = Date.distantPast   // ... with an app playing
    private var autoRetryAt = Date.distantPast   // after a failed switch on play: not again until then
    private var macCall: String?                 // app on this Mac that's in a call through the AirPods
    private var lostAt = Date.distantPast       // when the AirPods last left this Mac
    private var playingWhenLost = false
    /// This Mac's sound is going to the AirPods (or was, a moment ago). When you've picked another
    /// output yourself, what plays there is none of SoundBaton's business: it's never paused.
    private var soundGoesToAirPods: Bool { Date().timeIntervalSince(onAirPodsAt) < 2.5 }
    private let link = PCLink()
    private var callActive = false
    private var callOrigin: String?              // "pc" or "mac": where the AirPods were before the call
    private var macPausedForCall = false
    private var wasConnected = false
    private var busy = false { didSet { model.busy = busy } }

    /// Saved choice: Bluetooth address of the headphones to manage (stable even if macOS renames them).
    private var deviceAddress: String? {
        get { defaults.string(forKey: "deviceAddress") }
        set { defaults.set(newValue, forKey: "deviceAddress") }
    }
    private var autoSwitch: Bool {
        get { defaults.object(forKey: "autoSwitch") as? Bool ?? true }
        set { defaults.set(newValue, forKey: "autoSwitch"); model.autoSwitch = newValue }
    }
    private var pauseOnLeave: Bool {
        get { defaults.object(forKey: "pauseOnLeave") as? Bool ?? true }
        set { defaults.set(newValue, forKey: "pauseOnLeave"); model.pauseOnLeave = newValue }
    }
    private var callHandoff: Bool {
        get { defaults.object(forKey: "callHandoff") as? Bool ?? true }
        set { defaults.set(newValue, forKey: "callHandoff"); model.callHandoff = newValue }
    }
    /// Where the AirPods must stay ("off" = automatic). Shared with the PC; the newest change wins.
    private var lockTo: String {
        get { defaults.string(forKey: "lockTo") ?? "off" }
        set { defaults.set(newValue, forKey: "lockTo"); model.lockTo = newValue }
    }
    /// "Connect over" for the PC link: "wifi" or "bluetooth". Shared with the PC; the newest change wins.
    private var linkVia: String {
        get { defaults.string(forKey: "linkVia") ?? "auto" }
        set { defaults.set(newValue, forKey: "linkVia"); model.linkVia = newValue }
    }
    private var linkViaTime: Double {
        get { defaults.double(forKey: "linkViaTime") }
        set { defaults.set(newValue, forKey: "linkViaTime") }
    }
    private var lockTime: Double {
        get { defaults.double(forKey: "lockTime") }
        set { defaults.set(newValue, forKey: "lockTime") }
    }
    private var lockRetryAt = Date().addingTimeInterval(5)   // a lock saved before a restart applies again
    private var triggerSeconds: Double {
        let v = defaults.double(forKey: "switchDelaySeconds"); return v > 0 ? v : 0.25
    }

    func applicationWillTerminate(_ note: Notification) {
        Log.write("SoundBaton (Mac) quitting")
    }

    func applicationDidFinishLaunching(_ note: Notification) {
        // CLI test hooks:  SoundBaton.app/Contents/MacOS/SoundBaton --list | --connect
        let args = CommandLine.arguments
        if args.contains("--list") {
            for d in pairedAudioDevices() { print("\(d.name ?? "?")  \(d.addressString ?? "")  connected=\(d.isConnected())  battery=\(battery(d))") }
            print("selected: \(device()?.name ?? "none")")
            print("default output: \(Audio.defaultOutputDevice().flatMap(Audio.name) ?? "none")")
            print("apps playing now: \(Audio.playingApps().map { $0.isEmpty ? "none" : $0.joined(separator: ", ") } ?? "unavailable")")
            exit(0)
        }
        if args.contains("--calls") {
            // Watches for 3 minutes and prints call state + every process using audio. For testing.
            print("call observer available: \(Calls.available)")
            var last = ""
            let end = Date().addingTimeInterval(180)
            while Date() < end {
                let c = Calls.current()
                let line = "call=\(c.active ? c.info : "none")  audio=\(Audio.playingApps(all: true)?.joined(separator: ", ") ?? "?")"
                if line != last { print("\(Log.fmt.string(from: Date()))  \(line)"); fflush(stdout); last = line }
                RunLoop.current.run(until: Date().addingTimeInterval(0.5))
            }
            exit(0)
        }
        if args.contains("--connect"), let d = device() {
            print(connectBlocking(d) ? "connected" : "connect FAILED"); exit(0)
        }

        // Set the Dock icon ourselves: macOS can keep showing a stale cached (blank) icon after an update.
        NSApp.applicationIconImage = Self.bundleIcon
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        // Left click: glass popover. Right click (or Ctrl-click): the classic menu.
        rightMenu.delegate = self
        item.button?.target = self
        item.button?.action = #selector(statusClicked(_:))
        item.button?.sendAction(on: [.leftMouseUp, .rightMouseUp])
        popover.behavior = .transient
        popover.animates = true
        popover.contentViewController = NSHostingController(rootView: MenuBarView(model: model, openWindow: { [weak self] in
            self?.popover.performClose(nil); self?.showWindow()
        }))
        updateIcon(connected: false)
        if let page = ProcessInfo.processInfo.environment["SOUNDBATON_PAGE"] {   // for screenshots while developing
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { [weak self] in self?.model.page = page; self?.showWindow() }
        }
        if ProcessInfo.processInfo.environment["SOUNDBATON_SHOW_POPOVER"] != nil {   // for screenshots while developing
            DispatchQueue.main.asyncAfter(deadline: .now() + 2) { [weak self] in
                if let b = self?.item.button { self?.statusClicked(b) }
            }
        }

        model.autoSwitch = autoSwitch
        model.openAtLogin = SMAppService.mainApp.status == .enabled
        model.onToggleConnect = { [weak self] in self?.toggleConnect() }
        model.onSelect = { [weak self] id in self?.deviceAddress = id; self?.refreshModel() }
        model.onAutoSwitch = { [weak self] v in self?.autoSwitch = v }
        model.pauseOnLeave = pauseOnLeave
        model.onPauseOnLeave = { [weak self] v in self?.pauseOnLeave = v }
        model.callHandoff = callHandoff
        model.onCallHandoff = { [weak self] v in self?.callHandoff = v }
        link.onChange = { [weak self] in self?.refreshLinkModel() }
        link.onWant = { [weak self] in self?.releaseForPC() }
        link.onTake = { [weak self] in
            guard let self, let d = self.device(), !d.isConnected() else { return }
            if self.lockTo != "off" { self.setLock("off") }
            self.connect(d, reason: "Your PC sent them here")
        }
        registerHotkey()
        model.onSendToPC = { [weak self] in self?.sendToPC() }
        link.onLock = { [weak self] v, t in self?.receivedLock(v, t) }
        link.onVia = { [weak self] v, t in
            guard let self, t > self.linkViaTime else { return }
            self.linkViaTime = t
            if v != self.linkVia { self.linkVia = v; Log.write("PC link: connect over \(v) (set on PC)") }
        }
        model.ignoredApps = Audio.ignoredApps
        updater = Updater(busy: { [weak self] in
            guard let self, let d = self.device() else { return false }
            return d.isConnected() && Date().timeIntervalSince(self.airPodsSoundAt) < 120
        })
        updater?.onStatus = { [weak self] s in if !s.isEmpty { self?.model.updateStatus = s } }
        updater?.onNotice = { [weak self] s in self?.notice(s) }
        model.autoUpdate = updater?.auto ?? true
        model.onAutoUpdate = { [weak self] v in self?.updater?.auto = v; self?.model.autoUpdate = v }
        model.onCheckUpdates = { [weak self] in self?.updater?.check(manual: true) }
        model.updateStatus = Updater.enabled ? "SoundBaton checks for new versions every few hours." : "Updates are off in this build."
        model.switchNotices = switchNotices
        model.idleRelease = idleReleaseMinutes > 0
        model.onIdleRelease = { [weak self] v in self?.idleReleaseMinutes = v ? 5 : 0 }
        model.lowBatteryAlert = defaults.object(forKey: "lowBatteryAlert") as? Bool ?? true
        model.onLowBatteryAlert = { [weak self] v in self?.defaults.set(v, forKey: "lowBatteryAlert"); self?.model.lowBatteryAlert = v }
        model.onSwitchNotices = { [weak self] v in self?.switchNotices = v }
        setUpNotices()
        model.onFixNotices = { [weak self] in
            // Never asked (or asked by an older build that macOS refused): ask now, else open the page.
            if self?.model.noticePermission == "not asked" { self?.setUpNotices() }
            NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.Notifications-Settings.extension?id=local.soundbaton.mac")!)
        }
        model.onCheckNotices = { [weak self] in self?.refreshNoticePermission() }
        Banner.shared.onClick = { [weak self] in self?.showWindow() }
        model.onTestNotice = { [weak self] in self?.post("Notifications work. You'll see switch and low battery notices here.") }
        model.onIgnoreApps = { [weak self] list in
            Audio.ignoredApps = list
            self?.model.ignoredApps = list
            Log.write("Ignored apps: \(list.isEmpty ? "none" : list.joined(separator: ", "))")
        }
        model.linkVia = linkVia
        model.onLinkVia = { [weak self] v in
            guard let self, v == "auto" || v == "wifi" || v == "bluetooth", v != self.linkVia else { return }
            self.linkVia = v
            self.linkViaTime = Date().timeIntervalSince1970 * 1000
            Log.write("PC link: connect over \(v) (set here)")
            self.link.send("VIA \(v) \(Int64(self.linkViaTime))")   // the PC reconnects the new way
        }
        link.onLinked = { [weak self] in
            guard let self else { return }
            self.link.send("LOCK \(self.lockTo) \(Int64(self.lockTime))")
            self.link.send("VIA \(self.linkVia) \(Int64(self.linkViaTime))")
            self.sentState = ""                       // send our state again
            // If a call ended while the link was down, the PC is still waiting to hear about it.
            if !self.callActive { self.link.send("CALL-END") }
        }
        link.onPeerState = { [weak self] st in self?.peerState = st; self?.refreshModel() }
        link.onPairRequest = { [weak self] req, answer in
            guard let self else { answer(false); return }
            self.pairAnswer = answer
            self.model.pairRequest = req
            self.showWindow()
            NSApp.requestUserAttention(.criticalRequest)
        }
        link.onPairRequestGone = { [weak self] id in
            if self?.model.pairRequest?.id == id { self?.model.pairRequest = nil; self?.pairAnswer = nil }
        }
        model.onAnswerPair = { [weak self] ok in
            self?.pairAnswer?(ok); self?.pairAnswer = nil; self?.model.pairRequest = nil
        }
        model.onForgetPC = { [weak self] id in
            // Same as the PC: ask first, since linking again needs both computers and the code.
            guard let self else { return }
            let a = NSAlert()
            a.messageText = "Unlink \(self.link.pairedPCs[id] ?? "this PC")?"
            a.informativeText = "You can link again any time."
            a.addButton(withTitle: "Unlink")
            a.addButton(withTitle: "Cancel")
            if a.runModal() == .alertFirstButtonReturn { self.link.forget(id) }
        }
        model.macName = link.macName
        model.setupDone = defaults.bool(forKey: "setupDone2")
        model.onFinishSetup = { [weak self] in self?.defaults.set(true, forKey: "setupDone2"); self?.model.setupDone = true; self?.resizeWindow() }
        // "Open at login" is recommended (and Windows' "Start with Windows" is on by default), so the
        // first setup turns it on; the switch on that page is there to turn it off.
        model.onReachedLastSetupStep = { [weak self] in
            guard let self, !self.defaults.bool(forKey: "loginItemOffered") else { return }
            self.defaults.set(true, forKey: "loginItemOffered")
            if SMAppService.mainApp.status != .enabled { self.setOpenAtLogin(true) }
        }
        Uninstaller.forgetAllPCs = { [weak self] in
            guard let self else { return }
            for id in self.link.pairedPCs.keys { self.link.forget(id) }
        }
        model.onRunSetup = { [weak self] in self?.model.setupStep = 0; self?.model.setupDone = false; self?.resizeWindow() }
        model.keysAllowed = Media.canPressKeys
        model.onAllowKeys = { [weak self] in
            Media.askForKeyPermission()
            NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
            DispatchQueue.main.asyncAfter(deadline: .now() + 2) { self?.model.keysAllowed = Media.canPressKeys }
        }
        refreshLinkModel()
        model.lockTo = lockTo
        model.onLock = { [weak self] v in self?.setLock(v) }
        link.start()
        if !Calls.available { Log.write("call detection unavailable on this macOS") }
        model.onOpenAtLogin = { [weak self] v in self?.setOpenAtLogin(v) }

        // Sound already going when SoundBaton starts (e.g. after an update) is not "started playing".
        lostAt = Date()
        let t = Timer(timeInterval: 0.5, repeats: true) { [weak self] _ in self?.tick() }
        RunLoop.main.add(t, forMode: .common)        // keeps running while menus are open
        timer = t
        refreshModel()
        Log.write("SoundBaton (Mac) started, managing '\(device()?.name ?? "nothing yet")'")

        // Opened by hand → show the window. Started at login → stay quietly in the menu bar.
        let atLogin = ProcessInfo.processInfo.systemUptime < 180 && SMAppService.mainApp.status == .enabled
        if !atLogin || !model.setupDone { showWindow() }
    }

    /// Double-clicking the app again (Finder, Launchpad, Spotlight) brings the window back.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        showWindow(); return true
    }

    @objc func showWindow() {
        if window == nil {
            let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 500, height: 818),
                             styleMask: [.titled, .closable, .miniaturizable, .fullSizeContentView], backing: .buffered, defer: false)
            w.title = "SoundBaton"
            w.titleVisibility = .hidden
            w.titlebarAppearsTransparent = true
            w.isMovableByWindowBackground = true
            w.isOpaque = false
            w.backgroundColor = .clear
            w.isReleasedWhenClosed = false
            w.contentView = NSHostingView(rootView: ContentView(model: model))
            w.delegate = self
            window = w
            resizeWindow()
            w.center()
        }
        refreshModel()
        NSApp.setActivationPolicy(.regular)          // Dock icon while the window is open
        // Hand the Dock our icon after becoming a Dock app, or it may show a stale cached (blank) one.
        DispatchQueue.main.async { NSApp.applicationIconImage = Self.bundleIcon }
        window?.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    func windowWillClose(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)        // back to menu-bar only
    }

    // MARK: Bluetooth

    private func pairedAudioDevices() -> [IOBluetoothDevice] {
        // SoundBaton is for Apple AirPods only (every generation). Not Beats, not other brands.
        let ids = AirPodsModels.pairedIDs()
        return (IOBluetoothDevice.pairedDevices() as? [IOBluetoothDevice] ?? []).filter {
            AirPodsModels.isAirPods(name: $0.name, ids: ids[($0.addressString ?? "").uppercased().replacingOccurrences(of: "-", with: ":")])
        }
    }

    private func device() -> IOBluetoothDevice? {
        let all = pairedAudioDevices()
        if let a = deviceAddress, let d = all.first(where: { $0.addressString?.lowercased() == a.lowercased() }) { return d }
        let d = all.first
        if let d, deviceAddress == nil { deviceAddress = d.addressString }
        return d
    }

    /// Battery levels macOS already knows for connected Apple headphones (nil when unknown).
    private func battery(_ d: IOBluetoothDevice) -> (l: Int?, r: Int?, c: Int?, s: Int?) {
        func read(_ key: String) -> Int? {
            guard d.responds(to: NSSelectorFromString(key)),
                  let n = d.value(forKey: key) as? NSNumber, n.intValue > 0, n.intValue <= 100 else { return nil }
            return n.intValue
        }
        return (read("batteryPercentLeft"), read("batteryPercentRight"), read("batteryPercentCase"), read("batteryPercentSingle"))
    }

    /// Opens the Bluetooth link and routes Mac audio to it. Blocks: 1-3 s when the AirPods answer, about
    /// 20 s (macOS' own limit) when they don't.
    private func connectBlocking(_ d: IOBluetoothDevice) -> Bool {
        let address = d.addressString ?? ""
        let r = d.openConnection()
        Log.write("openConnection(\(d.name ?? "?")) -> \(r)")
        let started = Date()
        for i in 0..<60 {
            if d.isConnected() {
                if Audio.setDefaultOutput(btAddress: address) {
                    Log.write(String(format: "sound output -> AirPods (%.1f s)", Date().timeIntervalSince(started)))
                    return true
                }
            } else if r != kIOReturnSuccess, i >= 5 { return false }   // they didn't answer: nothing to wait for
            Thread.sleep(forTimeInterval: 0.15)
        }
        return d.isConnected()
    }

    private func connect(_ d: IOBluetoothDevice, reason: String, then done: ((Bool) -> Void)? = nil) {
        guard !busy else { done?(false); return }
        busy = true
        Log.write("\(reason) -> connecting \(d.name ?? "?")")
        let askPC = !link.peers.isEmpty
        let fromPC = askPC && (peerState.map { $0.hasAirPods && Date().timeIntervalSince($0.at) < 30 } ?? false)
        if askPC { link.send("WANT") }              // PC: pause and let go now
        DispatchQueue.global(qos: .userInitiated).async {
            if askPC { Thread.sleep(forTimeInterval: 0.4) }
            let ok = self.connectBlocking(d)
            DispatchQueue.main.async {
                self.busy = false
                self.model.lastEvent = ok ? "Switched to this Mac (\(reason.lowercased()))" : "Couldn't connect. Are the AirPods out of the case?"
                if !ok { Log.write("connect failed") }
                if !ok, fromPC, !self.callActive {       // the PC let go for this: don't leave them nowhere
                    self.runs.useAll()
                    self.link.send("TAKE")
                    Log.write("couldn't connect them here -> the PC takes them back")
                }
                if ok, reason.hasSuffix("started playing") {
                    self.notice("AirPods switched to this Mac for \(AppNames.display(reason.replacingOccurrences(of: " started playing", with: ""))).")
                }
                if ok { self.failNoticeShown = false }
                else if reason != Self.lockReason, !self.failNoticeShown {
                    // Once, until a switch works again: while another device keeps the AirPods,
                    // every sound would fail the same way. (Never for the lock's own retries.)
                    self.failNoticeShown = true
                    self.notice("Couldn't switch the AirPods to this Mac. Are they in the case, or busy with another device?")
                }
                self.refreshModel()
                done?(ok)
            }
        }
    }

    private func toggleConnect() {
        guard let d = device() else { return }
        // Doing it by hand beats the lock (otherwise the lock would undo it a moment later).
        if lockTo != "off" { setLock("off") }
        if d.isConnected() {
            busy = true
            DispatchQueue.global().async {
                let r = d.closeConnection()
                Log.write("closeConnection -> \(r)")
                DispatchQueue.main.async { self.busy = false; self.refreshModel() }
            }
        } else {
            connect(d, reason: "You clicked Connect")
        }
    }

    private func setOpenAtLogin(_ on: Bool) {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
        } catch { Log.write("login item: \(error)") }
        model.openAtLogin = SMAppService.mainApp.status == .enabled
    }

    private func resizeWindow() {
        guard let w = window else { return }
        var h: CGFloat = model.setupDone ? 640 : 628
        if ProcessInfo.processInfo.environment["SOUNDBATON_TALL_WINDOW"] != nil { h = 1500 }   // full-page screenshots while developing
        // Settings use the normal opaque window background; the setup guide sits on glass.
        w.isOpaque = model.setupDone
        w.backgroundColor = model.setupDone ? .windowBackgroundColor : .clear
        var f = w.frame
        f.origin.y += f.height - h
        f.size = NSSize(width: model.setupDone ? 860 : 480, height: h)
        // An empty unified toolbar insets the traffic lights so they sit inside the floating glass sidebar.
        if model.setupDone, w.toolbar == nil {
            w.toolbar = NSToolbar(identifier: "SoundBatonMain")
            w.toolbarStyle = .unified
        } else if !model.setupDone, w.toolbar != nil {
            w.toolbar = nil
        }
        w.setFrame(f, display: true, animate: w.isVisible)
    }

    // MARK: Link state

    private var peerState: PeerState?
    private var pairAnswer: ((Bool) -> Void)?
    private var sentState = ""
    private var sentStateAt = Date.distantPast
    private var wasOnline = false

    private func refreshLinkModel() {
        let online = Set(link.peers)
        model.pcVia = link.peerVia
        model.pcs = link.pairedPCs.map { LinkedPC(id: $0.key, name: $0.value, online: online.contains($0.value)) }
            .sorted { $0.name < $1.name }
        // "Offline since": the moment the link was last up, so save it while up and as it drops.
        if !online.isEmpty || wasOnline { defaults.set(Date().timeIntervalSince1970, forKey: "pcLastSeen") }
        wasOnline = !online.isEmpty
        if online.isEmpty { peerState = nil }
        let seen = defaults.double(forKey: "pcLastSeen")
        model.pcLastSeen = seen > 0 ? Date(timeIntervalSince1970: seen) : nil
        refreshModel()
    }

    /// Tells the PC whether the AirPods are here and the battery macOS reads: when it changes, and
    /// again every 10 s so its view never goes stale.
    private func sendState(connected: Bool) {
        guard !link.peers.isEmpty else { return }
        let b = connected ? (model.left ?? model.single ?? -1, model.right ?? model.single ?? -1, model.caseLevel ?? -1) : (-1, -1, -1)
        let now = Date()
        let playingHere = connected && now.timeIntervalSince(airPodsSoundAt) < 4
        let s = "STATE \(connected ? 1 : 0) \(b.0) \(b.1) \(b.2) \(playingHere ? 1 : 0) \(macCall != nil ? 1 : 0)"
        if s != sentState || now.timeIntervalSince(sentStateAt) > 10 { sentState = s; sentStateAt = now; link.send(s) }
    }

    // MARK: Loop

    private var lastModelRefresh = Date.distantPast

    private func refreshModel() {
        lastModelRefresh = Date()
        let all = pairedAudioDevices()
        model.devices = all.map { HeadphoneItem(id: $0.addressString ?? "", name: $0.name ?? "?") }
        let d = device()
        model.selected = d?.addressString ?? ""
        model.paired = d != nil
        model.name = d?.name ?? "AirPods"
        model.connected = d?.isConnected() ?? false
        model.batteryFromPC = false
        if let d, model.connected {
            let b = battery(d)
            model.left = b.l; model.right = b.r; model.caseLevel = b.c; model.single = b.s
        } else if let p = peerState, Date().timeIntervalSince(p.at) < 300, p.left != nil || p.right != nil || p.caseLevel != nil {
            model.left = p.left; model.right = p.right; model.caseLevel = p.caseLevel; model.single = nil
            model.batteryFromPC = true
        } else {
            model.left = nil; model.right = nil; model.caseLevel = nil; model.single = nil
        }
        model.location = model.connected ? "mac" : (peerState?.hasAirPods == true && !link.peers.isEmpty) ? "pc" : "none"
        if Self.screenshotMode { applyScreenshotMode() }
    }

    /// SOUNDBATON_SCREENSHOTS=1: the window shows sample names and battery instead of your own
    /// (for documentation screenshots). Display only: switching itself is unaffected.
    static let screenshotMode = ProcessInfo.processInfo.environment["SOUNDBATON_SCREENSHOTS"] == "1"
    private func applyScreenshotMode() {
        model.name = "AirPods Pro"
        model.devices = [HeadphoneItem(id: "sample", name: "AirPods Pro")]
        model.selected = "sample"
        model.paired = true
        model.connected = true
        model.location = "mac"
        model.left = 92; model.right = 88; model.caseLevel = 64; model.single = nil
        model.batteryFromPC = false
        model.pcs = [LinkedPC(id: "sample", name: "Windows PC", online: true)]
        model.pcVia = "Bluetooth"
        model.macName = "MacBook Pro"
        model.lastTrigger = ""
        model.linkVia = "auto"
        model.openAtLogin = true
        model.updateStatus = "SoundBaton checks for new versions every few hours."
    }

    private func tick() {
        // Until setup is finished SoundBaton only watches: no switching, pausing or call handoff.
        // (The PC link still runs, so setup can link the PC.)
        guard model.setupDone else {
            callActive = Calls.current().active
            let c = device()?.isConnected() ?? false
            if c != wasConnected { wasConnected = c; updateIcon(connected: c) }
            return
        }
        let call = Calls.current()
        if call.active != callActive {
            callActive = call.active
            if call.active { callStarted(call.info) } else { callEnded() }
        }
        guard let d = device() else { updateIcon(connected: false); return }
        let connected = d.isConnected()
        let now = Date()
        if connected != wasConnected {
            wasConnected = connected
            updateIcon(connected: connected)
            Log.write("\(d.name ?? "?") \(connected ? "connected" : "disconnected")")
            if connected { connectedSince = now }
            refreshModel()
            if !connected {
                lockRetryAt = now.addingTimeInterval(1.5)
                lostAt = now
                // Audio playing right now belongs to the old connection: it must not pull them back.
                playingWhenLost = soundGoesToAirPods && now.timeIntervalSince(lastPlaying) < SoundRuns.gap
                if playingWhenLost, pauseOnLeave, !busy { pauseAfterLoss() }
            }
        } else if window?.isVisible == true || popover.isShown, now.timeIntervalSince(lastModelRefresh) > 3 {
            refreshModel()
        }

        sendState(connected: connected)
        if !link.peers.isEmpty, now.timeIntervalSince1970 - defaults.double(forKey: "pcLastSeen") > 60 {
            defaults.set(now.timeIntervalSince1970, forKey: "pcLastSeen")
        }

        if connected, now.timeIntervalSince(lastBatteryCheck) > 60 {
            lastBatteryCheck = now
            checkLowBattery(d)
        }
        // Release after a stretch of silence, so the PC or iPhone can take them easily.
        if connected, idleReleaseMinutes > 0, lockTo != "mac", !callActive, !busy,
           now.timeIntervalSince(max(airPodsSoundAt, connectedSince)) > idleReleaseMinutes * 60 {
            Log.write("Mac silent for \(Int(idleReleaseMinutes)) min -> releasing the AirPods")
            busy = true
            DispatchQueue.global().async { d.closeConnection(); DispatchQueue.main.async { self.busy = false; self.refreshModel() } }
            return
        }

        // Lock: the locked computer keeps them; the other one never holds them (calls excepted).
        if !callActive, !busy {
            if lockTo == "mac", !connected, now >= lockRetryAt {
                lockRetryAt = now.addingTimeInterval(30)
                connect(d, reason: Self.lockReason) { [weak self] ok in
                    // Probably in their case: try again in 2 minutes, not every 30 s.
                    if !ok { self?.lockRetryAt = Date().addingTimeInterval(120) }
                }
            } else if lockTo == "pc", connected {
                Log.write("Locked to the PC -> letting go")
                busy = true
                DispatchQueue.global().async { d.closeConnection(); DispatchQueue.main.async { self.busy = false } }
            }
        }

        // Prefer "which app is playing" (ignores alert sounds); fall back to the device's running flag.
        let apps = Audio.playingApps()
        let playing = apps.map { !$0.isEmpty } ?? (Audio.defaultOutputDevice().map(Audio.isRunning) ?? false)
        if playing { lastPlaying = now }
        watchRinging(apps ?? [], now)
        runs.heard(apps ?? (playing ? ["This Mac"] : []), at: now)
        if connected, let out = Audio.defaultOutputDevice(), Audio.isDevice(out, btAddress: d.addressString ?? "") {
            onAirPodsAt = now
            if playing { airPodsSoundAt = now }
        }
        // In a call with them on this Mac? The PC then leaves them here, whatever starts playing there.
        let inCall = connected && soundGoesToAirPods ? Audio.callApp() : nil
        if inCall != macCall {
            Log.write(inCall.map { "\($0) is in a call through the AirPods" } ?? "call through the AirPods over")
            macCall = inCall
        }

        // Only an app that STARTED playing after the AirPods left this Mac counts, once each time: the
        // same rule as the Windows app, so two computers never fight over them. (A pause of 2 s or
        // more, then play again, is a new start.)
        guard autoSwitch, lockTo != "pc", !busy, !connected, !callActive,
              let run = runs.started(at: now, after: lostAt, usual: triggerSeconds) else { return }
        let pcHasThem = !link.peers.isEmpty && (peerState.map { $0.hasAirPods && now.timeIntervalSince($0.at) < 30 } ?? false)
        switch SoundRuns.verdict(run, at: now, usual: triggerSeconds, pcHasThem: pcHasThem, pcPlaying: peerState?.playing == true,
                                 pcInCall: peerState?.inCall == true, retryAt: autoRetryAt) {
        case .wait(let why):
            if waitLoggedFor != run.start { waitLoggedFor = run.start; Log.write("\(run.app) started playing -> waiting, \(why)") }
        case .leave(let why):
            runs.use(run.app)
            Log.write("\(run.app) started playing -> not switching, \(why)")
        case .take:
            runs.useAll()
            model.lastTrigger = run.app
            connect(d, reason: "\(run.app) started playing") { [weak self] ok in
                self?.autoRetryAt = ok ? .distantPast : Date().addingTimeInterval(60)
            }
        }
    }

    // MARK: iPhone calls

    private var ringWatchUntil = Date.distantPast
    private var ringSaid = ""

    /// The Phone or FaceTime app makes sound: note in the log what macOS says about the call and which
    /// processes carry its sound, for two minutes. (Names of processes only, never who is calling.)
    private func watchRinging(_ apps: [String], _ now: Date) {
        if apps.contains(where: { $0 == "Phone" || $0 == "FaceTime" }) { ringWatchUntil = now.addingTimeInterval(120) }
        guard now < ringWatchUntil else { ringSaid = ""; return }
        let c = Calls.current()
        let line = "ringing: macOS reports \(c.active ? "a call (\(c.info))" : "no call"); sound: \(Audio.inUse())"
        if line != ringSaid { ringSaid = line; Log.write(line) }
    }

    /// The iPhone is ringing (or a call started). Make sure the AirPods are with the Apple devices.
    private func callStarted(_ info: String) {
        Log.write("iPhone call: \(info)")
        model.lastEvent = "iPhone call"
        guard callHandoff, let d = device() else { return }
        if d.isConnected() {
            // Already on the Mac: Apple moves them to the iPhone if you answer there. Pause the Mac
            // and remember to bring them back and resume afterwards.
            callOrigin = "mac"
            if soundGoesToAirPods, Audio.playingApps().map({ !$0.isEmpty }) ?? false {
                Media.pause(); macPausedForCall = true
                Log.write("call: paused this Mac")
            }
        } else {
            link.requestHandoff { [weak self] handed in
                guard let self else { return }
                guard handed else { Log.write("call: the PC doesn't have the AirPods, nothing to do"); return }
                guard self.callActive else { self.link.send("CALL-END"); return }   // call already over
                self.callOrigin = "pc"
                self.connect(d, reason: "iPhone call")
            }
        }
    }

    /// Call over: give the AirPods back to wherever they were and resume what was playing.
    private func callEnded() {
        Log.write("iPhone call ended")
        runs.useAll()                    // audio around the call must not trigger a switch
        let origin = callOrigin; callOrigin = nil
        let resumeMac = macPausedForCall; macPausedForCall = false
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { [weak self] in
            guard let self, !self.callActive else { return }
            switch origin {
            case "pc":
                Log.write("call: handing AirPods back to the PC")
                if let d = self.device(), d.isConnected() {
                    // Let go first so the PC gets them straight away instead of fighting for them.
                    DispatchQueue.global().async {
                        d.closeConnection()
                        DispatchQueue.main.async { self.link.send("CALL-END") }
                    }
                } else {
                    self.link.send("CALL-END")
                }
            case "mac":
                guard let d = self.device() else { return }
                let resume = {
                    if resumeMac { DispatchQueue.main.asyncAfter(deadline: .now() + 0.7) { Media.play(); Log.write("call: resumed this Mac") } }
                }
                if d.isConnected() { resume() }
                else if self.lockTo != "pc" { self.connect(d, reason: "Call ended") { ok in if ok { resume() } } }
            default: break
            }
        }
    }

    // MARK: Lock

    private static let lockReason = "Locked to this Mac"

    private func lockName(_ v: String) -> String { v == "mac" ? "this Mac" : v == "pc" ? "the PC" : "automatic" }

    /// You picked a lock here: save it, tell the PC, and act on it now.
    private func setLock(_ v: String) {
        guard ["off", "mac", "pc"].contains(v), v != lockTo else { model.lockTo = lockTo; return }
        lockTime = Date().timeIntervalSince1970 * 1000
        applyLock(v, from: "here")
        link.send("LOCK \(v) \(Int64(lockTime))")
    }

    private func receivedLock(_ v: String, _ t: Double) {
        guard ["off", "mac", "pc"].contains(v), t > lockTime else { return }
        lockTime = t
        if v != lockTo { applyLock(v, from: "PC") }
    }

    private func applyLock(_ v: String, from: String) {
        lockTo = v
        lockRetryAt = Date()            // act on it at the next tick
        // Sound already playing doesn't move them when the lock changes: turning it off leaves
        // the AirPods where they are until something new starts playing.
        runs.useAll()
        Log.write("Lock: \(v == "off" ? "off (automatic switching)" : "AirPods stay on \(lockName(v))") (set on \(from))")
        model.lastEvent = v == "off" ? "Automatic switching" : "AirPods locked to \(lockName(v))"
    }

    /// "Send to PC": let go here, then tell the PC to connect them.
    private func sendToPC() {
        guard let d = device(), d.isConnected(), !link.peers.isEmpty, !busy else { return }
        if lockTo != "off" { setLock("off") }
        Log.write("You sent the AirPods to the PC")
        if soundGoesToAirPods, Audio.playingApps().map({ !$0.isEmpty }) ?? false { Media.pause() }
        lostAt = Date()
        runs.useAll()                        // the sound playing now must not pull them back
        busy = true
        DispatchQueue.global().async {
            d.closeConnection()
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
                self.busy = false
                self.link.send("TAKE")
                self.refreshModel()
            }
        }
    }

    /// ⌃⌥A: send them to the PC when they're here and the PC is linked; otherwise connect or disconnect.
    fileprivate func hotkeySwitch() {
        if let d = device(), d.isConnected(), !link.peers.isEmpty { sendToPC() } else { toggleConnect() }
    }

    private var hotKeyRef: EventHotKeyRef?
    private func registerHotkey() {
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, _, ctx in
            let me = Unmanaged<AppDelegate>.fromOpaque(ctx!).takeUnretainedValue()
            DispatchQueue.main.async { me.hotkeySwitch() }
            return noErr
        }, 1, &spec, Unmanaged.passUnretained(self).toOpaque(), nil)
        let id = EventHotKeyID(signature: OSType(0x53444254), id: 1)   // 'SDBT'
        let r = RegisterEventHotKey(UInt32(kVK_ANSI_A), UInt32(controlKey | optionKey), id, GetApplicationEventTarget(), 0, &hotKeyRef)
        if r != noErr { Log.write("shortcut ⌃⌥A unavailable (\(r))") }
    }

    /// The PC started playing and is about to connect: pause here and let go straight away.
    private func releaseForPC() {
        guard model.setupDone, !callActive, !busy, lockTo != "mac", let d = device(), d.isConnected() else { return }
        let playing = soundGoesToAirPods && Audio.playingApps().map { !$0.isEmpty } ?? false
        Log.write("PC wants the AirPods -> \(playing && pauseOnLeave ? "pausing and " : "")letting go")
        if playing && pauseOnLeave { Media.pause() }
        lostAt = Date()
        busy = true
        DispatchQueue.global().async {
            d.closeConnection()
            DispatchQueue.main.async { self.busy = false; self.refreshModel() }
        }
    }

    /// The AirPods just left while the Mac was playing (another computer took them): pause the Mac,
    /// like Apple does, so it doesn't blast out of the speakers.
    private func pauseAfterLoss() {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) { [weak self] in
            guard let self, !self.wasConnected else { return }
            guard Audio.playingApps().map({ !$0.isEmpty }) ?? true else { return }   // already stopped by itself
            Log.write("AirPods switched away while playing -> pause")
            Media.pause()
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) { [weak self] in
                // Only press the Play/Pause key (a toggle) when macOS confirms media is STILL playing;
                // otherwise a key press could restart something that did pause.
                Media.nowPlayingIsPlaying { isPlaying in
                    guard let self, !self.wasConnected, isPlaying == true else { return }
                    if Media.canPressKeys {
                        Log.write("still playing -> Play/Pause key")
                        Media.pressPlayPause()
                    } else {
                        Log.write("still playing; allow SoundBaton under Privacy & Security › Accessibility so it can press Play/Pause")
                        Media.askForKeyPermission()
                        self.model.lastEvent = "To pause other apps, allow SoundBaton in System Settings › Privacy & Security › Accessibility."
                    }
                }
            }
        }
    }

    private let popover = NSPopover()
    private let rightMenu = NSMenu()

    @objc private func statusClicked(_ sender: NSStatusBarButton) {
        let e = NSApp.currentEvent
        if e?.type == .rightMouseUp || e?.modifierFlags.contains(.control) == true {
            item.menu = rightMenu
            item.button?.performClick(nil)
            item.menu = nil
        } else if popover.isShown {
            popover.performClose(nil)
        } else {
            refreshModel()
            popover.show(relativeTo: sender.bounds, of: sender, preferredEdge: .minY)
            popover.contentViewController?.view.window?.makeKey()
        }
    }

    private func updateIcon(connected: Bool) {
        guard let button = item?.button else { return }
        // Always full strength so it's easy to find.
        button.image = Self.menuIcon
        button.appearsDisabled = false
        button.toolTip = connected ? "SoundBaton: AirPods on this Mac" : "SoundBaton"
    }

    /// The SoundBaton logo (design/app-icon.png; all icons are made from it by design/make-platform-icons.swift).
    static let bundleIcon: NSImage = Bundle.main.url(forResource: "AppIcon", withExtension: "icns")
        .flatMap { NSImage(contentsOf: $0) } ?? NSApp.applicationIconImage

    /// The logo's earbuds and arc as a menu bar template (follows light and dark menu bars).
    static let menuIcon: NSImage? = {
        guard let img = Bundle.main.image(forResource: "MenuIcon") else { return nil }
        img.size = NSSize(width: 18, height: 18)
        img.isTemplate = true
        img.accessibilityDescription = "SoundBaton"
        return img
    }()

    // MARK: Menu bar menu

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        let d = device()
        let connected = d?.isConnected() ?? false

        let open = NSMenuItem(title: "Open SoundBaton", action: #selector(showWindow), keyEquivalent: "")
        open.target = self
        menu.addItem(open)
        menu.addItem(.separator())

        let header = NSMenuItem(title: "\(d?.name ?? "AirPods") — \(d == nil ? "not paired" : connected ? "connected" : "not connected")", action: nil, keyEquivalent: "")
        header.isEnabled = false
        menu.addItem(header)

        let c = NSMenuItem(title: connected ? "Disconnect" : "Connect to this Mac", action: #selector(menuToggleConnect), keyEquivalent: "")
        c.target = self; c.isEnabled = d != nil
        menu.addItem(c)

        if connected, !link.peers.isEmpty {
            let s = NSMenuItem(title: "Send to \(link.peers.first ?? "PC")", action: #selector(menuSendToPC), keyEquivalent: "a")
            s.keyEquivalentModifierMask = [.control, .option]
            s.target = self
            menu.addItem(s)
        }

        let auto = NSMenuItem(title: "Switch to this Mac when it plays sound", action: #selector(menuToggleAuto), keyEquivalent: "")
        auto.target = self; auto.state = autoSwitch ? .on : .off
        menu.addItem(auto)

        menu.addItem(.separator())
        let lh = NSMenuItem(title: "Keep AirPods on", action: nil, keyEquivalent: ""); lh.isEnabled = false
        menu.addItem(lh)
        for (v, t) in [("off", "Automatic (last to play)"), ("mac", "This Mac"), ("pc", "PC")] {
            let i = NSMenuItem(title: "    " + t, action: #selector(menuLock(_:)), keyEquivalent: "")
            i.target = self; i.representedObject = v; i.state = lockTo == v ? .on : .off
            menu.addItem(i)
        }

        menu.addItem(.separator())
        menu.addItem(NSMenuItem(title: "Quit SoundBaton", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q"))
    }

    @objc private func menuToggleConnect() { toggleConnect() }
    @objc private func menuSendToPC() { sendToPC() }
    @objc private func menuToggleAuto() { autoSwitch.toggle() }
    @objc private func menuLock(_ i: NSMenuItem) { if let v = i.representedObject as? String { setLock(v) } }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()



// MARK: Diagnostics

/// "Save diagnostics": a zip on the Desktop with the log, SoundBaton's settings (no keys: those live in
/// their own private files) and basic system info, then shows it in Finder.
/// Settings › Uninstall: takes SoundBaton out of Login Items, moves the app to the Trash and, if asked,
/// deletes its settings, PC link keys and log. The AirPods stay paired with the Mac.
@MainActor enum Uninstaller {
    /// Set by the app: unlinks every PC (telling the ones that are connected).
    static var forgetAllPCs: () -> Void = {}

    static func run() {
        let alert = NSAlert()
        alert.messageText = "Uninstall SoundBaton?"
        alert.informativeText = "SoundBaton moves to the Trash and quits. Your AirPods stay paired with this Mac."
        let box = NSButton(checkboxWithTitle: "Also delete my settings and the link to my PC", target: nil, action: nil)
        box.state = .off
        alert.accessoryView = box
        alert.addButton(withTitle: "Uninstall")
        alert.addButton(withTitle: "Cancel")
        alert.buttons[0].hasDestructiveAction = true
        NSApp.activate()
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        let deleteData = box.state == .on
        if deleteData {   // tell the PC to forget this Mac too, so it doesn't keep looking for it
            forgetAllPCs()
            Thread.sleep(forTimeInterval: 1)
        }

        try? SMAppService.mainApp.unregister()
        let app = Bundle.main.bundleURL
        var trashed = true
        do { try FileManager.default.trashItem(at: app, resultingItemURL: nil) }
        catch { trashed = false; Log.write("uninstall: couldn't move the app to the Trash: \(error.localizedDescription)") }
        if deleteData { removeData() } else { Log.write("uninstalled (settings kept)") }
        if !trashed {
            let a = NSAlert()
            a.messageText = "Drag SoundBaton to the Trash"
            a.informativeText = "SoundBaton couldn't move itself to the Trash. Drag it from Applications to the Trash to finish."
            a.runModal()
            NSWorkspace.shared.activateFileViewerSelecting([app])
        }
        exit(0)   // not terminate(): quitting normally would write the log and settings again
    }

    /// Everything SoundBaton keeps for this user, apart from the app itself.
    static func removeData() {
        Log.off = true
        let fm = FileManager.default
        let lib = fm.urls(for: .libraryDirectory, in: .userDomainMask)[0]
        let id = Bundle.main.bundleIdentifier ?? "local.soundbaton.mac"
        for path in ["Application Support/SoundBaton", "Caches/\(id)", "HTTPStorages/\(id)", "Saved Application State/\(id).savedState"] {
            try? fm.removeItem(at: lib.appendingPathComponent(path))
        }
        try? fm.removeItem(at: Log.url)
        try? fm.removeItem(at: Log.oldURL)
        UserDefaults.standard.removePersistentDomain(forName: id)
        UserDefaults.standard.synchronize()
    }
}

enum Diagnostics {
    static func save() {
        let fm = FileManager.default
        let tmp = fm.temporaryDirectory.appendingPathComponent("SoundBaton-diag-\(UUID().uuidString)")
        let f = DateFormatter(); f.locale = Locale(identifier: "en_US_POSIX"); f.calendar = Calendar(identifier: .gregorian)
        f.dateFormat = "yyyy-MM-dd-HHmm"
        let desk = fm.urls(for: .desktopDirectory, in: .userDomainMask)[0]
        let zip = desk.appendingPathComponent("SoundBaton-diagnostics-\(f.string(from: Date())).zip")
        do {
            try fm.createDirectory(at: tmp, withIntermediateDirectories: true)
            try? fm.copyItem(at: Log.url, to: tmp.appendingPathComponent("SoundBaton.log"))
            try? fm.copyItem(at: Log.oldURL, to: tmp.appendingPathComponent("SoundBaton.old.log"))
            if let d = UserDefaults.standard.persistentDomain(forName: Bundle.main.bundleIdentifier ?? "local.soundbaton.mac") {
                let text = d.keys.sorted().map { "\($0) = \(d[$0]!)" }.joined(separator: "\n")
                try text.write(to: tmp.appendingPathComponent("settings.txt"), atomically: true, encoding: .utf8)
            }
            let info = Bundle.main.infoDictionary
            let sys = """
            SoundBaton \(info?["CFBundleShortVersionString"] ?? "?") (\(info?["CFBundleVersion"] ?? "?"))
            macOS \(ProcessInfo.processInfo.operatingSystemVersionString)
            Model \(sysctl("hw.model"))
            """
            try sys.write(to: tmp.appendingPathComponent("system.txt"), atomically: true, encoding: .utf8)
            try? fm.removeItem(at: zip)
            let p = Process()
            p.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
            p.arguments = ["-c", "-k", "--keepParent", tmp.path, zip.path]
            try p.run(); p.waitUntilExit()
            try? fm.removeItem(at: tmp)
            Log.write("diagnostics saved to \(zip.path)")
            NSWorkspace.shared.activateFileViewerSelecting([zip])
        } catch {
            Log.write("diagnostics: \(error)")
            NSSound.beep()
        }
    }

    private static func sysctl(_ name: String) -> String {
        var size = 0
        sysctlbyname(name, nil, &size, nil, 0)
        var buf = [CChar](repeating: 0, count: max(size, 1))
        sysctlbyname(name, &buf, &size, nil, 0)
        return String(cString: buf)
    }
}
