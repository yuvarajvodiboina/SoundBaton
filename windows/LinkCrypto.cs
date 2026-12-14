using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SoundBaton;

/// <summary>
/// Crypto for the Mac link. Pairing: P-256 ECDH, with the PC committing to its key first, and both
/// screens show the same 6-digit code (like Bluetooth pairing) so a stranger in the middle would be
/// noticed. The resulting 32-byte key is kept with Windows DPAPI (only this Windows user can read it).
/// Every connection then proves both sides know the key, and every message is encrypted with AES-GCM
/// under a per-session key and a sequence number, so nobody else on the network can read messages,
/// send commands or replay old ones.
/// </summary>
internal static class LinkCrypto
{
    public const string PairLabel = "SoundBaton pair v1";

    public static byte[] Hmac(byte[] key, params string[] parts) =>
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(string.Join("|", parts)));

    public static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
    public static string NewId() => Hex(RandomNumberGenerator.GetBytes(8));
    public static string NewNonce() => Hex(RandomNumberGenerator.GetBytes(16));

    public static bool SameText(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));

    /// <summary>The 6-digit code both screens show while pairing.</summary>
    public static string Code(byte[] key)
    {
        uint v = BinaryPrimitives.ReadUInt32BigEndian(Hmac(key, "code"));
        return (v % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    public const string CommitLabel = "SoundBaton pair commit v2";

    /// <summary>
    /// What the PC sends before its public key: SHA256(label || pcPub), hex. It binds the PC to its key
    /// before it sees the Mac's, so someone in the middle can't search for keys that make the codes match.
    /// </summary>
    public static string Commit(byte[] pcPub) => Hex(SHA256.HashData([.. Encoding.ASCII.GetBytes(CommitLabel), .. pcPub]));

    /// <summary>AES-GCM nonce: direction (1 = PC to Mac, 2 = Mac to PC), 3 zero bytes, then the sequence number (8 bytes, big-endian).</summary>
    private static byte[] Nonce(string dir, long seq)
    {
        var n = new byte[12];
        n[0] = dir == "p2m" ? (byte)1 : (byte)2;
        BinaryPrimitives.WriteInt64BigEndian(n.AsSpan(4), seq);
        return n;
    }

    /// <summary>Encrypts one message with the session key (AES-256-GCM): base64 of ciphertext + 16-byte tag.</summary>
    public static string Seal(byte[] session, string dir, long seq, string payload)
    {
        var plain = Encoding.UTF8.GetBytes(payload);
        var output = new byte[plain.Length + 16];
        using var gcm = new AesGcm(session, 16);
        gcm.Encrypt(Nonce(dir, seq), plain, output.AsSpan(0, plain.Length), output.AsSpan(plain.Length));
        return Convert.ToBase64String(output);
    }

    /// <summary>Decrypts and checks one message; null if it was changed, replayed or sealed with another key.</summary>
    public static string? Open(byte[] session, string dir, long seq, string sealedText)
    {
        try
        {
            var d = Convert.FromBase64String(sealedText);
            if (d.Length < 16) return null;
            var plain = new byte[d.Length - 16];
            using var gcm = new AesGcm(session, 16);
            gcm.Decrypt(Nonce(dir, seq), d.AsSpan(0, plain.Length), d.AsSpan(plain.Length), plain);
            return new UTF8Encoding(false, true).GetString(plain);
        }
        catch (Exception e) when (e is FormatException or CryptographicException or ArgumentException) { return null; }
    }

    /// <summary>New P-256 key pair; returns it and its 65-byte uncompressed public key.</summary>
    public static (ECDiffieHellman key, byte[] pub) NewKeyPair()
    {
        var k = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var q = k.ExportParameters(false).Q;
        return (k, [0x04, .. q.X!, .. q.Y!]);
    }

    /// <summary>Shared pairing key = SHA256(ECDH x || label || macPub || pcPub), same as the Mac computes.</summary>
    public static byte[] DeriveKey(ECDiffieHellman mine, byte[] pcPub, byte[] macPub)
    {
        if (macPub.Length != 65 || macPub[0] != 0x04) throw new CryptographicException("bad Mac public key");
        using var other = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = macPub[1..33], Y = macPub[33..65] },
        });
        byte[] append = [.. Encoding.ASCII.GetBytes(PairLabel), .. macPub, .. pcPub];
        return mine.DeriveKeyFromHash(other.PublicKey, HashAlgorithmName.SHA256, null, append);
    }

    // ---- DPAPI (CurrentUser) ----

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob input, string? descr, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr descr, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    private const int UiForbidden = 0x1;

    private static byte[]? Run(byte[] data, bool protect)
    {
        var h = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var input = new Blob { Size = data.Length, Data = h.AddrOfPinnedObject() };
            bool ok = protect
                ? CryptProtectData(ref input, "SoundBaton Mac link", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok) return null;
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally { LocalFree(output.Data); }
        }
        finally { h.Free(); }
    }

    public static string Protect(byte[] secret) => Convert.ToBase64String(Run(secret, true) ?? throw new CryptographicException("DPAPI failed"));

    public static byte[]? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        try { return Run(Convert.FromBase64String(stored), false); } catch { return null; }
    }
}
