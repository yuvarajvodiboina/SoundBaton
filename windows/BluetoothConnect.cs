namespace SoundBaton;

/// <summary>A Windows audio output endpoint that belongs to a Bluetooth headset.</summary>
internal sealed record BtAudioEndpoint(
    string EndpointId,   // MMDevice id of the render endpoint
    string Name,         // e.g. "Headphones (Alex's AirPods Pro)"
    string DeviceName,   // e.g. "Alex's AirPods Pro"
    string FilterId,     // KS filter the endpoint is wired to (the Bluetooth driver)
    bool IsHandsFree,    // true for the low-quality "Hands-Free" (HFP) endpoint
    bool IsConnected)    // endpoint state == ACTIVE
{
    public override string ToString() => $"{Name} [{(IsConnected ? "connected" : "disconnected")}{(IsHandsFree ? ", hands-free" : "")}]";
}

/// <summary>Connecting and disconnecting, step by step. (No Windows APIs here, so tests can run it.)</summary>
internal static partial class BluetoothAudio
{
    private static readonly TimeSpan NudgeEvery = TimeSpan.FromSeconds(10);

    /// <summary>Connects and waits until Windows reports the endpoint active (or the timeout passes).</summary>
    public static bool ConnectAndWait(string namePattern, TimeSpan timeout, bool makeDefault, Func<bool>? keepGoing = null)
    {
        var ep = Find(namePattern);
        if (ep == null) { Log.Write($"No Bluetooth audio device matches '{namePattern}'"); return false; }
        if (!ep.IsConnected && !SendToAllParts(ep, true)) return false;

        var deadline = Clock.UtcNow + timeout;
        var nextNudge = Clock.UtcNow + NudgeEvery;
        while (Clock.UtcNow < deadline)
        {
            if (keepGoing?.Invoke() == false) { Log.Write("connect stopped: no longer wanted"); return false; }
            var now = Find(namePattern);
            if (now is { IsConnected: true })
            {
                if (makeDefault) SetDefault(now.EndpointId);
                return true;
            }
            // Ask again only if nothing happened for a good while. A new request starts Windows'
            // attempt over: asking every 3 s kept a connect that needs 4-7 s from ever finishing,
            // and every switch took 23 s (it only got through once the asking stopped).
            if (Clock.UtcNow >= nextNudge && now != null)
            {
                nextNudge = Clock.UtcNow + NudgeEvery;
                Log.Write("not connected yet -> asking again");
                SendToAllParts(now, true);
            }
            Clock.Sleep(120);
        }
        // Windows often finishes a few seconds late: look once more before calling it a failure.
        var grace = Clock.UtcNow.AddSeconds(8);
        while (Clock.UtcNow < grace && keepGoing?.Invoke() != false)
        {
            if (Find(namePattern) is { IsConnected: true } late)
            {
                Log.Write("connected (a little late)");
                if (makeDefault) SetDefault(late.EndpointId);
                return true;
            }
            Clock.Sleep(250);
        }
        Log.Write("Connect request sent but the headset did not become active in time");
        return false;
    }

    public static bool Disconnect(string namePattern)
    {
        var ep = Find(namePattern);
        return ep != null && SendToAllParts(ep, false);
    }
}
