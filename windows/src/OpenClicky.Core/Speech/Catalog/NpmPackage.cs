// Reads one file out of a public npm package, checked the way the npm CLI checks it: the registry's ECDSA signature
// over "<name>@<version>:<integrity>", then the tarball's SHA-512 against that integrity. Used for Handy's model
// catalog (@handy-computer/models): no key of ours, nothing to maintain.

using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenClicky.Core.Speech.Catalog;

public static class NpmPackage
{
    public const string Registry = "https://registry.npmjs.org/";

    /// <summary>
    /// The registry's signing keys (https://registry.npmjs.org/-/npm/v1/keys, read on 3 December 2026), by key id:
    /// SubjectPublicKeyInfo, base64. The keys the registry publishes at the time are also accepted (after a rotation).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> KnownKeys = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SHA256:DhQ8wR5APBvFHLF/+Tc+AYvPOdTpcIDqOhxsBHRwC7U"] =
            "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEY6Ya7W++7aUPzvMTrezH6Ycx3c+HOKYCcNGybJZSCJq/fd7Qa8uuAKtdIkUQtQiEKERhAmE5lMMJhP8OkDOa2g==",
    };

    public sealed record VersionDocument
    {
        [JsonPropertyName("name")] public string Name { get; init; } = "";
        [JsonPropertyName("version")] public string Version { get; init; } = "";
        [JsonPropertyName("dist")] public Distribution Dist { get; init; } = new();
    }

    public sealed record Distribution
    {
        [JsonPropertyName("tarball")] public string Tarball { get; init; } = "";
        [JsonPropertyName("integrity")] public string Integrity { get; init; } = "";
        [JsonPropertyName("signatures")] public IReadOnlyList<RegistrySignature> Signatures { get; init; } = [];
    }

    public sealed record RegistrySignature
    {
        [JsonPropertyName("keyid")] public string KeyId { get; init; } = "";
        [JsonPropertyName("sig")] public string Sig { get; init; } = "";
    }

    private sealed record KeysDocument([property: JsonPropertyName("keys")] IReadOnlyList<RegistryKey>? Keys);

    private sealed record RegistryKey(
        [property: JsonPropertyName("keyid")] string KeyId,
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("expires")] DateTimeOffset? Expires);

    /// <summary>The latest published version's document of <paramref name="name"/>, or null.</summary>
    public static Uri LatestUrl(string name) => new(Registry + name + "/latest");

    public static Uri KeysUrl => new(Registry + "-/npm/v1/keys");

    public static VersionDocument? ParseVersion(byte[] json)
    {
        try { return JsonSerializer.Deserialize<VersionDocument>(json); }
        catch (Exception error) when (error is JsonException or NotSupportedException) { return null; }
    }

    /// <summary>Extra keys from the registry's key list (non-expired), to survive a key rotation.</summary>
    public static IReadOnlyDictionary<string, string> ParseKeys(byte[]? json, DateTimeOffset now)
    {
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        if (json is null) return keys;
        try
        {
            foreach (var key in JsonSerializer.Deserialize<KeysDocument>(json)?.Keys ?? [])
                if (key is { KeyId.Length: > 0, Key.Length: > 0 } && (key.Expires is null || key.Expires > now)) keys[key.KeyId] = key.Key;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException) { }
        return keys;
    }

    /// <summary>Null when the document is the expected package, served by the registry, and signed by it; else the reason.</summary>
    public static string? Check(VersionDocument document, string expectedName, IReadOnlyDictionary<string, string> keys)
    {
        if (document.Name != expectedName) return "paquet inattendu";
        if (VersionText.Parse(document.Version) is null) return "version illisible";
        if (!Uri.TryCreate(document.Dist.Tarball, UriKind.Absolute, out var tarball) || tarball.Scheme != Uri.UriSchemeHttps
            || tarball.Host != "registry.npmjs.org" || !tarball.AbsolutePath.StartsWith("/" + expectedName + "/-/", StringComparison.Ordinal))
            return "adresse de l’archive inattendue";
        if (!document.Dist.Integrity.StartsWith("sha512-", StringComparison.Ordinal)) return "empreinte SHA-512 absente";
        var message = Encoding.UTF8.GetBytes($"{document.Name}@{document.Version}:{document.Dist.Integrity}");
        foreach (var signature in document.Dist.Signatures)
        {
            if (!keys.TryGetValue(signature.KeyId, out var key)) continue;
            try
            {
                using var ecdsa = ECDsa.Create();
                ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
                if (ecdsa.VerifyData(message, Convert.FromBase64String(signature.Sig), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                    return null;
            }
            catch (Exception error) when (error is FormatException or CryptographicException) { }
        }
        return "signature du registre npm invalide";
    }

    /// <summary>Whether <paramref name="tarball"/> matches the "sha512-…" integrity.</summary>
    public static bool MatchesIntegrity(byte[] tarball, string integrity)
    {
        if (!integrity.StartsWith("sha512-", StringComparison.Ordinal)) return false;
        try
        {
            return CryptographicOperations.FixedTimeEquals(SHA512.HashData(tarball), Convert.FromBase64String(integrity["sha512-".Length..]));
        }
        catch (FormatException) { return false; }
    }

    /// <summary>One regular file of the .tgz (e.g. "package/catalog.json"), at most <paramref name="maxBytes"/>; null when absent.</summary>
    public static byte[]? ReadFile(byte[] tarball, string path, int maxBytes)
    {
        try
        {
            using var gzip = new GZipStream(new MemoryStream(tarball), CompressionMode.Decompress);
            using var bounded = new BoundedStream(gzip, 64L * 1024 * 1024);
            using var reader = new TarReader(bounded);
            while (reader.GetNextEntry() is { } entry)
            {
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.Name != path) continue;
                if (entry.Length > maxBytes || entry.DataStream is null) return null;
                using var copy = new MemoryStream();
                entry.DataStream.CopyTo(copy);
                return copy.ToArray();
            }
        }
        catch (Exception error) when (error is InvalidDataException or IOException or FormatException) { }
        return null;
    }

    /// <summary>Stops reading past a limit (a compressed archive that inflates without end).</summary>
    private sealed class BoundedStream(Stream inner, long limit) : Stream
    {
        private long read;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var count2 = inner.Read(buffer, offset, count);
            read += count2;
            if (read > limit) throw new InvalidDataException("archive trop grande une fois décompressée");
            return count2;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
