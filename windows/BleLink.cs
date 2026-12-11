using System.Collections.Concurrent;
using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace SoundBaton;

/// <summary>
/// The Mac link over Bluetooth LE instead of Wi-Fi. SoundBaton on the Mac is a small GATT server:
///   rx   (write)  this PC sends its text lines here
///   tx   (notify) the Mac's lines arrive here
///   info (read)   "SOUNDBATON-MAC2 0 macId base64name"
/// This wraps it as a Stream, so the same handshake and signed messages run over it unchanged.
/// </summary>
internal sealed class BleStream : Stream
{
    public static readonly Guid Service = Guid.Parse("5B1D0001-2B6E-4C1F-9A0A-50D7B41D6E01");
    private static readonly Guid RxId = Guid.Parse("5B1D0002-2B6E-4C1F-9A0A-50D7B41D6E01");
    private static readonly Guid TxId = Guid.Parse("5B1D0003-2B6E-4C1F-9A0A-50D7B41D6E01");
    public static readonly Guid InfoId = Guid.Parse("5B1D0004-2B6E-4C1F-9A0A-50D7B41D6E01");

    private readonly BluetoothLEDevice _dev;
    private readonly GattSession? _session;
    private readonly GattCharacteristic _rx, _tx;
    private readonly BlockingCollection<byte[]> _in = new();
    private byte[] _cur = Array.Empty<byte>();
    private int _pos;
    private int _chunk;
    private bool _closed;

    private BleStream(BluetoothLEDevice dev, GattSession? session, GattCharacteristic rx, GattCharacteristic tx)
    {
        _dev = dev; _session = session; _rx = rx; _tx = tx;
        _chunk = Math.Max(20, (session?.MaxPduSize ?? 23) - 3);
        if (session != null) session.MaxPduSizeChanged += (s, _) => _chunk = Math.Max(20, s.MaxPduSize - 3);
        _tx.ValueChanged += OnValue;
        _dev.ConnectionStatusChanged += OnStatus;
    }

    private void OnValue(GattCharacteristic c, GattValueChangedEventArgs e)
    {
        try
        {
            var b = new byte[e.CharacteristicValue.Length];
            using (var r = DataReader.FromBuffer(e.CharacteristicValue)) r.ReadBytes(b);
            if (!_in.IsAddingCompleted) _in.Add(b);
        }
        catch { }
    }

    private void OnStatus(BluetoothLEDevice d, object _)
    {
        try { if (d.ConnectionStatus == BluetoothConnectionStatus.Disconnected) _in.CompleteAdding(); } catch { }
    }

    /// <summary>Connects to SoundBaton on a Mac at this Bluetooth address.</summary>
    public static BleStream Open(ulong address)
    {
        var dev = BluetoothLEDevice.FromBluetoothAddressAsync(address).AsTask().Wait2(8000)
                  ?? throw new Exception("Bluetooth: the Mac isn't reachable");
        try
        {
            GattSession? session = null;
            try
            {
                session = GattSession.FromDeviceIdAsync(dev.BluetoothDeviceId).AsTask().Wait2(5000);
                if (session != null) session.MaintainConnection = true;
            }
            catch { }
            var (rx, tx, _) = Characteristics(dev);
            var st = tx.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask().Wait2(8000);
            if (st != GattCommunicationStatus.Success) throw new Exception($"Bluetooth: couldn't subscribe ({st})");
            return new BleStream(dev, session, rx, tx);
        }
        catch { dev.Dispose(); throw; }
    }

    private static (GattCharacteristic rx, GattCharacteristic tx, GattCharacteristic info) Characteristics(BluetoothLEDevice dev)
    {
        // Windows can hand back a stale or half-read copy of the Mac's services, so try fresh first,
        // open the service for shared access, and retry once before giving up. Logs what it saw.
        string seen = "";
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var mode = attempt == 1 ? BluetoothCacheMode.Cached : BluetoothCacheMode.Uncached;
            var sr = dev.GetGattServicesForUuidAsync(Service, mode).AsTask().Wait2(10000);
            if (sr == null) { seen = "services: timed out"; continue; }
            if (sr.Status != GattCommunicationStatus.Success || sr.Services.Count == 0) { seen = $"services: {sr.Status}, {sr.Services?.Count ?? 0} found"; Thread.Sleep(500); continue; }
            foreach (var svc in sr.Services)
            {
                try { svc.OpenAsync(GattSharingMode.SharedReadAndWrite).AsTask().Wait(5000); } catch { }
                var cr = svc.GetCharacteristicsAsync(mode).AsTask().Wait2(8000);
                if (cr == null) { seen = "characteristics: timed out"; continue; }
                var cs = cr.Characteristics ?? (IReadOnlyList<GattCharacteristic>)Array.Empty<GattCharacteristic>();
                seen = $"characteristics: {cr.Status}, [{string.Join(",", cs.Select(c => c.Uuid.ToString()[..8]))}] ({mode})";
                var rx = cs.FirstOrDefault(c => c.Uuid == RxId);
                var tx = cs.FirstOrDefault(c => c.Uuid == TxId);
                var info = cs.FirstOrDefault(c => c.Uuid == InfoId);
                if (rx != null && tx != null && info != null) return (rx, tx, info);
            }
            Thread.Sleep(500);
        }
        Log.Write($"Bluetooth: SoundBaton service on the Mac looked incomplete; {seen}");
        throw new Exception("Bluetooth: SoundBaton's service is incomplete");
    }

    /// <summary>Scans for Macs running SoundBaton (about 4 s) and reads who each one is.</summary>
    public static List<FoundMac> Discover(string? onlyId)
    {
        var addrs = new ConcurrentDictionary<ulong, short>();
        var w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        w.AdvertisementFilter.Advertisement.ServiceUuids.Add(Service);
        w.Received += (_, e) => addrs[e.BluetoothAddress] = e.RawSignalStrengthInDBm;
        try { w.Start(); Thread.Sleep(4000); } finally { try { w.Stop(); } catch { } }

        var found = new List<FoundMac>();
        foreach (var a in addrs.OrderByDescending(x => x.Value).Select(x => x.Key))
        {
            try
            {
                using var dev = BluetoothLEDevice.FromBluetoothAddressAsync(a).AsTask().Wait2(8000);
                if (dev == null) continue;
                var (_, _, info) = Characteristics(dev);
                var r = info.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask().Wait2(5000);
                if (r == null || r.Status != GattCommunicationStatus.Success) continue;
                var b = new byte[r.Value.Length];
                using (var rd = DataReader.FromBuffer(r.Value)) rd.ReadBytes(b);
                var p = Encoding.ASCII.GetString(b).Trim().Split(' ');
                if (p.Length < 4 || p[0] != "SOUNDBATON-MAC2") continue;
                if (onlyId != null && p[2] != onlyId) continue;
                string name;
                try { name = LinkText.CleanName(Encoding.UTF8.GetString(Convert.FromBase64String(p[3]))); } catch { name = "Mac"; }
                found.Add(new FoundMac(p[2], name, null, a));
                if (onlyId != null) break;
            }
            catch (Exception ex)
            {
                var inner = ex is AggregateException ag ? ag.Flatten().InnerExceptions[0] : ex;
                Log.Write($"Bluetooth discovery: {a:X12}: {inner.GetType().Name}: {inner.Message} (0x{inner.HResult:X8}) at {inner.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
            }
        }
        return found;
    }

    public override int ReadTimeout { get; set; } = Timeout.Infinite;
    public override bool CanTimeout => true;
    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_pos >= _cur.Length)
        {
            if (_in.IsCompleted) return 0;
            try
            {
                if (!_in.TryTake(out var next, ReadTimeout)) throw new IOException("Bluetooth: no data in time");
                _cur = next; _pos = 0;
            }
            catch (InvalidOperationException) { return 0; }   // completed while waiting
        }
        int n = Math.Min(count, _cur.Length - _pos);
        Array.Copy(_cur, _pos, buffer, offset, n);
        _pos += n;
        return n;
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        if (_closed) throw new IOException("Bluetooth link closed");
        for (int i = 0; i < count; i += _chunk)
        {
            int n = Math.Min(_chunk, count - i);
            using var w = new DataWriter();
            w.WriteBytes(buffer.AsSpan(offset + i, n).ToArray());
            var r = _rx.WriteValueWithResultAsync(w.DetachBuffer(), GattWriteOption.WriteWithResponse).AsTask().Wait2(8000);
            if (r == null) throw new IOException("Bluetooth write timed out");
            if (r.Status != GattCommunicationStatus.Success) throw new IOException($"Bluetooth write failed ({r.Status}{(r.ProtocolError is byte pe ? $", ATT 0x{pe:X2}" : "")})");
        }
    }

    public override void Flush() { }
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (!_closed && disposing)
        {
            _closed = true;
            try { _tx.ValueChanged -= OnValue; } catch { }
            // Unsubscribe so the Mac knows this connection is over (it can't tell otherwise).
            try { _tx.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.None).AsTask().Wait(1500); } catch { }
            try { _dev.ConnectionStatusChanged -= OnStatus; } catch { }
            try { _in.CompleteAdding(); } catch { }
            try { _session?.Dispose(); } catch { }
            try { _dev.Dispose(); } catch { }
        }
        base.Dispose(disposing);
    }
}

internal static class TaskWait
{
    /// <summary>Waits for a WinRT task with a timeout; null on timeout.</summary>
    public static T? Wait2<T>(this Task<T> t, int ms) where T : class => t.Wait(ms) ? t.Result : null;
    public static GattCommunicationStatus Wait2(this Task<GattCommunicationStatus> t, int ms) =>
        t.Wait(ms) ? t.Result : GattCommunicationStatus.Unreachable;
}
