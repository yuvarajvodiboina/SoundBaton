using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace SoundBaton;

/// <summary>
/// Reads AirPods status from their Bluetooth LE advertisements (decoded by <see cref="PodBroadcast"/>).
/// </summary>
internal sealed class AirPodsBle : IDisposable
{
    private const ushort AppleCompanyId = 0x004C;
    private BluetoothLEAdvertisementWatcher? _watcher;
    private PodStatus? _best;
    private readonly object _lock = new();

    /// <summary>Ignore advertisements weaker than this (other people's AirPods nearby).</summary>
    public short MinRssi { get; set; } = -75;
    /// <summary>Checked first, so a stronger signal from someone else's different model can't hide yours.</summary>
    public Func<PodStatus, bool>? IsMine { get; set; }

    public event Action<PodStatus>? StatusReceived;
    public bool IsRunning => _watcher?.Status == BluetoothLEAdvertisementWatcherStatus.Started;
    public string? Error { get; private set; }

    /// <summary>
    /// Starts listening, or starts over: turning Bluetooth off, or sleep, ends a watcher for good, so
    /// this always makes a new one.
    /// </summary>
    public void Start()
    {
        Stop();
        string? before = Error;
        try
        {
            // Active scanning keeps the radio listening harder, so fewer AirPods broadcasts slip past (faster in-ear changes).
            var w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
            w.SignalStrengthFilter.SamplingInterval = TimeSpan.Zero;   // report every packet, no OS de-duplication
            w.Received += OnReceived;
            w.Stopped += (_, e) => { if (ReferenceEquals(w, _watcher) && e.Error != Windows.Devices.Bluetooth.BluetoothError.Success) Error = e.Error.ToString(); };
            _watcher = w;
            Error = null;
            w.Start();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            if (Error != before) Log.Write($"BLE start failed: {ex.Message}");   // once, not at every retry
        }
    }

    public void Stop()
    {
        var w = _watcher;
        _watcher = null;
        if (w == null) return;
        w.Received -= OnReceived;
        try { w.Stop(); } catch { }
    }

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
            if (status == null || IsMine?.Invoke(status) == false) continue;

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
