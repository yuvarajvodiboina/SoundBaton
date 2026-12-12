using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace SoundBaton;

/// <summary>
/// Reads AirPods status from their Bluetooth LE advertisements (decoded by <see cref="PodBroadcast"/>).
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
            var status = args.RawSignalStrengthInDBm < MinRssi ? null : PodBroadcast.Parse(bytes, args.RawSignalStrengthInDBm);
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

    public void Dispose() => Stop();
}
