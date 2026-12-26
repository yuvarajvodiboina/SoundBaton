namespace SoundBaton;

/// <summary>What SoundBaton on the Mac last reported: whether it has the AirPods, and the battery it reads.</summary>
/// <summary>Playing = the other computer is playing sound through the AirPods right now. InCall = it's in a call with them (2.7.4+).</summary>
internal sealed record PeerState(bool HasAirPods, int Left, int Right, int Case, DateTime At, bool Playing = false, bool InCall = false)
{
    /// <summary>Reads "STATE has L R C playing call" (the caller checked there are at least 5 parts).</summary>
    public static PeerState Parse(string[] a) =>
        new(a[1] == "1", LinkText.Percent(a[2]), LinkText.Percent(a[3]), LinkText.Percent(a[4]), Clock.UtcNow, a.Length >= 6 && a[5] == "1", a.Length >= 7 && a[6] == "1");
}
