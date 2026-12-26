// When does sound on this Mac bring the AirPods here? Everyday situations, on a pretend clock that
// ticks every half second like the app's.
import Foundation

func runSoundRunsTests() {
    let t0 = Date(timeIntervalSince1970: 1_800_000_000)
    let usual = 0.25

    /// Plays the timeline and returns (app, second) for each time the AirPods would be taken.
    func play(_ seconds: Double, lost: Double = -1, pc: @escaping (Double) -> (has: Bool, playing: Bool, call: Bool) = { _ in (false, false, false) },
              retryAt: Double = -1, _ apps: @escaping (Double) -> [String]) -> [(String, Double)] {
        var runs = SoundRuns(), taken: [(String, Double)] = []
        var t = 0.0
        while t <= seconds {
            let now = t0.addingTimeInterval(t)
            runs.heard(apps(t), at: now)
            if let r = runs.started(at: now, after: t0.addingTimeInterval(lost), usual: usual) {
                let p = pc(t)
                switch SoundRuns.verdict(r, at: now, usual: usual, pcHasThem: p.has, pcPlaying: p.playing, pcInCall: p.call, retryAt: t0.addingTimeInterval(retryAt)) {
                case .take: runs.useAll(); taken.append((r.app, t))
                case .leave: runs.use(r.app)
                case .wait: break
                }
            }
            t += 0.5
        }
        return taken
    }
    func one(_ r: [(String, Double)], _ app: String, by: Double) -> Bool { r.count == 1 && r[0].0 == app && r[0].1 <= by }

    check(one(play(60) { t in t >= 5 ? ["Google Chrome"] : [] }, "Google Chrome", by: 5.5), "sound: a video brings them within half a second")
    for app in ["\u{200E}WhatsApp", "Slack", "Microsoft Teams", "com.tinyspeck.slackmacgap", "net.whatsapp.WhatsApp", "Messages", "Mail", "Discord"] {
        check(play(60) { t in t >= 5 && t < 6.5 ? [app] : [] }.isEmpty, "sound: a \(app) ding doesn't")
    }
    check(play(60) { t in t >= 5 && t < 8.5 ? ["Slack"] : [] }.isEmpty, "sound: nor a few in a row")
    check(one(play(60) { t in t >= 5 ? ["\u{200E}WhatsApp"] : [] }, "\u{200E}WhatsApp", by: 9), "sound: a WhatsApp call rings through")
    check(one(play(60) { t in t >= 5 ? ["Phone"] : [] }, "Phone", by: 5.5), "sound: the Phone app ringing brings them at once")
    check(!SoundRuns.isChat("com.google.Chrome.helper") && !SoundRuns.isChat("Music") && !SoundRuns.isChat("Online Radio") && !SoundRuns.isChat("Phone"), "sound: a browser, music and the phone aren't chat apps")
    check(one(play(120, lost: 10) { t in t >= 60 ? ["Zoom Player", "Music"] : ["Zoom Player"] }, "Music", by: 60.5),
          "sound: an app that plays all day doesn't hide the music you start next to it")
    check(play(120, lost: 10) { _ in ["Music"] }.isEmpty, "sound: what was playing when they left doesn't pull them back")
    check(play(120, lost: 10) { t in t > 10 && t < 12 ? [] : ["Music"] }.isEmpty, "sound: nor when it stops for a moment as they leave")
    check(play(60, pc: { _ in (true, true, true) }) { t in t >= 5 ? ["Google Chrome"] : [] }.isEmpty, "sound: a call on the PC keeps them, whatever plays here")
    check(one(play(60, pc: { _ in (true, true, false) }) { t in t >= 5 ? ["Google Chrome"] : [] }, "Google Chrome", by: 5.5), "sound: last to play wins over the PC's music")
    check(one(play(60, retryAt: 30) { t in t >= 5 ? ["Google Chrome"] : [] }, "Google Chrome", by: 30.5), "sound: after a failed try it waits, then gets its turn")
    check(one(play(60, pc: { _ in (true, true, false) }, retryAt: 30) { t in t >= 5 ? ["Google Chrome"] : [] }, "Google Chrome", by: 5.5), "sound: no waiting when the PC has them")
    check(play(60, pc: { t in (t > 20, t > 20, false) }, retryAt: 30) { t in t >= 5 ? ["Google Chrome"] : [] }.isEmpty, "sound: the PC started later: it keeps them")
    check(play(60) { t in t >= 5 ? ["Google Chrome", "Music"] : [] }.count == 1, "sound: two apps at once, one switch")
}
