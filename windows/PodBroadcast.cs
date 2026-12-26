namespace SoundBaton;

/// <summary>Decoded Apple "proximity pairing" status broadcast (what an iPhone reads to show the AirPods card).</summary>
internal sealed record PodStatus(
    ushort ModelId,
    string ModelName,
    int? Left, int? Right, int? Case,          // percent, null = unknown / not reported
    bool LeftCharging, bool RightCharging, bool CaseCharging,
    bool LeftInEar, bool RightInEar,
    short Rssi,
    DateTime SeenAt,
    bool FromLeft = false,   // which pod sent this broadcast
    string Raw = "",         // first bytes of the broadcast, for the log
    bool BothInCase = false) // both pods sit in the case, with its lid open (closed, they send nothing)
{
    public int InEarCount => (LeftInEar ? 1 : 0) + (RightInEar ? 1 : 0);

    /// <summary>In at least one ear. AirPods Max aren't known to report this, so for them "out" has to do.</summary>
    public bool Worn => !BothInCase && (InEarCount > 0 || ModelId is 0x0A20 or 0x1F20);

    /// <summary>
    /// Weakest signal whose battery is believed. Anyone's AirPods of the same model broadcast the
    /// same way (the part that identifies a pair is encrypted with a key only Apple devices get),
    /// so signal strength is the tell: your own pair at your desk measures about -25 to -55 dBm,
    /// someone else's a room away -60 to -80 (and keeps broadcasting while yours sit in a closed,
    /// silent case).
    /// </summary>
    public const short TrustedRssi = -58;
    public bool Trusted => Rssi >= TrustedRssi;

    public string Summary()
    {
        static string P(int? v, bool c) => v is null ? "--" : $"{v}%{(c ? "⚡" : "")}";
        return $"L {P(Left, LeftCharging)}  R {P(Right, RightCharging)}  Case {P(Case, CaseCharging)}";
    }
}

/// <summary>
/// Decodes AirPods / Beats status from their Bluetooth LE advertisements (no Windows APIs, so tests can run it).
///
/// Apple manufacturer data (company id 0x004C), message type 0x07, layout as documented by public
/// reverse-engineering work (e.g. OpenPods, AirPodsDesktop, furiousMAC research):
///   [0] 0x07 type   [1] length   [2] prefix
///   [3..4] model id (e.g. 0x0E 0x20 = AirPods Pro)
///   [5] status: 0x20 set = the broadcasting pod is the LEFT one; 0x02 = this pod in ear, 0x08 = other pod in ear;
///       0x40 = this pod is in the case, 0x04 = both are (0x10 = one or both are). A pod in the case can't be
///       in an ear, so when it broadcasts, either in-ear bit means the other one.
///   [6] battery nibbles: LOW = this pod, HIGH = other pod (0-10 => x10%, 15 = unknown). A pod in an ear
///       always reports itself; e.g. 22 F9 = left pod broadcasting, in the ear, at 90%, right unknown.
///   [7] high nibble = charging flags (bit0 this pod, bit1 other pod, bit2 case); low nibble = case battery
/// The remaining bytes (lid counter, colour, encrypted payload) aren't needed here.
/// </summary>
internal static class PodBroadcast
{
    public static PodStatus? Parse(byte[] d, short rssi)
    {
        // Real AirPods/Beats status: 07 19 01 <model lo> 20 ... Other Apple devices also send type-0x07
        // frames (e.g. "07 11 06 ..." from a nearby Mac/iPhone) whose bytes are not a status report;
        // reading those gave false "AirPod taken out" pauses and wrong battery numbers.
        if (d.Length < 10 || d[0] != 0x07 || d[1] < 0x19 || d[2] != 0x01 || d[4] != 0x20) return null;

        ushort model = (ushort)((d[3] << 8) | d[4]);
        byte status = d[5];
        bool broadcasterIsLeft = (status & 0x20) != 0;

        int thisBatt = d[6] & 0x0F, otherBatt = d[6] >> 4;
        int chargeFlags = d[7] >> 4, caseBatt = d[7] & 0x0F;
        bool thisInEar = (status & 0x02) != 0, otherInEar = (status & 0x08) != 0;
        if ((status & 0x40) != 0) (thisInEar, otherInEar) = (false, thisInEar || otherInEar);
        bool thisCharging = (chargeFlags & 0x1) != 0, otherCharging = (chargeFlags & 0x2) != 0;

        int? leftB = Pct(broadcasterIsLeft ? thisBatt : otherBatt);
        int? rightB = Pct(broadcasterIsLeft ? otherBatt : thisBatt);

        return new PodStatus(
            model, ModelName(model),
            leftB, rightB, Pct(caseBatt),
            broadcasterIsLeft ? thisCharging : otherCharging,
            broadcasterIsLeft ? otherCharging : thisCharging,
            (chargeFlags & 0x4) != 0,
            broadcasterIsLeft ? thisInEar : otherInEar,
            broadcasterIsLeft ? otherInEar : thisInEar,
            rssi, Clock.UtcNow, broadcasterIsLeft, BitConverter.ToString(d, 0, Math.Min(d.Length, 10)),
            (status & 0x04) != 0);
    }

    private static int? Pct(int nibble) => nibble switch
    {
        <= 10 => Math.Min(100, nibble * 10),
        _ => null, // 15 = not reported (pod in case with lid closed, or out of range)
    };

    public static string ModelName(ushort model) => model switch
    {
        0x0220 => "AirPods (1st gen)",
        0x0F20 => "AirPods (2nd gen)",
        0x1320 => "AirPods (3rd gen)",
        0x1920 => "AirPods 4",
        0x1B20 => "AirPods 4 (ANC)",
        0x3020 => "AirPods 5",
        0x0E20 => "AirPods Pro",
        0x1420 => "AirPods Pro 2",
        0x2420 => "AirPods Pro 2 (USB-C)",
        0x2720 => "AirPods Pro 3",
        0x0A20 => "AirPods Max",
        0x1F20 => "AirPods Max (USB-C)",
        0x0B20 => "Powerbeats Pro",
        0x0520 => "BeatsX",
        0x0620 => "Beats Solo3",
        0x0920 => "Beats Studio3",
        0x1020 => "Beats Flex",
        0x1120 => "Beats Studio Buds",
        0x1220 => "Beats Fit Pro",
        0x1720 => "Beats Studio Buds+",
        _ => $"Apple headphones (0x{model:X4})",
    };
}
