// Which app has just started playing on this Mac, and should the AirPods come here for it?
// Pure logic, so tests/mac can run it. windows/SoundRuns.cs follows the same idea.
import Foundation

/// Follows each app's sound on its own: an app that keeps a sound stream open all day doesn't hide the
/// video you start next to it.
struct SoundRuns {
    struct Run: Equatable {
        let app: String
        var start: Date          // when it started playing
        var last: Date           // last seen playing
        var used = false         // had its chance, or is known to be old: doesn't count any more
    }
    private(set) var runs: [String: Run] = [:]

    /// Silence shorter than this doesn't end a stretch of audio. When the AirPods leave, apps go quiet
    /// for a moment while macOS moves their sound to the speakers; that is NOT "started playing".
    static let gap = 2.0

    /// A message ding isn't "started playing". macOS shows a half-second ding as playing for well over a
    /// second, so chat apps have to keep going longer than that; a call still rings through.
    static let chatNeeds = 4.0
    private static let chat: Set<String> = [
        "slack", "discord", "teams", "msteams", "whatsapp", "telegram", "signal", "messages", "mobilesms", "messenger", "skype", "viber",
        "wechat", "line", "zoom", "webex", "mail", "outlook", "spark", "mimestream", "airmail", "thunderbird", "mattermost", "element",
    ]
    static func isChat(_ app: String) -> Bool {
        // Names ("WhatsApp", with an invisible mark in front; "Microsoft Teams") and bundle ids ("com.tinyspeck.slackmacgap").
        let words = app.lowercased().split { !$0.isLetter && !$0.isNumber }.map(String.init)
        return words.contains { chat.contains($0) || $0.hasPrefix("slack") || $0.hasPrefix("whatsapp") }
    }
    static func needs(_ app: String, usual: Double) -> Double { isChat(app) ? max(chatNeeds, usual) : usual }

    /// The apps playing right now.
    mutating func heard(_ apps: [String], at now: Date) {
        for app in apps {
            if var r = runs[app], now.timeIntervalSince(r.last) <= Self.gap { r.last = now; runs[app] = r }
            else { runs[app] = Run(app: app, start: now, last: now) }
        }
        if runs.count > 60 { runs = runs.filter { now.timeIntervalSince($0.value.last) < 600 } }
    }

    /// Everything playing so far is old news: it doesn't bring the AirPods here.
    mutating func useAll() { for k in runs.keys { runs[k]?.used = true } }
    mutating func use(_ app: String) { runs[app]?.used = true }

    /// The app that most recently started playing after the AirPods left, and has kept going long enough.
    func started(at now: Date, after lost: Date, usual: Double) -> Run? {
        runs.values.filter {
            $0.last == now && !$0.used && $0.start > lost && now.timeIntervalSince($0.start) >= Self.needs($0.app, usual: usual)
        }.max { $0.start < $1.start }
    }

    enum Verdict: Equatable { case take, wait(String), leave(String) }

    /// What to do about an app that started playing, given what the PC says.
    static func verdict(_ run: Run, at now: Date, usual: Double, pcHasThem: Bool, pcPlaying: Bool, pcInCall: Bool, retryAt: Date) -> Verdict {
        if pcHasThem, pcInCall { return .leave("the PC is in a call with the AirPods") }
        // The last try just failed (AirPods in their case, or busy with another device): not again for
        // every new sound straight away. What's still playing when the wait is over gets its turn then.
        // (On the PC they're certainly out of the case, so there's nothing to wait for.)
        if now < retryAt, !pcHasThem { return .wait("the last try failed a moment ago") }
        // Had to wait, and the PC started playing through them meanwhile: last to play wins.
        if now.timeIntervalSince(run.start) > 3 + needs(run.app, usual: usual), pcHasThem, pcPlaying {
            return .leave("it was playing first, and the PC is using the AirPods now")
        }
        return .take
    }
}
