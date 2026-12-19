// SoundBaton window: Liquid Glass design, first-run setup and the PC link prompt.

import SwiftUI
import AppKit

// MARK: - Model shared by the window and the menu bar

struct HeadphoneItem: Identifiable, Hashable { let id: String; let name: String }   // id = Bluetooth address
struct LinkedPC: Identifiable, Hashable { let id: String; let name: String; let online: Bool }

final class Model: ObservableObject {
    @Published var name = "AirPods"
    @Published var paired = false
    @Published var connected = false
    @Published var busy = false
    @Published var left: Int?
    @Published var right: Int?
    @Published var caseLevel: Int?
    @Published var single: Int?
    @Published var batteryFromPC = false          // battery shown is what the PC sees
    @Published var location = "none"              // "mac", "pc" or "none"
    @Published var devices: [HeadphoneItem] = []
    @Published var selected = ""
    @Published var autoSwitch = true
    @Published var openAtLogin = false
    @Published var pauseOnLeave = true
    @Published var callHandoff = true
    @Published var lockTo = "off"
    @Published var pcs: [LinkedPC] = []
    @Published var pairRequest: PairRequest?
    @Published var setupDone = true
    @Published var keysAllowed = false
    @Published var macName = "this Mac"
    @Published var lastEvent = ""
    @Published var setupStep = 0
    @Published var ignoredApps: [String] = []      // apps that never take the AirPods to this Mac
    @Published var lastTrigger = ""                // the app that last took the AirPods to this Mac
    var onIgnoreApps: ([String]) -> Void = { _ in }
    @Published var switchNotices = true            // small notification when the AirPods switch
    var onSwitchNotices: (Bool) -> Void = { _ in }
    @Published var updateStatus = ""
    @Published var autoUpdate = true
    var onAutoUpdate: (Bool) -> Void = { _ in }
    var onCheckUpdates: () -> Void = {}
    @Published var idleRelease = false
    var onIdleRelease: (Bool) -> Void = { _ in }
    @Published var lowBatteryAlert = true
    var onLowBatteryAlert: (Bool) -> Void = { _ in }
    @Published var noticePermission = "checking"   // "on", "own" (macOS refused, own banners), "off", "banners off", "not asked"
    var onFixNotices: () -> Void = {}
    var onCheckNotices: () -> Void = {}
    var onTestNotice: () -> Void = {}
    @Published var linkVia = "auto"                // how the PC link connects: "wifi" or "bluetooth"
    @Published var pcVia = ""                      // what the live link actually uses ("Wi-Fi"/"Bluetooth")
    @Published var page = "overview"              // sidebar selection in the main window

    var onToggleConnect: () -> Void = {}
    var onSendToPC: () -> Void = {}
    @Published var pcLastSeen: Date?               // last time the PC was linked

    /// "since 17:50" / "since yesterday" for an offline PC.
    var pcOfflineSince: String {
        guard let d = pcLastSeen else { return "Offline" }
        let f = DateFormatter()
        f.dateFormat = Calendar.current.isDateInToday(d) ? "HH:mm" : "EEE HH:mm"
        return "Offline since \(f.string(from: d))"
    }
    var onSelect: (String) -> Void = { _ in }
    var onAutoSwitch: (Bool) -> Void = { _ in }
    var onPauseOnLeave: (Bool) -> Void = { _ in }
    var onCallHandoff: (Bool) -> Void = { _ in }
    var onOpenAtLogin: (Bool) -> Void = { _ in }
    var onLock: (String) -> Void = { _ in }
    var onAnswerPair: (Bool) -> Void = { _ in }
    var onForgetPC: (String) -> Void = { _ in }
    var onAllowKeys: () -> Void = {}
    var onFinishSetup: () -> Void = {}
    var onReachedLastSetupStep: () -> Void = {}
    var onRunSetup: () -> Void = {}
    var onLinkVia: (String) -> Void = { _ in }

    var pcName: String { pcs.first(where: \.online)?.name ?? pcs.first?.name ?? "your PC" }
    var pcOnline: Bool { pcs.contains(where: \.online) }
}

// MARK: - Building blocks

/// Blurred, translucent window background (what the glass sits on).
struct WindowBackdrop: NSViewRepresentable {
    func makeNSView(context: Context) -> NSVisualEffectView {
        let v = NSVisualEffectView()
        v.material = .underWindowBackground
        v.blendingMode = .behindWindow
        v.state = .active
        return v
    }
    func updateNSView(_ v: NSVisualEffectView, context: Context) {}
}

extension View {
    /// A Liquid Glass card.
    func glassCard(_ radius: CGFloat = 22, tint: Color? = nil) -> some View {
        padding(16)
            .frame(maxWidth: .infinity, alignment: .leading)
            .glassEffect(tint.map { Glass.regular.tint($0.opacity(0.18)) } ?? .regular,
                         in: RoundedRectangle(cornerRadius: radius, style: .continuous))
    }
}

struct BatteryRing: View {
    let label: String
    let value: Int?
    var body: some View {
        VStack(spacing: 8) {
            ZStack {
                Circle().stroke(Color.primary.opacity(0.12), lineWidth: 6)
                if let v = value, v > 0 {
                    Circle().trim(from: 0, to: CGFloat(v) / 100)
                        .stroke(v <= 10 ? Color.red : v <= 20 ? Color.orange : Color.green,
                                style: StrokeStyle(lineWidth: 6, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                }
                Text(value.map { "\($0)%" } ?? "—").font(.system(size: 14, weight: .semibold, design: .rounded))
            }
            .frame(width: 58, height: 58)
            Text(label).font(.caption).foregroundStyle(.secondary)
        }
        .frame(maxWidth: .infinity)
    }
}

struct SettingRow: View {
    let icon: String
    let title: String
    let hint: String
    let isOn: Bool
    let set: (Bool) -> Void
    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: icon).font(.system(size: 15, weight: .medium)).frame(width: 22).foregroundStyle(.tint)
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                Text(hint).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 12)
            Toggle("", isOn: Binding(get: { isOn }, set: set))
                .toggleStyle(.switch)
                .labelsHidden()
        }
    }
}

struct LockPicker: View {
    @ObservedObject var model: Model
    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Label("Keep AirPods on", systemImage: "lock").font(.headline)
            Picker("", selection: Binding(get: { model.lockTo }, set: { model.onLock($0) })) {
                Text("Automatic").tag("off")
                Text("This Mac").tag("mac")
                Text("PC").tag("pc")
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            Text(model.lockTo == "off" ? "Whichever computer starts playing last gets them."
                 : "They stay on \(model.lockTo == "mac" ? "this Mac" : model.pcName), even if the other one plays. iPhone calls still take them and give them back.")
                .font(.caption).foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}

// MARK: - Main window

struct ContentView: View {
    @ObservedObject var model: Model

    var body: some View {
        ZStack {
            if model.setupDone {
                MainView(model: model)
            } else {
                WindowBackdrop().ignoresSafeArea()
                SetupView(model: model).padding(.top, 28)   // room for the traffic lights
            }
            if let req = model.pairRequest {
                Color.black.opacity(0.25).ignoresSafeArea()
                PairPrompt(model: model, req: req).padding(28)
            }
        }
        .frame(width: model.setupDone ? 860 : 480)
        .animation(.smooth, value: model.pairRequest)
        .animation(.smooth, value: model.setupDone)
    }
}

/// Plain-language status shared by the window and the menu bar.
extension Model {
    var statusText: String {
        !paired ? "Not paired with this Mac" :
        busy ? "Switching…" :
        location == "mac" ? "Connected to this Mac" :
        location == "pc" ? "In use on \(pcName)" : "In the case or with another device"
    }
    var statusColor: Color {
        !paired ? .orange : location == "mac" ? .green : location == "pc" ? .blue : .secondary
    }
    var connectTitle: String {
        busy ? "Working…" : connected ? "Disconnect" : location == "pc" ? "Bring Them to This Mac" : "Connect to This Mac"
    }
    var hasBattery: Bool { left != nil || right != nil || caseLevel != nil || single != nil }
    var lockHint: String {
        lockTo == "off" ? "Whichever computer starts playing last gets them."
            : "They stay on \(lockTo == "mac" ? "this Mac" : pcName), even if the other one plays. iPhone calls still take them and give them back."
    }
}

/// The main window: a floating Liquid Glass sidebar over a soft tinted backdrop, one page at a time on the right.
struct MainView: View {
    @ObservedObject var model: Model
    @Namespace private var ns

    private let pages: [(id: String, title: String, icon: String)] = [
        ("overview", "Overview", "airpods.pro"),
        ("switching", "Switching", "arrow.left.arrow.right"),
        ("pc", "Windows PC", "pc"),
        ("about", "About", "info.circle"),
    ]

    var body: some View {
        ZStack {
            Ambient(location: model.location)
            HStack(spacing: 0) {
                sidebar
                    .frame(width: 208)
                    .padding(10)
                Group {
                    switch model.page {
                    case "switching": SwitchingPage(model: model)
                    case "pc": PCPage(model: model)
                    case "about": AboutPage(model: model)
                    default: OverviewPage(model: model)
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
                .id(model.page)
                .transition(.opacity.combined(with: .offset(y: 8)))
            }
        }
        .ignoresSafeArea()
        .animation(.smooth(duration: 0.3), value: model.page)
    }

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 3) {
            Color.clear.frame(height: 40)                       // the traffic lights sit here, inside the glass
            ForEach(pages, id: \.id) { p in
                let on = model.page == p.id
                Button { model.page = p.id } label: {
                    HStack(spacing: 10) {
                        Image(systemName: p.icon).font(.system(size: 14, weight: .medium))
                            .foregroundStyle(on ? Color.accentColor : .secondary)
                            .frame(width: 20)
                        Text(p.title).font(.system(size: 13, weight: on ? .semibold : .regular))
                        Spacer(minLength: 0)
                    }
                    .padding(.horizontal, 10)
                    .frame(height: 32)
                    .contentShape(Rectangle())
                    .background {
                        if on {
                            RoundedRectangle(cornerRadius: 9, style: .continuous)
                                .fill(Color.primary.opacity(0.09))
                                .matchedGeometryEffect(id: "sel", in: ns)
                        }
                    }
                }
                .buttonStyle(.plain)
                .focusEffectDisabled()
            }
            Spacer(minLength: 12)
            // what's going on, always visible
            HStack(spacing: 10) {
                Image(systemName: "airpods.pro").font(.system(size: 15))
                    .foregroundStyle(model.location == "none" ? Color.secondary : Color.accentColor)
                    .frame(width: 30, height: 30)
                    .background(Circle().fill(Color.primary.opacity(0.07)))
                VStack(alignment: .leading, spacing: 1) {
                    Text(model.name).font(.system(size: 12, weight: .semibold)).lineLimit(1)
                    Text(model.busy ? "Switching…" : model.location == "mac" ? "On this Mac" : model.location == "pc" ? "On \(model.pcName)" : "Not connected")
                        .font(.system(size: 11)).foregroundStyle(.secondary).lineLimit(1)
                }
            }
            .padding(8)
        }
        .padding(8)
        .frame(maxHeight: .infinity, alignment: .top)
        .glassEffect(.regular, in: RoundedRectangle(cornerRadius: 20, style: .continuous))
    }
}

/// Soft colour behind everything, so the glass has something to bend. Shifts with where the AirPods are.
struct Ambient: View {
    let location: String
    var body: some View {
        ZStack {
            Color(nsColor: .windowBackgroundColor)
            RadialGradient(colors: [Color(red: 0.24, green: 0.48, blue: 1).opacity(0.30), .clear],
                           center: UnitPoint(x: location == "pc" ? 0.85 : location == "mac" ? 0.45 : 0.62, y: 0.12),
                           startRadius: 0, endRadius: 420)
            RadialGradient(colors: [Color(red: 0.45, green: 0.35, blue: 1).opacity(0.14), .clear],
                           center: UnitPoint(x: 0.95, y: 1.0), startRadius: 0, endRadius: 380)
        }
        .animation(.smooth(duration: 0.8), value: location)
    }
}

// MARK: Overview

struct OverviewPage: View {
    @ObservedObject var model: Model
    @Namespace private var glassNS

    var body: some View {
        ScrollView {
            VStack(spacing: 20) {
                // hero
                VStack(spacing: 10) {
                    EarbudsArt(size: 160)
                    Text(model.name).font(.system(size: 26, weight: .bold)).lineLimit(1)
                    StatusLabel(text: model.statusText, color: model.statusColor)
                        .padding(.horizontal, 12).padding(.vertical, 6)
                        .glassEffect(.regular, in: Capsule())
                }
                .padding(.top, 6)

                batteries

                // where they are: two glass computers, the AirPods chip morphs between them
                GlassEffectContainer(spacing: 24) {
                    HStack(spacing: 14) {
                        node(id: "mac", icon: "laptopcomputer", name: "This Mac",
                             detail: model.location == "mac" ? "Playing through AirPods" : model.busy ? "Switching…" : "Not in use") {
                            Button(model.connected ? "Disconnect" : "Use Here", action: model.onToggleConnect)
                                .buttonStyle(.glassProminent)
                                .disabled(!model.paired || model.busy)
                        }
                        node(id: "pc", icon: "pc", name: model.pcs.isEmpty ? "Windows PC" : model.pcName,
                             detail: model.pcs.isEmpty ? "Not linked yet" : !model.pcOnline ? model.pcOfflineSince : model.location == "pc" ? "Playing through AirPods" : "Linked") {
                            if model.pcs.isEmpty {
                                Button("Link a PC…") { model.page = "pc" }.buttonStyle(.glass)
                            } else if model.connected && model.pcOnline {
                                Button("Send to PC", action: model.onSendToPC)
                                    .buttonStyle(.glass)
                                    .disabled(model.busy)
                                    .help("Moves the AirPods to \(model.pcName). Shortcut: ⌃⌥A")
                            }
                        }
                        .opacity(!model.pcs.isEmpty && !model.pcOnline ? 0.6 : 1)
                    }
                }
                .animation(.bouncy(duration: 0.55), value: model.location)

                if !model.pcs.isEmpty && !model.pcOnline {
                    HStack(alignment: .top, spacing: 10) {
                        Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
                        VStack(alignment: .leading, spacing: 3) {
                            Text("Can't reach \(model.pcName)").font(.system(size: 13, weight: .semibold))
                            Text("Switching with the PC is paused. Check that the PC is on and awake, SoundBaton is open there (it sits in the system tray), and it's \(model.linkVia == "wifi" ? "on the same Wi-Fi as this Mac" : model.linkVia == "bluetooth" ? "within Bluetooth range" : "on the same Wi-Fi as this Mac or within Bluetooth range").")
                                .font(.system(size: 11.5)).foregroundStyle(.secondary)
                                .fixedSize(horizontal: false, vertical: true)
                        }
                        Spacer(minLength: 0)
                    }
                    .padding(14)
                    .glassEffect(.regular, in: RoundedRectangle(cornerRadius: 18))
                }

                // keep on
                HStack(spacing: 16) {
                    VStack(alignment: .leading, spacing: 3) {
                        Text("Keep AirPods on").font(.system(size: 13, weight: .semibold))
                        Text(model.lockHint).font(.system(size: 11.5)).foregroundStyle(.secondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    Spacer(minLength: 0)
                    Picker("Keep AirPods on", selection: Binding(get: { model.lockTo }, set: { model.onLock($0) })) {
                        Text("Automatic").tag("off")
                        Text("This Mac").tag("mac")
                        Text("PC").tag("pc")
                    }
                    .pickerStyle(.segmented).labelsHidden().fixedSize()
                }
                .padding(16)
                .glassEffect(.regular, in: RoundedRectangle(cornerRadius: 18, style: .continuous))
            }
            .padding(.horizontal, 26)
            .padding(.top, 22)
            .padding(.bottom, 26)
        }
        .scrollIndicators(.never)
    }

    private func node<A: View>(id: String, icon: String, name: String, detail: String, @ViewBuilder actions: () -> A) -> some View {
        let here = model.location == id
        return VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .top) {
                Image(systemName: icon).font(.system(size: 24, weight: .regular))
                    .foregroundStyle(here ? Color.accentColor : .primary)
                    .frame(height: 30)
                Spacer()
                if here {
                    Label("AirPods", systemImage: "airpods")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(.white)
                        .padding(.horizontal, 9).padding(.vertical, 5)
                        .glassEffect(.regular.tint(.accentColor).interactive(), in: Capsule())
                        .glassEffectID("buds", in: glassNS)
                }
            }
            Spacer(minLength: 12)
            Text(name).font(.system(size: 14, weight: .semibold)).lineLimit(1)
            Text(detail).font(.system(size: 12)).foregroundStyle(here ? Color.accentColor : .secondary).lineLimit(1)
            HStack { actions(); Spacer(minLength: 0) }
                .frame(height: 30)
                .padding(.top, 10)
        }
        .padding(16)
        .frame(maxWidth: .infinity, minHeight: 150, alignment: .topLeading)
        .glassEffect(here ? .regular.tint(Color.accentColor.opacity(0.16)) : .regular,
                     in: RoundedRectangle(cornerRadius: 20, style: .continuous))
    }

    @ViewBuilder private var batteries: some View {
        if model.hasBattery {
            VStack(spacing: 6) {
                GlassEffectContainer(spacing: 10) {
                    HStack(spacing: 10) {
                        if let s = model.single, model.left == nil, model.right == nil {
                            BatteryPill(symbol: "airpods", label: "Battery", value: s)
                        } else {
                            BatteryPill(symbol: "airpodpro.left", label: "Left", value: model.left)
                            BatteryPill(symbol: "airpodpro.right", label: "Right", value: model.right)
                            BatteryPill(symbol: "airpodspro.chargingcase.wireless", label: "Case", value: model.caseLevel)
                        }
                    }
                }
                if model.batteryFromPC {
                    Text("Not connected to this Mac · as seen by \(model.pcName)").font(.caption2).foregroundStyle(.tertiary)
                }
            }
        } else if !model.paired {
            Label("Pair your AirPods in System Settings › Bluetooth", systemImage: "exclamationmark.circle")
                .font(.system(size: 12)).foregroundStyle(.secondary)
                .padding(.horizontal, 14).padding(.vertical, 8)
                .glassEffect(.regular, in: Capsule())
        }
    }
}

/// One battery: a small ring around the part's symbol, then the percentage. A glass capsule.
struct BatteryPill: View {
    let symbol: String
    let label: String
    let value: Int?
    var body: some View {
        HStack(spacing: 10) {
            ZStack {
                Circle().stroke(Color.primary.opacity(0.12), lineWidth: 3)
                if let v = value, v > 0 {
                    Circle().trim(from: 0, to: CGFloat(v) / 100)
                        .stroke(color, style: StrokeStyle(lineWidth: 3, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                }
                Image(systemName: symbol).font(.system(size: 13)).foregroundStyle(.secondary)
            }
            .frame(width: 34, height: 34)
            VStack(alignment: .leading, spacing: 0) {
                Text(value.map { "\($0)%" } ?? "—")
                    .font(.system(size: 17, weight: .semibold, design: .rounded)).monospacedDigit()
                Text(label).font(.system(size: 11)).foregroundStyle(.secondary)
            }
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 12).padding(.vertical, 10)
        .frame(maxWidth: .infinity)
        .glassEffect(.regular, in: Capsule())
        .animation(.smooth, value: value)
    }
    private var color: Color {
        guard let v = value else { return .secondary }
        return v <= 10 ? .red : v <= 20 ? .orange : .green
    }
}

extension View {
    /// Large page title above a grouped Form, lined up with the Form's section headers.
    func pageTitle(_ title: String) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            Text(title).font(.system(size: 22, weight: .bold))
                .padding(.leading, 30).padding(.top, 30).padding(.bottom, -4)
                .accessibilityAddTraits(.isHeader)
            // Clipped, so rows scrolled up go under the title's edge instead of over the title.
            self.clipped()
        }
    }
}

// MARK: Switching

struct SwitchingPage: View {
    @ObservedObject var model: Model
    var body: some View {
        Form {
            Section {
                Toggle(isOn: Binding(get: { model.autoSwitch }, set: model.onAutoSwitch)) {
                    Text("Switch to this Mac when it plays sound")
                    Text("Takes the AirPods back from your PC, like iPhone and Mac do")
                }
                Toggle(isOn: Binding(get: { model.pauseOnLeave }, set: model.onPauseOnLeave)) {
                    Text("Pause when the AirPods switch away")
                    Text("So the Mac doesn't carry on through its speakers")
                }
                Toggle(isOn: Binding(get: { model.callHandoff }, set: model.onCallHandoff)) {
                    Text("Give AirPods to iPhone calls")
                    Text("Takes them from the PC when your iPhone rings, then gives them back")
                }
                Toggle(isOn: Binding(get: { model.idleRelease }, set: model.onIdleRelease)) {
                    Text("Release after 5 minutes of silence")
                    Text("Makes it easy for your PC or iPhone to take them")
                }
                Toggle(isOn: Binding(get: { model.lowBatteryAlert }, set: model.onLowBatteryAlert)) {
                    Text("Low battery notice")
                    Text("When an AirPod drops to 10%")
                }
                Toggle(isOn: Binding(get: { model.switchNotices }, set: model.onSwitchNotices)) {
                    Text("Switch notices")
                    Text("A small notification when the AirPods switch, can't, or your PC is using them")
                }
                if ["off", "banners off", "not asked"].contains(model.noticePermission) {
                    LabeledContent {
                        Button(model.noticePermission == "not asked" ? "Allow" : "Open Settings") { model.onFixNotices() }
                    } label: {
                        Label(model.noticePermission == "banners off" ? "Notification banners are off" : "Notifications are off for SoundBaton", systemImage: "bell.slash")
                            .foregroundStyle(.orange)
                        Text("Turn on Allow notifications for SoundBaton, or these notices won't show")
                    }
                } else {
                    LabeledContent {
                        Button("Send a test") { model.onTestNotice() }
                    } label: {
                        Text("Notifications")
                        if model.noticePermission == "own" { Text("Shown as SoundBaton banners at the top right of the screen") }
                    }
                }
            } header: {
                Text("Automatic switching")
            }
            Section {
                ForEach(model.ignoredApps, id: \.self) { app in
                    LabeledContent(AppNames.display(app)) {
                        Button("Remove") { model.onIgnoreApps(model.ignoredApps.filter { $0 != app }) }
                    }
                }
                if !model.lastTrigger.isEmpty, !model.ignoredApps.contains(model.lastTrigger) {
                    LabeledContent {
                        Button("Ignore") { model.onIgnoreApps(model.ignoredApps + [model.lastTrigger]) }
                    } label: {
                        Text(AppNames.display(model.lastTrigger))
                        Text("Last app that took the AirPods to this Mac")
                    }
                }
                if model.ignoredApps.isEmpty && model.lastTrigger.isEmpty {
                    Text("None").foregroundStyle(.secondary)
                }
            } header: {
                Text("Ignored apps")
            } footer: {
                Text("Sound from these apps never takes the AirPods to this Mac. Emulators and virtual machines are always ignored, since they keep a silent sound stream open.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Section {
                Picker("AirPods", selection: Binding(get: { model.selected }, set: { model.onSelect($0) })) {
                    ForEach(model.devices) { Text($0.name).tag($0.id) }
                    if model.devices.isEmpty { Text("None paired").tag("") }
                }
            } header: {
                Text("Headphones")
            } footer: {
                Text("SoundBaton is made for AirPods only: every generation, including AirPods Pro and AirPods Max. Beats and other headphones aren't supported.").font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
        .scrollContentBackground(.hidden)
        .pageTitle("Switching")
        // Pick up a change made in System Settings when the window comes back.
        .onAppear { model.onCheckNotices() }
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.didBecomeKeyNotification)) { _ in model.onCheckNotices() }
    }
}

// MARK: Windows PC

struct PCPage: View {
    @ObservedObject var model: Model
    var body: some View {
        Form {
            if model.pcs.isEmpty {
                Section {
                    VStack(alignment: .leading, spacing: 8) {
                        Label("No PC linked yet", systemImage: "pc").font(.headline)
                        Text("Open SoundBaton on your Windows PC, on the same Wi-Fi (or nearby, with Bluetooth chosen below), and choose Link to Mac. A code appears on both; confirm it here.")
                            .foregroundStyle(.secondary)
                    }
                    .padding(.vertical, 4)
                }
            } else {
                Section("Linked") {
                    ForEach(model.pcs) { pc in
                        HStack(spacing: 12) {
                            Image(systemName: "pc").font(.title2).foregroundStyle(.secondary).frame(width: 30)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(pc.name)
                                HStack(spacing: 5) {
                                    Circle().fill(pc.online ? Color.green : Color.secondary).frame(width: 6, height: 6)
                                    Text(pc.online ? (model.pcVia.isEmpty ? "Connected" : "Connected over \(model.pcVia)") : model.pcOfflineSince)
                                        .font(.caption).foregroundStyle(.secondary)
                                }
                            }
                            Spacer()
                            Button("Unlink") { model.onForgetPC(pc.id) }
                        }
                        .padding(.vertical, 2)
                    }
                }
            }
            Section {
                Picker("Connect over", selection: Binding(get: { model.linkVia }, set: { model.onLinkVia($0) })) {
                    Text("Automatic").tag("auto")
                    Label("Wi-Fi", systemImage: "wifi").tag("wifi")
                    Label("Bluetooth", systemImage: "dot.radiowaves.left.and.right").tag("bluetooth")
                }
                .pickerStyle(.segmented)
            } footer: {
                Text(model.linkVia == "auto"
                     ? "Uses Bluetooth, or your network when Bluetooth can't reach. Nothing to set up."
                     : model.linkVia == "wifi"
                     ? "Both computers need to be on the same network."
                     : "Works with no Wi-Fi at all. The computers talk directly, so keep them within Bluetooth range of each other (they already are when they share AirPods).")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Section {
                LabeledContent("Battery") { Text("Shared both ways").foregroundStyle(.secondary) }
                LabeledContent("Keep AirPods on") { Text("Shared both ways").foregroundStyle(.secondary) }
                LabeledContent("iPhone calls") { Text("Mac tells the PC").foregroundStyle(.secondary) }
            } header: {
                Text("What the link does")
            } footer: {
                Text("Only PCs you approve can talk to SoundBaton, and every message is encrypted, so nothing else on your network can control it.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
        .scrollContentBackground(.hidden)
        .pageTitle("Windows PC")
    }
}

// MARK: About

struct AboutPage: View {
    @ObservedObject var model: Model
    private var version: String {
        let v = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? ""
        let b = Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? ""
        return b.isEmpty || b == "0" ? v : "\(v) (build \(b))"
    }
    var body: some View {
        Form {
            Section {
                HStack(spacing: 14) {
                    Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 64, height: 64)
                    VStack(alignment: .leading, spacing: 2) {
                        Text("SoundBaton").font(.title2.weight(.semibold))
                        Text("Version \(version) · A CodeHorizon product").foregroundStyle(.secondary)
                        Text("Your AirPods, shared between this Mac and your PC.").font(.callout).foregroundStyle(.secondary)
                    }
                }
                .padding(.vertical, 6)
            }
            Section {
                Toggle(isOn: Binding(get: { model.autoUpdate && Updater.enabled }, set: model.onAutoUpdate)) {
                    Text("Install updates automatically")
                    Text("Only releases signed by SoundBaton. It waits until you're not listening.")
                }
                .disabled(!Updater.enabled)
                LabeledContent {
                    Button("Check Now", action: model.onCheckUpdates).disabled(!Updater.enabled)
                } label: {
                    Text("Check for updates")
                    Text(model.updateStatus)
                }
            } header: {
                Text("Updates")
            }
            Section {
                Toggle("Open at login", isOn: Binding(get: { model.openAtLogin }, set: model.onOpenAtLogin))
                LabeledContent("Setup guide") { Button("Show…") { model.onRunSetup() } }
                LabeledContent("Activity log") { Button("Open") { NSWorkspace.shared.open(Log.url) } }
                LabeledContent("Diagnostics") {
                    Button("Save to Desktop") { Diagnostics.save() }
                        .help("A zip with the log, settings and system info, for a bug report. No keys or passwords.")
                }
            }
            Section {
                Button(role: .destructive) { NSApp.terminate(nil) } label: { Text("Quit SoundBaton").foregroundStyle(.red) }
                Button("Uninstall SoundBaton…") { Uninstaller.run() }
                    .help("Moves SoundBaton to the Trash. You choose whether to delete its settings and the link to your PC too.")
            } footer: {
                Text("Closing this window keeps SoundBaton running in the menu bar.").font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
        .scrollContentBackground(.hidden)
        .pageTitle("About")
    }
}

struct StatusLabel: View {
    let text: String
    let color: Color
    var body: some View {
        HStack(spacing: 6) {
            Circle().fill(color).frame(width: 7, height: 7)
            Text(text).font(.callout).foregroundStyle(.secondary)
        }
    }
}

/// Left / Right / Case, each a thin ring around a small symbol, like Apple's battery widget.
struct BatteryRow: View {
    @ObservedObject var model: Model
    var size: CGFloat = 46
    var body: some View {
        HStack(spacing: size * 0.6) {
            if let s = model.single, model.left == nil, model.right == nil {
                BatteryGauge(symbol: "airpods", label: "Battery", value: s, size: size)
            } else {
                BatteryGauge(symbol: "airpodpro.left", label: "Left", value: model.left, size: size)
                BatteryGauge(symbol: "airpodpro.right", label: "Right", value: model.right, size: size)
                BatteryGauge(symbol: "airpodspro.chargingcase.wireless", label: "Case", value: model.caseLevel, size: size)
            }
        }
    }
}

struct BatteryGauge: View {
    let symbol: String
    let label: String
    let value: Int?
    var size: CGFloat = 46
    var body: some View {
        VStack(spacing: 5) {
            ZStack {
                Circle().stroke(Color.primary.opacity(0.1), lineWidth: 3.5)
                if let v = value, v > 0 {
                    Circle().trim(from: 0, to: CGFloat(v) / 100)
                        .stroke(color, style: StrokeStyle(lineWidth: 3.5, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                }
                Image(systemName: symbol).font(.system(size: size * 0.36)).foregroundStyle(.secondary)
            }
            .frame(width: size, height: size)
            Text(value.map { "\($0)%" } ?? "—")
                .font(.system(size: size * 0.3, weight: .semibold, design: .rounded)).monospacedDigit()
            Text(label).font(.caption2).foregroundStyle(.secondary)
        }
    }
    private var color: Color {
        guard let v = value else { return .secondary }
        return v <= 10 ? .red : v <= 20 ? .orange : .green
    }
}

// MARK: - PC link prompt

struct PairPrompt: View {
    @ObservedObject var model: Model
    let req: PairRequest
    var body: some View {
        VStack(spacing: 16) {
            Image(systemName: "link.circle.fill").font(.system(size: 44)).foregroundStyle(.tint)
            Text("Link “\(req.pcName)”?").font(.title2.weight(.semibold))
            Text("Check that your PC shows this code. Only link if it matches.")
                .font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center)
            Text(String(req.code.prefix(3)) + " " + String(req.code.suffix(3)))
                .font(.system(size: 40, weight: .bold, design: .monospaced))
                .padding(.vertical, 4)
            HStack(spacing: 12) {
                Button { model.onAnswerPair(false) } label: { Text("Don't Link").frame(maxWidth: .infinity) }
                    .buttonStyle(.glass).controlSize(.large)
                Button { model.onAnswerPair(true) } label: { Text("Link").frame(maxWidth: .infinity) }
                    .buttonStyle(.glassProminent).controlSize(.large)
                    .keyboardShortcut(.defaultAction)
            }
        }
        .padding(24)
        .frame(maxWidth: 380)
        .glassEffect(.regular, in: RoundedRectangle(cornerRadius: 28, style: .continuous))
        .transition(.scale(scale: 0.9).combined(with: .opacity))
    }
}

// MARK: - First-run setup

struct SetupView: View {
    @ObservedObject var model: Model
    private let steps = 5
    private var step: Int { model.setupStep }

    var body: some View {
        VStack(spacing: 0) {
            Group {
                switch step {
                case 0: welcome
                case 1: airpods
                case 2: permissions
                case 3: linkPC
                default: done
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .padding(24)
            .transition(.asymmetric(insertion: .move(edge: .trailing).combined(with: .opacity),
                                    removal: .move(edge: .leading).combined(with: .opacity)))

            HStack {
                if step > 0 {
                    Button("Back") { withAnimation(.smooth) { model.setupStep -= 1 } }.buttonStyle(.glass)
                } else {
                    Button("Skip setup") { model.onFinishSetup() }.buttonStyle(.glass)
                }
                Spacer()
                HStack(spacing: 6) {
                    ForEach(0..<steps, id: \.self) { i in
                        Capsule().fill(i == step ? Color.accentColor : Color.primary.opacity(0.2))
                            .frame(width: i == step ? 18 : 6, height: 6)
                    }
                }
                Spacer()
                Button(step == steps - 1 ? "Finish" : step == 3 && model.pcs.isEmpty ? "Skip for now" : "Continue") {
                    if step == steps - 1 { model.onFinishSetup() } else {
                        withAnimation(.smooth) { model.setupStep += 1 }
                        if model.setupStep == steps - 1 { model.onReachedLastSetupStep() }
                    }
                }
                .buttonStyle(.glassProminent)
                .disabled(step == 1 && model.devices.isEmpty)
            }
            .padding(20)
        }
        .frame(height: 600)
    }

    private func page<C: View>(_ icon: String, _ title: String, _ subtitle: String, @ViewBuilder content: () -> C) -> some View {
        VStack(spacing: 18) {
            Image(systemName: icon)
                .font(.system(size: 44, weight: .light))
                .symbolRenderingMode(.hierarchical)
                .frame(width: 92, height: 92)
                .glassEffect(.regular, in: Circle())
            Text(title).font(.largeTitle.weight(.bold)).multilineTextAlignment(.center)
            Text(subtitle).font(.title3).foregroundStyle(.secondary).multilineTextAlignment(.center)
                .fixedSize(horizontal: false, vertical: true)
            content()
            Spacer(minLength: 0)
        }
    }

    private func bullet(_ icon: String, _ title: String, _ text: String) -> some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: icon).font(.title3).foregroundStyle(.tint).frame(width: 28)
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.headline)
                Text(text).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
        }
    }

    private var welcome: some View {
        page("airpods.pro", "Welcome to SoundBaton", "Your AirPods, shared smoothly between this Mac and your Windows PC.") {
            VStack(alignment: .leading, spacing: 14) {
                bullet("arrow.left.arrow.right", "Automatic switching", "Whichever computer starts playing gets the AirPods, like iPhone ↔ Mac.")
                bullet("phone.arrow.down.left", "iPhone calls come first", "When your iPhone rings, the AirPods come to you, then go back and resume.")
                bullet("lock", "Lock when you want", "Keep them on one computer, no matter what the other plays.")
            }
            .glassCard()
        }
    }

    private var airpods: some View {
        page("checklist", "Choose your AirPods", "Pick the AirPods paired with this Mac. SoundBaton is made for AirPods only: every generation, including AirPods Pro and AirPods Max. Beats and other headphones aren't supported.") {
            VStack(alignment: .leading, spacing: 12) {
                if model.devices.isEmpty {
                    Text("No headphones are paired with this Mac yet. Open the AirPods case next to the Mac and pair them in System Settings › Bluetooth.")
                        .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    Button("Open Bluetooth Settings") {
                        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.BluetoothSettings")!)
                    }.buttonStyle(.glass)
                } else {
                    Picker("Headphones", selection: Binding(get: { model.selected }, set: { model.onSelect($0) })) {
                        ForEach(model.devices) { Text($0.name).tag($0.id) }
                    }
                    Text("They also need to be paired with your PC (Windows Settings › Bluetooth & devices).")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            .glassCard()
        }
    }

    private var permissions: some View {
        page("hand.raised", "Permissions", "macOS will ask for these the first time. Click Allow.") {
            VStack(alignment: .leading, spacing: 14) {
                bullet("dot.radiowaves.left.and.right", "Bluetooth", "To connect and disconnect your AirPods.")
                bullet("network", "Local Network", "To talk to SoundBaton on your PC, only over your home network.")
                HStack(alignment: .top) {
                    bullet("keyboard", "Accessibility (optional)", "Lets SoundBaton press Play/Pause for apps that don't support pausing directly.")
                    Spacer()
                    if model.keysAllowed {
                        Image(systemName: "checkmark.circle.fill").foregroundStyle(.green).font(.title3)
                    } else {
                        Button("Allow") { model.onAllowKeys() }.buttonStyle(.glass)
                    }
                }
            }
            .glassCard()
        }
    }

    private var linkPC: some View {
        page("pc", "Link your PC", "So the two computers can hand the AirPods to each other, and for iPhone calls.") {
            VStack(alignment: .leading, spacing: 12) {
                bullet("1.circle", "Install SoundBaton on your PC", "Get SoundBaton-Setup.exe from soundbaton.com and run it on the PC. Keep the PC near this Mac (Bluetooth), or on the same Wi-Fi.")
                bullet("2.circle", "Follow its setup to \"Link your Mac\"", "It finds this Mac by itself (\(model.macName)). Keep this window open.")
                bullet("3.circle", "Confirm the code here", "Both screens show the same 6 digits. Click Link.")
                Divider()
                if let pc = model.pcs.first {
                    Label("Linked with \(pc.name)", systemImage: "checkmark.circle.fill").foregroundStyle(.green).font(.headline)
                } else {
                    HStack(spacing: 10) {
                        ProgressView().controlSize(.small)
                        Text("Waiting for your PC…").foregroundStyle(.secondary)
                    }
                }
            }
            .glassCard()
        }
    }

    private var done: some View {
        page("checkmark.seal", "You're all set", "SoundBaton lives in the menu bar. Click its icon any time.") {
            VStack(alignment: .leading, spacing: 14) {
                SettingRow(icon: "power", title: "Open at login", hint: "Recommended, so switching always works",
                           isOn: model.openAtLogin, set: model.onOpenAtLogin)
                bullet("play.circle", "Try it", "Play something here while the AirPods are on your PC. They'll come over.")
            }
            .glassCard()
        }
    }
}

// MARK: - Art, location strip, battery pills

/// The earbuds picture shipped in the app (falls back to the SF Symbol).
struct EarbudsArt: View {
    var size: CGFloat = 120
    static let image: NSImage? = Bundle.main.image(forResource: "earbuds")
    var body: some View {
        if let img = Self.image {
            Image(nsImage: img).resizable().interpolation(.high).scaledToFit()
                .frame(width: size, height: size * 0.74)
                .shadow(color: .black.opacity(0.18), radius: size * 0.05, y: size * 0.03)
        } else {
            Image(systemName: "airpods.pro").font(.system(size: size * 0.5, weight: .light))
                .symbolRenderingMode(.hierarchical)
                .frame(width: size, height: size)
        }
    }
}

/// "This Mac ——(AirPods)—— PC": where the AirPods are right now.
struct LocationStrip: View {
    let location: String          // "mac", "pc" or "none"
    let pcName: String
    var pcOnline = true
    var compact = false

    private var node: CGFloat { compact ? 34 : 40 }

    var body: some View {
        HStack(alignment: .top, spacing: 0) {
            end("laptopcomputer", "This Mac", active: location == "mac")
            GeometryReader { g in
                let w = g.size.width
                let x: CGFloat = location == "mac" ? 12 : location == "pc" ? w - 12 : w / 2
                ZStack(alignment: .leading) {
                    Capsule().fill(Color.primary.opacity(0.12)).frame(height: 2)
                    if location != "none" {
                        Capsule().fill(Color.accentColor)
                            .frame(width: location == "mac" ? x : w - x, height: 2)
                            .offset(x: location == "mac" ? 0 : x)
                    }
                    Image(systemName: "airpods")
                        .font(.system(size: compact ? 10 : 11, weight: .semibold))
                        .foregroundStyle(location == "none" ? Color.secondary : Color.white)
                        .frame(width: compact ? 22 : 24, height: compact ? 22 : 24)
                        .background(Circle().fill(location == "none" ? Color.primary.opacity(0.1) : Color.accentColor))
                        .position(x: x, y: g.size.height / 2)
                }
                .frame(height: g.size.height)
            }
            .frame(height: node)
            .padding(.horizontal, 4)
            end("pc", pcOnline ? pcName : "\(pcName)\nOffline", active: location == "pc")
                .opacity(pcOnline ? 1 : 0.55)
        }
        .animation(.spring(response: 0.45, dampingFraction: 0.85), value: location)
    }

    private func end(_ icon: String, _ label: String, active: Bool) -> some View {
        VStack(spacing: 5) {
            Image(systemName: icon)
                .font(.system(size: compact ? 14 : 16))
                .foregroundStyle(active ? Color.white : Color.primary)
                .frame(width: node, height: node)
                .background(Circle().fill(active ? Color.accentColor : Color.primary.opacity(0.08)))
            Text(label).font(.caption2).lineLimit(2).multilineTextAlignment(.center)
                .fixedSize(horizontal: false, vertical: true)
                .foregroundStyle(active ? .primary : .secondary)
        }
        .frame(width: compact ? 80 : 104)
    }
}

// MARK: - Menu bar popover

struct MenuBarView: View {
    @ObservedObject var model: Model
    var openWindow: () -> Void = {}

    var body: some View {
        VStack(spacing: 14) {
            HStack(spacing: 12) {
                EarbudsArt(size: 52)
                VStack(alignment: .leading, spacing: 3) {
                    Text(model.name).font(.headline).lineLimit(1)
                    StatusLabel(text: model.statusText, color: model.statusColor)
                }
                Spacer(minLength: 0)
            }
            if model.hasBattery {
                BatteryRow(model: model, size: 38)
            }
            LocationStrip(location: model.location, pcName: model.pcName, pcOnline: model.pcOnline, compact: true)

            Button(action: model.onToggleConnect) {
                Text(model.connectTitle).frame(maxWidth: .infinity)
            }
            .buttonStyle(.glassProminent)
            .controlSize(.large)
            .disabled(!model.paired || model.busy)

            VStack(alignment: .leading, spacing: 6) {
                Text("Keep AirPods on").font(.caption).foregroundStyle(.secondary)
                Picker("", selection: Binding(get: { model.lockTo }, set: { model.onLock($0) })) {
                    Text("Automatic").tag("off")
                    Text("This Mac").tag("mac")
                    Text("PC").tag("pc")
                }
                .pickerStyle(.segmented)
                .labelsHidden()
            }

            Divider()
            HStack {
                Button("SoundBaton Settings…", action: openWindow).buttonStyle(.borderless)
                Spacer()
                Button("Quit") { NSApp.terminate(nil) }.buttonStyle(.borderless).foregroundStyle(.secondary)
            }
            .font(.callout)
        }
        .padding(16)
        .frame(width: 300)
    }
}

// MARK: - SoundBaton's own banner

/// A notification-style banner at the top right, for when macOS won't let SoundBaton use
/// Notification Center (it does that for apps that aren't signed with an Apple developer ID).
/// Click it to open SoundBaton; it goes away by itself after a few seconds.
@MainActor
final class Banner {
    static let shared = Banner()
    private var panel: NSPanel?
    private var hideWork: DispatchWorkItem?
    var onClick: () -> Void = {}

    func show(_ text: String, icon: NSImage) {
        let view = BannerView(text: text, icon: icon, onClick: { [weak self] in self?.hide(); self?.onClick() },
                              onClose: { [weak self] in self?.hide() })
        let host = NSHostingView(rootView: view)
        host.frame.size = host.fittingSize
        let p = panel ?? makePanel()
        p.contentView = host
        let size = NSSize(width: 360, height: max(60, host.fittingSize.height))
        guard let screen = NSScreen.main else { return }
        let vf = screen.visibleFrame
        let end = NSRect(x: vf.maxX - size.width - 12, y: vf.maxY - size.height - 10, width: size.width, height: size.height)
        if !p.isVisible {
            p.setFrame(end.offsetBy(dx: 30, dy: 0), display: false)
            p.alphaValue = 0
            p.orderFrontRegardless()
        }
        NSAnimationContext.runAnimationGroup { c in
            c.duration = 0.25
            p.animator().setFrame(end, display: true)
            p.animator().alphaValue = 1
        }
        hideWork?.cancel()
        let w = DispatchWorkItem { [weak self] in self?.hide() }
        hideWork = w
        DispatchQueue.main.asyncAfter(deadline: .now() + 6, execute: w)
    }

    func hide() {
        hideWork?.cancel()
        guard let p = panel, p.isVisible else { return }
        NSAnimationContext.runAnimationGroup({ c in
            c.duration = 0.2
            p.animator().alphaValue = 0
        }, completionHandler: { p.orderOut(nil) })
    }

    private func makePanel() -> NSPanel {
        let p = NSPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        p.level = .statusBar
        p.isOpaque = false
        p.backgroundColor = .clear
        p.hasShadow = true
        p.hidesOnDeactivate = false
        p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        panel = p
        return p
    }
}

private struct BannerView: View {
    let text: String
    let icon: NSImage
    let onClick: () -> Void
    let onClose: () -> Void

    var body: some View {
        HStack(alignment: .top, spacing: 10) {
            Image(nsImage: icon).resizable().frame(width: 32, height: 32)
            VStack(alignment: .leading, spacing: 2) {
                Text("SoundBaton").font(.system(size: 13, weight: .semibold))
                Text(text).font(.system(size: 13)).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 14).padding(.vertical, 12)
        .frame(width: 360, alignment: .leading)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 18, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 18, style: .continuous).strokeBorder(.primary.opacity(0.08)))
        .overlay(alignment: .topTrailing) {
            Button(action: onClose) {
                Image(systemName: "xmark").font(.system(size: 9, weight: .bold)).foregroundStyle(.secondary)
                    .frame(width: 18, height: 18).contentShape(Rectangle())
            }
            .buttonStyle(.plain).padding(8)
            .accessibilityLabel("Close")
        }
        .contentShape(Rectangle())
        .onTapGesture(perform: onClick)
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(.isButton)
    }
}

// MARK: - App names

/// The name people know an app by: "com.google.Chrome.helper" -> "Google Chrome".
enum AppNames {
    private static var cache: [String: String] = [:]

    static func display(_ id: String) -> String {
        if let n = cache[id] { return n }
        let n = lookUp(id)
        cache[id] = n
        return n
    }

    private static func lookUp(_ id: String) -> String {
        guard id.contains(".") else { return id }   // already a plain name
        var parts = id.split(separator: ".").map(String.init)
        // Helper processes (Chrome, Electron apps) are named after their app plus ".helper" etc.
        if let i = parts.firstIndex(where: { $0.lowercased().contains("helper") }), i >= 2 { parts = Array(parts[..<i]) }
        while parts.count >= 2 {
            let candidate = parts.joined(separator: ".")
            if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: candidate) {
                return FileManager.default.displayName(atPath: url.path).replacingOccurrences(of: ".app", with: "")
            }
            parts.removeLast()
        }
        // WebKit's audio process plays for Safari (and other apps' web views).
        if id.hasPrefix("com.apple.WebKit") { return "Safari" }
        // Not installed here: guess from the id, skipping generic endings ("com.spotify.client").
        let generic: Set<String> = ["client", "app", "desktop", "mac", "macos", "osx", "player", "gpu", "renderer"]
        let words = id.split(separator: ".").map(String.init).dropFirst()
        let word = words.last(where: { !generic.contains($0.lowercased()) }) ?? words.last ?? id
        return word.prefix(1).uppercased() + word.dropFirst()
    }
}
