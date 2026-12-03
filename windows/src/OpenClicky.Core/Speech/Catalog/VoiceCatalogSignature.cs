// Verifies the detached signature of a downloaded catalog: ECDSA P-256 over SHA-256 of the manifest's exact bytes,
// IEEE P1363 (r||s) encoding. The public keys are compiled into the app; the private key only lives in the GitHub
// secret PLEY_CATALOG_SIGNING_KEY used by the catalog publishing workflow, never in the repository.

using System.Security.Cryptography;
using System.Text.Json;

namespace OpenClicky.Core.Speech.Catalog;

public static class VoiceCatalogSignature
{
    public const string Algorithm = "ecdsa-p256-sha256";

    /// <summary>
    /// The trusted public keys, by key id: base64 of the uncompressed P-256 point (0x04, X, Y; 65 bytes). Empty until the
    /// catalog signing key exists: every downloaded catalog is then refused and the embedded one is used.
    /// </summary>
    private static readonly Dictionary<string, string> BuiltInKeys = new(StringComparer.Ordinal)
    {
    };

    private static readonly object Gate = new();
    private static Dictionary<string, string> keys = new(BuiltInKeys, StringComparer.Ordinal);

    /// <summary>Whether this build trusts at least one catalog key (no key: remote catalogs are never fetched).</summary>
    public static bool HasTrustedKey
    {
        get { lock (Gate) return keys.Count > 0; }
    }

    /// <summary>Replaces the trusted keys (tests).</summary>
    internal static void UseKeysForTests(IReadOnlyDictionary<string, string>? testKeys)
    {
        lock (Gate) keys = new Dictionary<string, string>(testKeys ?? BuiltInKeys, StringComparer.Ordinal);
    }

    /// <summary>True when <paramref name="signatureFile"/> is a valid signature of <paramref name="manifest"/> by a trusted key.</summary>
    public static bool Verify(ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> signatureFile)
    {
        if (signatureFile.Length is 0 or > 4096) return false;
        VoiceCatalogSignatureFile? parsed;
        try { parsed = JsonSerializer.Deserialize<VoiceCatalogSignatureFile>(signatureFile, VoiceCatalogJson.Options); }
        catch (JsonException) { return false; }
        if (parsed is null || parsed.Algorithm != Algorithm) return false;
        string? publicKey;
        lock (Gate) publicKey = keys.GetValueOrDefault(parsed.KeyId);
        if (publicKey is null) return false;
        try
        {
            var point = Convert.FromBase64String(publicKey);
            var signature = Convert.FromBase64String(parsed.Signature);
            if (point.Length != 65 || point[0] != 0x04 || signature.Length != 64) return false;
            using var ecdsa = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = point[1..33], Y = point[33..65] },
            });
            return ecdsa.VerifyData(manifest, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception error) when (error is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Signs <paramref name="manifest"/> (tests and the signing tool; the app itself never signs).</summary>
    public static string Sign(ReadOnlySpan<byte> manifest, ECDsa key, string keyId) =>
        JsonSerializer.Serialize(new VoiceCatalogSignatureFile
        {
            KeyId = keyId,
            Algorithm = Algorithm,
            Signature = Convert.ToBase64String(key.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)),
        }, VoiceCatalogJson.Options);

    /// <summary>The uncompressed public point of <paramref name="key"/>, base64 (the form BuiltInKeys holds).</summary>
    public static string PublicPoint(ECDsa key)
    {
        var parameters = key.ExportParameters(includePrivateParameters: false);
        return Convert.ToBase64String([0x04, .. parameters.Q.X!, .. parameters.Q.Y!]);
    }
}
