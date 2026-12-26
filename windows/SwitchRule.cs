namespace SoundBaton;

/// <summary>Whether sound on this PC should bring the AirPods here.</summary>
internal enum Take
{
    No,
    /// <summary>Can't tell for sure (a weak signal, or no Bluetooth LE): worth one quiet try, then a long rest.</summary>
    Maybe,
    Yes,
}

/// <summary>
/// Decides from the AirPods alone when they should come to this PC: are they in your ears? The PC's
/// other sound outputs (speakers, a monitor, another headset) are never looked at or changed.
///
/// Fed with the AirPods' own broadcasts, which say if they're in your ears, out, or in the open case.
/// In the closed case they broadcast nothing. (No Windows APIs, so tests can run it.)
/// </summary>
internal sealed class SwitchRule
{
    /// <summary>How long a broadcast counts. Worn AirPods send at least one every few seconds.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(60);
    /// <summary>Sound that started this long ago can still bring them over, so you can press play first
    /// and put them in after.</summary>
    public static readonly TimeSpan PutInWindow = TimeSpan.FromSeconds(45);

    private enum Where { InCase, Out, Worn }
    private readonly object _lock = new();
    private (Where Where, DateTime At)? _near;            // the last broadcast close enough to be yours
    private DateTime _nearWorn = DateTime.MinValue;
    private DateTime _farWorn = DateTime.MinValue;        // weaker ones: yours across the room, or someone else's
    private DateTime _farOut = DateTime.MinValue;

    public void Seen(PodStatus st)
    {
        var where = st.Worn ? Where.Worn : st.BothInCase ? Where.InCase : Where.Out;
        lock (_lock)
        {
            if (st.Trusted)
            {
                _near = (where, st.SeenAt);
                if (where == Where.Worn) _nearWorn = st.SeenAt;
            }
            else if (where == Where.Worn) _farWorn = st.SeenAt;
            else if (where == Where.Out) _farOut = st.SeenAt;
        }
    }

    /// <param name="bleWorks">This PC can hear the broadcasts at all.</param>
    /// <param name="macHasThem">The linked Mac says they're connected to it: yours, and out of the case.</param>
    /// <param name="needWorn">False for "Keep AirPods on this PC": then out of the case is enough.</param>
    public Take Decide(DateTime now, bool bleWorks, bool macHasThem, bool needWorn = true)
    {
        lock (_lock)
        {
            // Two pairs of the same model nearby take turns, so "worn" a moment ago still counts.
            if (now - _nearWorn < TimeSpan.FromSeconds(10)) return Take.Yes;
            if (_near is { } n && now - n.At < Fresh)
            {
                if (n.Where == Where.Worn || n.Where == Where.Out && !needWorn) return Take.Yes;
                // Your head weakens the signal: strong from the desk, then silent, and now weaker ones
                // from an ear are most likely yours, just put in. (Still on the desk, they'd still be strong.)
                return _farWorn - n.At > TimeSpan.FromSeconds(10) ? Take.Maybe : Take.No;
            }
            if (macHasThem) return Take.Yes;
            if (now - _farWorn < Fresh || !needWorn && now - _farOut < Fresh) return Take.Maybe;
            return bleWorks ? Take.No : Take.Maybe;
        }
    }

    /// <summary>Why they aren't coming, for the log.</summary>
    public string WhyNot(DateTime now)
    {
        lock (_lock)
            return _near is { } n && now - n.At < Fresh
                ? n.Where == Where.InCase ? "the AirPods are in their case" : "the AirPods aren't in your ears"
                : "the AirPods aren't out near this PC";
    }
}
