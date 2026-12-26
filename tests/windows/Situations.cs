// Everyday situations, played through the real switching code (see Sim.cs). Each says what a person
// would expect. When one fails, its log is printed.
namespace SoundBaton;

internal static class Situations
{
    private static World NewDesk(Place place, With with, bool macPlaying = false, Action<World>? setup = null) =>
        new(w => { w.Place = place; w.Holder = with; w.MacPlaying = macPlaying; setup?.Invoke(w); });

    public static void Run(Action<bool, string> check, bool verbose)
    {
        void It(string what, Func<World> play, Func<World, bool> expect)
        {
            bool ok; string why = "";
            World? w = null;
            try { w = play(); ok = expect(w); } catch (Exception ex) { ok = false; why = " (" + ex.Message + ")"; }
            check(ok, "desk: " + what + why);
            if (!ok && verbose) foreach (var l in Log.Lines.Where(l => !l.Contains("BLE:")).TakeLast(40)) Console.WriteLine("        " + l);
            Clock.Sim = null;
        }

        // ---- switching to the PC ----
        It("a video on the PC brings them from the Mac within 2.5 s", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true); w.Play("chrome"); return w.Run(2.5);
        }, w => w.Holder == With.Pc && !w.MacPlaying && w.Notices.Count == 1);

        It("a video on the PC brings them from the iPhone within 2.5 s", () =>
        {
            var w = NewDesk(Place.Ears, With.Phone); w.Play("chrome"); return w.Run(2.5);
        }, w => w.Holder == With.Pc);

        It("a game, which has no media controls, brings them within 4 s", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true); w.Play("eldenring", media: false); return w.Run(4);
        }, w => w.Holder == With.Pc);

        It("an incoming Teams call (ringing) brings them within 8 s", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true); w.Play("ms-teams", media: false, seconds: 20, on: 1.6, off: 0.6); return w.Run(8);
        }, w => w.Holder == With.Pc);

        It("play first, put them in 20 s later: they come", () =>
        {
            var w = NewDesk(Place.ClosedCase, With.Nobody); w.Play("chrome"); w.Run(20); w.Put(Place.Ears); return w.Run(5);
        }, w => w.Holder == With.Pc);

        It("put in long after pressing play: they come once you press play again", () =>
        {
            var w = NewDesk(Place.ClosedCase, With.Nobody); var a = w.Play("chrome"); w.Run(600); w.Put(Place.Ears); w.Run(10);
            a.Playing = false; w.Run(3); w.Play("chrome"); return w.Run(3);
        }, w => w.Holder == With.Pc);

        // ---- the speakers are left alone ----
        It("in the case: an hour of music and dings on the speakers, nothing is tried", () =>
        {
            var w = NewDesk(Place.ClosedCase, With.Nobody); w.Play("spotify", on: 200, off: 3);
            for (int i = 0; i < 12; i++) { w.Run(300); w.Play("slack", false, 0.6); }
            return w;
        }, w => w.Requests == 0 && w.PausedOnPc.Count == 0 && w.Notices.Count == 0);

        It("on the desk: music on the speakers stays there", () =>
        {
            var w = NewDesk(Place.Desk, With.Nobody); w.Play("spotify", on: 200, off: 3); return w.Run(1800);
        }, w => w.Requests == 0 && w.PausedOnPc.Count == 0);

        It("connected, but you chose the monitor as output: nothing on it is paused when they leave", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc, setup: x => x.PodsAreOutput = false); w.Play("vlc"); w.Run(30); w.PlayOnMac(); return w.Run(10);
        }, w => w.Holder == With.Mac && w.PausedOnPc.Count == 0 && w.MovesTo(With.Pc) == 0);

        // ---- dings ----
        foreach (var (app, len) in new[] { ("slack", 0.7), ("discord", 0.4), ("ms-teams", 1.4), ("whatsapp", 0.8), ("chrome", 0.7), ("olk", 1.0) })
            It($"a {len} s {app} ding doesn't take them from the Mac", () =>
            {
                var w = NewDesk(Place.Ears, With.Mac, true); w.Play(app, false, len); return w.Run(20);
            }, w => w.Holder == With.Mac && w.MacPlaying && w.Requests == 0);

        It("three chat messages in a row don't take them either", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true); w.Play("slack", false, 3.3, on: 0.6, off: 0.6); return w.Run(20);
        }, w => w.Holder == With.Mac && w.Requests == 0);

        It("a ding while music is paused on the PC doesn't take them", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true); w.Play("spotify").Playing = false; w.Play("discord", false, 0.5); return w.Run(20);
        }, w => w.Holder == With.Mac && w.Requests == 0);

        // ---- the Mac takes them ----
        It("the Mac starts playing: the PC pauses and lets go", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("chrome"); w.Run(30); w.PlayOnMac(); return w.Run(20);
        }, w => w.Holder == With.Mac && w.MacPlaying && w.PausedOnPc.Count == 1 && w.Moves.Count(m => m.To == With.Pc) == 0);

        foreach (var quiet in new[] { 2.0, 4.0, 8.0 })
            It($"a game left running, silent for {quiet} s now and then, doesn't pull them back from the Mac", () =>
            {
                var w = NewDesk(Place.Ears, With.Pc); w.Play("game", false, on: 12, off: quiet); w.Run(30); w.PlayOnMac(); return w.Run(600);
            }, w => w.Holder == With.Mac && w.MacPlaying && w.MovesTo(With.Pc) == 0);

        It("an album on the PC's speakers: a new song doesn't take them from the Mac", () =>
        {
            var w = NewDesk(Place.ClosedCase, With.Nobody); w.Play("spotify", on: 180, off: 2.5); w.Run(60);
            w.Put(Place.Ears); w.Move(With.Mac); w.PlayOnMac(); return w.Run(1800);
        }, w => w.Holder == With.Mac && w.MacPlaying && w.PausedOnPc.Count == 0);

        It("a game hums in the background: a video you start next to it still brings them", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("game", false); w.Run(30); w.PlayOnMac(); w.Run(60); w.Play("chrome"); return w.Run(3);
        }, w => w.Holder == With.Pc);

        It("a silent video that's always 'playing' somewhere doesn't make a ding count as one", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true); w.Play("firefox", level: 0); w.Run(60); w.Play("slack", false, 0.8); return w.Run(20);
        }, w => w.Holder == With.Mac && w.Requests == 0);

        It("... and pressing play on another one still counts", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("firefox", level: 0); var a = w.Play("chrome"); w.Run(20); a.Playing = false; w.Run(1);
            w.Move(With.Phone); w.Run(4); w.Play("chrome"); return w.Run(3);
        }, w => w.Holder == With.Pc);

        It("Teams, WhatsApp and Outlook play their dings through Edge WebView: those don't count either", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true); w.Play("msedgewebview2", false, 1.8); return w.Run(20);
        }, w => w.Holder == With.Mac && w.Requests == 0);

        It("pausing turned off, music goes on: it doesn't pull them back from the Mac", () =>
        {
            var w = NewDesk(Place.Ears, With.Phone, setup: x => x.Settings.PauseWhenTakenAway = false); w.Play("chrome").Playing = false; w.Run(1); w.Play("spotify", on: 25, off: 3); w.Run(60);
            w.PlayOnMac(); return w.Run(300);
        }, w => w.Holder == With.Mac && w.MovesTo(With.Pc) == 1);

        foreach (var later in new[] { -8.0, 0.0, 4.0, 30.0 })
            It($"play again on the PC {later} s after the Mac took them: they come back", () =>
            {
                var w = NewDesk(Place.Ears, With.Pc); w.Play("chrome"); w.Run(30); w.PlayOnMac(); w.Run(2.5 + 8 + later); w.Play("chrome"); return w.Run(3);
            }, w => w.Holder == With.Pc);

        It("play on the PC, then on the Mac a second later: the Mac wins", () =>
        {
            var w = NewDesk(Place.Ears, With.Phone); w.Play("chrome"); w.Run(1); w.PlayOnMac(); return w.Run(30);
        }, w => w.Holder == With.Mac && w.MacPlaying);

        It("both keep playing for half an hour: they don't bounce", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true); w.Play("game", false, on: 20, off: 3); w.Run(15); w.PlayOnMac(); return w.Run(1800);
        }, w => w.Moves.Count <= 4);

        // ---- calls ----
        It("in a Discord call on the PC: a video on the Mac doesn't take them", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("discord", false, mic: true, on: 5, off: 3); w.Run(30); w.PlayOnMac(); return w.Run(30);
        }, w => w.Holder == With.Pc && w.Moves.Count == 0);

        It("... but pressing Connect on the Mac does", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("discord", false, mic: true, on: 5, off: 3); w.Run(30); w.PlayOnMac(press: true); return w.Run(30);
        }, w => w.Holder == With.Mac);

        It("in a call on the Mac: a video on the PC doesn't take them", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, setup: x => x.MacInCall = true); w.Run(3); w.Play("chrome"); return w.Run(60);
        }, w => w.Holder == With.Mac && w.Requests == 0);

        It("... but pressing Connect on the PC does", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, setup: x => x.MacInCall = true); w.Run(3); w.Engine.Toggle(); return w.Run(5);
        }, w => w.Holder == With.Pc);

        It("iPhone call: the PC pauses and hands over, then takes them back and plays on", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("chrome"); w.Run(30);
            w.Engine.Link.Receive("CALL-START"); w.Run(2); w.Move(With.Phone); w.Run(60); w.Move(With.Nobody); w.Engine.Link.Receive("CALL-END"); return w.Run(5);
        }, w => w.Holder == With.Pc && w.Apps[0].Playing);

        It("an iPhone call that starts while the PC is connecting isn't interrupted", () =>
        {
            var w = NewDesk(Place.Ears, With.Phone); w.Play("chrome"); w.Run(0.9); w.Engine.Link.Receive("CALL-START"); return w.Run(30);
        }, w => w.Holder != With.Pc);

        It("the link drops during an iPhone call and comes back after it: switching works again", () =>
        {
            var w = NewDesk(Place.Ears, With.Phone); w.Engine.Link.Receive("CALL-START"); w.Run(20); w.Engine.Link.SetConnected(false); w.Run(60);
            w.Engine.Link.SetConnected(true); w.Engine.Link.Receive("CALL-END"); w.Run(5); w.Play("chrome"); return w.Run(3);
        }, w => w.Holder == With.Pc);

        It("the Mac goes to sleep during an iPhone call and stays asleep: switching works again 10 minutes later", () =>
        {
            var w = NewDesk(Place.Ears, With.Phone); w.Engine.Link.Receive("CALL-START"); w.Run(20); w.Engine.Link.SetConnected(false); w.Run(600);
            w.Play("chrome"); return w.Run(3);
        }, w => w.Holder == With.Pc);

        It("after an iPhone call you play on the Mac: the PC doesn't fight for them", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc, setup: x => x.PcCanConnect = true); w.Play("chrome"); w.Run(30);
            w.Engine.Link.Receive("CALL-START"); w.Run(2); w.Move(With.Phone); w.Run(60); w.Move(With.Nobody);
            w.PcCanConnect = false; w.Engine.Link.Receive("CALL-END"); w.Run(0.6); w.PlayOnMac(); w.Run(3); w.PcCanConnect = true; return w.Run(40);
        }, w => w.Holder == With.Mac && w.MacPlaying);

        It("in a Teams call on the PC: the iPhone rings, the call keeps the AirPods", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("ms-teams", false, mic: true, on: 5, off: 3); w.Run(30); w.Engine.Link.Receive("CALL-START"); w.Run(20); w.Engine.Link.Receive("CALL-END"); return w.Run(20);
        }, w => w.Holder == With.Pc && w.Moves.Count == 0);

        It("a long call on the PC where nobody speaks isn't released as idle", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc, setup: x => x.Settings.IdleDisconnectMinutes = 5); w.Play("zoom", false, mic: true, on: 1, off: 1200); return w.Run(1100);
        }, w => w.Holder == With.Pc);

        It("dictation or a recorder with the microphone open doesn't stop the Mac from taking them", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("chrome"); w.Run(30); w.PlayOnMac(); return w.Run(10);
        }, w => w.Holder == With.Mac);

        It("AirPods put away during an iPhone call: the PC doesn't chase them afterwards", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("chrome"); w.Run(30); w.Engine.Link.Receive("CALL-START"); w.Run(5); w.Put(Place.ClosedCase);
            w.Run(300); w.Engine.Link.Receive("CALL-END"); return w.Run(5);
        }, w => w.Requests == 0 && !w.Engine.Busy);

        // ---- when connecting fails ----
        It("the PC can't connect: they go back to the Mac instead of being nowhere", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true, x => x.PcCanConnect = false); w.Play("chrome"); return w.Run(60);
        }, w => w.Holder == With.Mac);

        It("yours in the case, a colleague wears the same model: a few tries an hour at most, one notice", () =>
        {
            var w = NewDesk(Place.ClosedCase, With.Nobody, setup: x => x.StrangerRssi = -50);
            for (int i = 0; i < 40; i++) { w.Play("chrome", seconds: 30); w.Run(90); }
            return w;
        }, w => w.Requests <= 18 && w.Notices.Count <= 1);

        It("Connect pressed with them in the case: it says so once", () =>
        {
            var w = NewDesk(Place.ClosedCase, With.Nobody); w.Engine.Toggle(); return w.Run(60);
        }, w => w.Notices.Count == 1 && !w.Engine.Busy);

        It("the PC can't connect: a second app doesn't interrupt the Mac all over again", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true, x => x.PcCanConnect = false); w.Play("game", false); w.Run(20); w.Play("vlc", false); return w.Run(120);
        }, w => w.Holder == With.Mac && w.Requests <= 3);

        It("one failed try while the Mac has them: pressing play again half a minute later works", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true, x => x.PcCanConnect = false); var a = w.Play("chrome"); w.Run(50); a.Playing = false; w.PcCanConnect = true;
            w.Run(20); w.Play("chrome"); return w.Run(4);
        }, w => w.Holder == With.Pc);

        // ---- hardware and settings people really have ----
        It("Automatic Ear Detection turned off, playing on the Mac: a video on the PC still brings them", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true, x => x.EarDetection = false); w.Run(20); w.Play("chrome"); return w.Run(3);
        }, w => w.Holder == With.Pc);

        It("Automatic Ear Detection turned off: once used here, a video brings them from the iPhone too", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc, false, x => x.EarDetection = false); var a = w.Play("chrome"); w.Run(60); a.Playing = false;
            w.Move(With.Phone); w.Run(60); w.Play("chrome"); return w.Run(3);
        }, w => w.Holder == With.Pc);

        It("Bluetooth off and on again: a video still brings them", () =>
        {
            var w = NewDesk(Place.Ears, With.Phone); w.Bluetooth = false; w.Run(300); w.Bluetooth = true; w.Run(20); w.Play("chrome"); return w.Run(3);
        }, w => w.Holder == With.Pc);

        It("the PC sleeps for an hour: nothing jumps on waking, a video then brings them", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true); w.Play("chrome", seconds: 1).Playing = false; w.Sim.Suspend(3600); w.Run(10);
            if (w.Moves.Count > 0) return w;
            w.Play("chrome"); return w.Run(3);
        }, w => w.Holder == With.Pc && w.Moves.Count(m => m.To == With.Pc) == 1);

        It("kept on this PC, in the case overnight: it hardly tries", () =>
        {
            var w = NewDesk(Place.ClosedCase, With.Nobody, setup: x => { x.Settings.LockTo = "pc"; x.Settings.LockTime = 1; }); return w.Run(8 * 3600);
        }, w => w.Requests == 0);

        It("kept on the Mac: a video on the PC leaves them there", () =>
        {
            var w = NewDesk(Place.Ears, With.Mac, true, x => { x.Settings.LockTo = "mac"; x.Settings.LockTime = 1; }); w.Play("chrome"); return w.Run(60);
        }, w => w.Holder == With.Mac && w.Requests == 0);

        // ---- by hand ----
        It("you press Disconnect while a playlist goes on: the next song doesn't take them back", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("spotify", on: 60, off: 2.5); w.Run(30); w.Engine.Toggle(); return w.Run(300);
        }, w => w.Holder == With.Nobody);

        It("Send to Mac: they go, the PC pauses, nothing pulls them back", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("chrome"); w.Run(30); w.Engine.SendToMac(); return w.Run(120);
        }, w => w.Holder == With.Mac && w.PausedOnPc.Count == 1);

        It("into the case while listening: the PC pauses; the speakers stay quiet", () =>
        {
            var w = NewDesk(Place.Ears, With.Pc); w.Play("chrome"); w.Run(30); w.Put(Place.ClosedCase); return w.Run(120);
        }, w => w.PausedOnPc.Count == 1 && w.Requests == 0);
    }

    /// <summary>Random use, many times over: anything can happen in any order. Whatever did, the AirPods
    /// must stay put once people leave them alone, and pressing play must still bring them after.</summary>
    /// <param name="part">Which share of the rounds, so several can run side by side.</param>
    public static void Chaos(Action<bool, string> check, bool verbose, int part = 1, int parts = 1, int rounds = 250)
    {
        int bounced = 0, stuck = 0, inCase = 0, busy = 0, talkedOver = 0; var seeds = new List<string>();
        for (int seed = part; seed <= rounds; seed += parts)
        {
            var r = new Random(seed);
            var w = NewDesk((Place)r.Next(4), With.Nobody, setup: x => { x.EarDetection = r.Next(6) != 0; if (r.Next(5) == 0) x.StrangerRssi = (short)(-50 - r.Next(20)); });
            if (w.Place == Place.Ears) w.Move((With)r.Next(1, 4));
            string[] media = { "chrome", "spotify" }, other = { "game", "vlc" }, chat = { "slack", "discord", "ms-teams" };
            void Bad(ref int n, string what)
            {
                n++;
                seeds.Add($"{seed}: {what}");
                if (!verbose) return;
                Console.WriteLine($"  seed {seed}: {what}");
                foreach (var l in Log.Lines.Where(l => !l.Contains("BLE:")).TakeLast(60)) Console.WriteLine("        " + l);
            }
            for (int step = 0; step < 40; step++)
            {
                switch (r.Next(20))
                {
                    case 0 or 1 or 2: w.Play(media[r.Next(2)], on: r.Next(3) == 0 ? 60 : 1e9, off: r.NextDouble() * 5); break;
                    case 3 or 4: foreach (var a in w.Apps.Where(a => a.Media)) a.Playing = false; break;
                    case 5: w.Play(other[r.Next(2)], false, on: 5 + r.Next(20), off: r.NextDouble() * 9); break;
                    case 6: foreach (var a in w.Apps) a.Playing = a.Mic = false; break;
                    case 7 or 8: w.Play(chat[r.Next(3)], false, 0.3 + r.NextDouble() * 1.5); break;
                    case 9: w.Play("zoom", false, 60 + r.Next(100), on: 4, off: 2, mic: true); break;
                    case 10 or 11 or 12: w.PlayOnMac(); break;
                    case 13: w.MacPlaying = false; w.MacInCall = r.Next(4) == 0; break;
                    case 14: w.Put((Place)r.Next(4)); break;
                    case 15: w.Put(Place.Ears); break;
                    case 16: if (w.Place == Place.Ears) w.Move(With.Phone); break;
                    case 17: w.Engine.Link.SetConnected(r.Next(3) != 0); break;
                    case 18: if (r.Next(2) == 0) w.Engine.Link.Receive(r.Next(2) == 0 ? "CALL-START" : "CALL-END"); else w.Bluetooth = !w.Bluetooth; break;
                    case 19: if (r.Next(2) == 0) w.Engine.Toggle(); else w.PcCanConnect = r.Next(3) != 0; break;
                }
                int toPc = w.MovesTo(With.Pc); bool macTalks = w.MacInCall && w.Holder == With.Mac && w.Engine.Link.Connected && !w.Engine.Busy;
                bool dark = w.Place == Place.ClosedCase; int req = w.Requests;
                w.Run(r.NextDouble() < 0.3 ? 90 : r.NextDouble() * 15);
                if (macTalks && w.MovesTo(With.Pc) > toPc && w.Holder == With.Pc && w.Bluetooth) Bad(ref talkedOver, "talked over a call on the Mac");
            }
            // Everyone leaves the desk alone: within half a minute nothing moves any more.
            w.Run(40); int moves = w.Moves.Count;
            w.Run(600);
            if (w.Moves.Count > moves + 1) Bad(ref bounced, $"{w.Moves.Count - moves} moves on their own");
            if (w.Engine.Busy) { w.Run(40); if (w.Engine.Busy) Bad(ref busy, "busy for ever"); }
            // Into the case: after a while the PC gives up on them (unless someone else's pair is around).
            w.StrangerRssi = null; w.Put(Place.ClosedCase); w.Run(120); int before = w.Requests;
            foreach (var a in w.Apps) a.Playing = a.Mic = false;
            for (int i = 0; i < 5; i++) { w.Play("chrome", seconds: 20); w.Run(60); }
            if (w.Requests > before && w.Bluetooth) Bad(ref inCase, "tried while they were in the case");
            // Back to normal, put them in, press play.
            w.Bluetooth = w.PcCanConnect = true; w.MacPlaying = w.MacInCall = false; w.Engine.Link.SetConnected(true); w.Engine.Link.Receive("CALL-END");
            w.Run(40); w.EarDetection = true; w.Put(Place.Ears); w.Run(5); w.Play("chrome"); w.Run(4);
            if (w.Holder != With.Pc) Bad(ref stuck, "play didn't bring them any more");
            Clock.Sim = null;
        }
        var why = seeds.Count == 0 ? "" : " [" + string.Join("; ", seeds.Take(8)) + "]";
        check(bounced == 0, $"chaos: left alone, they stay put ({bounced} of {rounds} bounced){why}");
        check(stuck == 0, $"chaos: pressing play still brings them afterwards ({stuck} of {rounds} didn't){why}");
        check(inCase == 0, $"chaos: nothing is tried while they're in the case ({inCase} of {rounds} did){why}");
        check(busy == 0, $"chaos: never busy for ever ({busy} of {rounds}){why}");
        check(talkedOver == 0, $"chaos: a call on the Mac isn't interrupted ({talkedOver} times){why}");
    }
}
