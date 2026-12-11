using System.Security.Cryptography;

namespace SoundBaton;

/// <summary>Checks for updates that need no app state: the release signature and the .NET runtime.</summary>
internal static class ReleaseCheck
{
    // Public half of the release signing key (tools/release-sign.swift). Raw X||Y, base64.
    public const string PublicKey = "kif98H67u2Zpsa8uws/AudHXNoLT00qrMMUfRDu+nNZJitmrvud8OffDgOpvU13wEPATCZAAjxZkvTG3Ana54A==";

    /// <summary>True when the .NET Desktop Runtime with this major version is installed.</summary>
    public static bool HasDesktopRuntime(int major)
    {
        if (Environment.Version.Major == major) return true;
        foreach (var root in new[] { Environment.GetEnvironmentVariable("DOTNET_ROOT"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet") })
        {
            if (string.IsNullOrEmpty(root)) continue;
            var dir = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App");
            try { if (Directory.Exists(dir) && Directory.EnumerateDirectories(dir, $"{major}.*").Any()) return true; } catch { }
        }
        return false;
    }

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
