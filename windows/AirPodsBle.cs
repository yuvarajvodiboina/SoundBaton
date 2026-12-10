using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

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
    string Raw = "")         // first bytes of the broadcast, for the log
{
    public int InEarCount => (LeftInEar ? 1 : 0) + (RightInEar ? 1 : 0);

    public string Summary()
    {
        static string P(int? v, bool c) => v is null ? "--" : $"{v}%{(c ? "⚡" : "")}";
        return $"L {P(Left, LeftCharging)}  R {P(Right, RightCharging)}  Case {P(Case, CaseCharging)}";
    }
}

/// <summary>
/// Reads AirPods / Beats status from their Bluetooth LE advertisements.
///
/// Apple manufacturer data (company id 0x004C), message type 0x07, layout as documented by public
/// reverse-engineering work (e.g. OpenPods, AirPodsDesktop, furiousMAC research):
///   [0] 0x07 type   [1] length   [2] prefix
///   [3..4] model id (e.g. 0x0E 0x20 = AirPods Pro)
///   [5] status: 0x20 set = the broadcasting pod is the LEFT one; 0x02 = this pod in ear, 0x08 = other pod in ear
///   [6] battery nibbles: high = this pod, low = other pod (0-10 => x10%, 15 = unknown)
///   [7] high nibble = charging flags (bit0 this pod, bit1 other pod, bit2 case); low nibble = case battery
/// The remaining bytes (lid counter, colour, encrypted payload) aren't needed here.
/// </summary>
internal sealed class AirPodsBle : IDisposable
{
    private const ushort AppleCompanyId = 0x004C;
    // Active scanning keeps the radio listening harder, so fewer AirPods broadcasts slip past (faster in-ear changes).
    private readonly BluetoothLEAdvertisementWatcher _watcher = new() { ScanningMode = BluetoothLEScanningMode.Active };
    private PodStatus? _best;
    private readonly object _lock = new();

    /// <summary>Ignore advertisements weaker than this (other people's AirPods nearby).</summary>
    public short MinRssi { get; set; } = -75;

    public event Action<PodStatus>? StatusReceived;
    public bool IsRunning => _watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started;
    public string? Error { get; private set; }

    public AirPodsBle()
    {
        _watcher.SignalStrengthFilter.SamplingInterval = TimeSpan.Zero;   // report every packet, no OS de-duplication
        _watcher.Received += OnReceived;
        _watcher.Stopped += (_, e) => { if (e.Error != Windows.Devices.Bluetooth.BluetoothError.Success) Error = e.Error.ToString(); };
    }

    public void Start()
    {
        try { _watcher.Start(); Error = null; }
        catch (Exception ex) { Error = ex.Message; Log.Write($"BLE start failed: {ex.Message}"); }
    }

    public void Stop() { try { _watcher.Stop(); } catch { } }

    /// <summary>Most recent status, if seen within <paramref name="maxAge"/>.</summary>
    public PodStatus? Latest(TimeSpan maxAge)
    {
        lock (_lock) return _best != null && DateTime.UtcNow - _best.SeenAt <= maxAge ? _best : null;
    }

    private void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        foreach (var md in args.Advertisement.ManufacturerData)
        {
            if (md.CompanyId != AppleCompanyId) continue;
            var bytes = new byte[md.Data.Length];
            using (var reader = DataReader.FromBuffer(md.Data)) reader.ReadBytes(bytes);
            var status = args.RawSignalStrengthInDBm < MinRssi ? null : Parse(bytes, args.RawSignalStrengthInDBm);
            if (status == null) continue;

            lock (_lock)
            {
                // Several sets of AirPods may be around; prefer the strongest recent signal.
                if (_best == null || DateTime.UtcNow - _best.SeenAt > TimeSpan.FromSeconds(5) || status.Rssi >= _best.Rssi - 5)
                    _best = status;
                else
                    continue;
            }
            StatusReceived?.Invoke(status);
        }
    }

    public static PodStatus? Parse(byte[] d, short rssi)
    {
        // Real AirPods/Beats status: 07 19 01 <model lo> 20 ... Other Apple devices also send type-0x07
        // frames (e.g. "07 11 06 ..." from a nearby Mac/iPhone) whose bytes are not a status report;
        // reading those gave false "AirPod taken out" pauses and wrong battery numbers.
        if (d.Length < 10 || d[0] != 0x07 || d[1] < 0x19 || d[2] != 0x01 || d[4] != 0x20) return null;

        ushort model = (ushort)((d[3] << 8) | d[4]);
        byte status = d[5];
        bool broadcasterIsLeft = (status & 0x20) != 0;

        int thisBatt = d[6] >> 4, otherBatt = d[6] & 0x0F;
        int chargeFlags = d[7] >> 4, caseBatt = d[7] & 0x0F;
        bool thisInEar = (status & 0x02) != 0, otherInEar = (status & 0x08) != 0;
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
            rssi, DateTime.UtcNow, broadcasterIsLeft, BitConverter.ToString(d, 0, Math.Min(d.Length, 10)));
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

    public void Dispose() => Stop();
}
