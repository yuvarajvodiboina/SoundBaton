namespace SoundBaton;

/// <summary>When sound on the PC should leave the AirPods alone (no Windows APIs, so tests can run it).</summary>
internal static class SwitchRule
{
    /// <summary>
    /// Sound playing on your own headset or earphones (a Razer dongle, wired earphones…) isn't for
    /// the AirPods, unless you're wearing the AirPods near this PC: nobody wears both at once.
    /// A USB headset dongle stays the output with its headset switched off, so without this the
    /// PC would never take the AirPods back. Without Bluetooth LE (no in-ear news) only the output
    /// Windows fell back to when the AirPods left gives way.
    /// </summary>
    public static bool HeadsetKeepsSound(bool outputIsPersonal, string outputName, string airPodsName,
        bool bleWorks, bool wearingAirPods, string fallbackOutput)
    {
        if (!outputIsPersonal || outputName.Contains(airPodsName, StringComparison.OrdinalIgnoreCase)) return false;
        return bleWorks ? !wearingAirPods : outputName != fallbackOutput;
    }
}
