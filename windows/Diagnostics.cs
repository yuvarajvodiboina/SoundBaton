namespace SoundBaton;

/// <summary>Self-check used by the "Run check" button and the --diag / --ble command-line modes.</summary>
internal static class Diagnostics
{
    public static void Run(Settings s, int bleSeconds, Action<string> output)
    {
        // Every line also goes to the log, so "Save diagnostics" carries the last check.
        var show = output;
        output = line => { show(line); Log.Write($"check: {line.TrimEnd()}"); };
        output($"SoundBaton {Log.FileVersion}   Windows {Environment.OSVersion.Version}");
        output($"Headphones setting: '{s.DeviceName}'");
        output("");

        output("1) Bluetooth headphones Windows can play to:");
        List<BtAudioEndpoint> eps;
        try { eps = BluetoothAudio.ListEndpoints(); }
        catch (Exception ex) { output($"   ERROR reading audio devices: {ex.Message}"); eps = new(); }
        if (eps.Count == 0) output("   none found. Pair the AirPods in Settings > Bluetooth & devices first.");
        foreach (var e in eps) output($"   {e}");
        var match = BluetoothAudio.Find(s.DeviceName);
        output(match != null
            ? $"   OK: will control '{match.DeviceName}' ({(match.IsConnected ? "connected now" : "not connected now")})"
            : $"   PROBLEM: nothing matches '{s.DeviceName}'. Pick your AirPods in the Headphones list.");
        if (match != null)
        {
            foreach (var p in BluetoothAudio.Parts(match)) output($"   part: {p.DeviceName}{(p.IsHandsFree ? " (hands-free)" : "")} -> {p.FilterId}");
            foreach (var f in BluetoothAudio.AudioFilters(match.DeviceName)) output($"   driver: {f.Name}{(f.HandsFree ? " (hands-free)" : "")} -> {f.FilterId}");
        }
        output("   all sound outputs:");
        try { foreach (var l in BluetoothAudio.DescribeAllOutputs()) output($"     {l}"); }
        catch (Exception ex) { output($"     ERROR: {ex.Message}"); }
        output("");

        output("2) Sound detection (play something now to see the level move):");
        string defName = "";
        float max = 0;
        for (int i = 0; i < 8; i++)
        {
            float p = BluetoothAudio.DefaultOutputPeak(out defName);
            max = Math.Max(max, p);
            Thread.Sleep(250);
        }
        var nice = eps.FirstOrDefault(e => e.EndpointId == defName)?.Name ?? (defName.Length > 0 ? "a non-Bluetooth output" : "none");
        output($"   default output: {nice}");
        output($"   loudest level in 2 s: {max:F3}  ({(max >= s.SoundThreshold ? "sound detected" : "silent")})");
        output($"   media apps (used to pause/resume): {MediaControl.Describe()}");
        output("");

        if (bleSeconds <= 0) return;
        output($"3) AirPods battery broadcasts: open the AirPods case next to the PC ({bleSeconds} s)…");
        using var ble = new AirPodsBle { MinRssi = -100 };
        int seen = 0;
        PodStatus? last = null;
        ble.StatusReceived += st =>
        {
            if (Interlocked.Increment(ref seen) <= 6)
                output($"   {st.ModelName}   signal {st.Rssi} dBm   {st.Summary()}   {(st.BothInCase ? "in the case" : $"in ear: L={(st.LeftInEar ? "yes" : "no")} R={(st.RightInEar ? "yes" : "no")}")}   from {(st.FromLeft ? "left" : "right")} pod   bytes {st.Raw}");
            last = st;
        };
        ble.Start();
        if (ble.Error != null) { output($"   PROBLEM: Bluetooth LE unavailable ({ble.Error}). Battery and ear detection won't work."); return; }
        Thread.Sleep(bleSeconds * 1000);
        output(seen > 0
            ? $"   OK: received {seen} broadcasts. Latest: {last!.ModelName}, {last.Summary()}"
            : "   PROBLEM: no AirPods broadcasts received. Open the case lid near the PC and run the check again.");
    }
}
