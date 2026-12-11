using System.Security.Cryptography;

namespace SoundBaton;

/// <summary>Checks the release signature on update info.</summary>
internal static class ReleaseCheck
{
    // Public half of the release signing key (tools/release-sign.swift). Raw X||Y, base64.
    public const string PublicKey = "kif98H67u2Zpsa8uws/AudHXNoLT00qrMMUfRDu+nNZJitmrvud8OffDgOpvU13wEPATCZAAjxZkvTG3Ana54A==";

    public static bool Verify(byte[] data, string sigB64)
    {
        try
        {
            var pub = Convert.FromBase64String(PublicKey);
            var sig = Convert.FromBase64String(sigB64);
            if (pub.Length != 64 || sig.Length != 64) return false;
            using var ec = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = pub[..32], Y = pub[32..] },
            });
            return ec.VerifyData(data, sig, HashAlgorithmName.SHA256);
        }
        catch { return false; }
    }
}
