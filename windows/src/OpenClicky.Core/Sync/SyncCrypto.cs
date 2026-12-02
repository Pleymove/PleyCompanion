//
//  SyncCrypto.cs
//  PleyCompanion (Pley Sync)
//
//  Everything Pley Sync puts in the shared folder is encrypted on this PC before it leaves it, with a key only the
//  person's PCs know: the cloud service (OneDrive, Dropbox, Google Drive…), a NAS or Syncthing only ever see random
//  bytes. The key is derived from a passphrase typed once on each PC (PBKDF2-SHA256, 600 000 rounds, a random salt
//  kept in the folder's pleysync.json), then kept on this PC protected for the Windows account (DPAPI, ISyncKeyProtector).
//  Each file is sealed with AES-256-GCM: a file changed by anyone without the key is refused, never half read.
//
//  Only the .NET libraries: no package, no service, no account.
//

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace OpenClicky.Core.Sync;

/// <summary>Keeps the folder's key on this PC (Windows: DPAPI for the current user; tests: nothing).</summary>
public interface ISyncKeyProtector
{
    byte[] Protect(byte[] data);

    /// <summary>Throws when the data can't be read back (another account, another PC, a damaged file).</summary>
    byte[] Unprotect(byte[] data);
}

/// <summary>No protection (tests and the CI probe only).</summary>
public sealed class PlainSyncKeyProtector : ISyncKeyProtector
{
    public static readonly PlainSyncKeyProtector Instance = new();
    public byte[] Protect(byte[] data) => data;
    public byte[] Unprotect(byte[] data) => data;
}

public static class SyncHash
{
    /// <summary>A short fingerprint of an item's content (128 bits of SHA-256, hex).</summary>
    public static string Of(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16)).ToLowerInvariant();
}

public static class SyncCrypto
{
    public const int KeyBytes = 32;
    public const int SaltBytes = 16;
    public const int DefaultIterations = 600_000;
    public const int MinIterations = 1_000;
    public const int MaxIterations = 10_000_000;
    public const int MinPassphraseLength = 8;
    public const int MaxPassphraseLength = 1_000;

    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private static readonly byte[] Magic = "PLEYSYNC"u8.ToArray();
    private const byte FormatVersion = 1;

    /// <summary>The largest file read back (compressed and sealed), and the largest content once inflated.</summary>
    public const int MaxSealedBytes = 64 * 1024 * 1024;
    public const int MaxPlainBytes = 256 * 1024 * 1024;

    /// <summary>Why a passphrase can't be used (French), null when it can.</summary>
    public static string? CheckPassphrase(string? passphrase)
    {
        if (string.IsNullOrEmpty(passphrase) || passphrase.Trim().Length < MinPassphraseLength)
            return $"La phrase secrète doit avoir au moins {MinPassphraseLength} caractères. Une courte phrase facile à retenir convient bien.";
        if (passphrase.Length > MaxPassphraseLength) return "La phrase secrète est trop longue.";
        return null;
    }

    public static byte[] NewSalt() => RandomNumberGenerator.GetBytes(SaltBytes);

    /// <summary>The folder's key from the passphrase (slow on purpose: about half a second).</summary>
    public static byte[] DeriveKey(string passphrase, byte[] salt, int iterations)
    {
        if (iterations is < MinIterations or > MaxIterations) throw new ArgumentOutOfRangeException(nameof(iterations));
        // The passphrase as typed: no trimming, so two PCs never derive different keys from the same text.
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase.Normalize(NormalizationForm.FormC)), salt, iterations, HashAlgorithmName.SHA256, KeyBytes);
    }

    /// <summary>Compresses then seals <paramref name="plain"/>; <paramref name="context"/> (the file's role and owner) is
    /// bound to it, so a sealed file can't be passed off as another.</summary>
    public static byte[] Seal(byte[] key, byte[] plain, string context)
    {
        byte[] compressed;
        using (var buffer = new MemoryStream())
        {
            using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true)) gzip.Write(plain);
            compressed = buffer.ToArray();
        }
        var header = Header();
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var cipher = new byte[compressed.Length];
        var tag = new byte[TagBytes];
        using (var aes = new AesGcm(key, TagBytes)) aes.Encrypt(nonce, compressed, cipher, tag, Associated(header, context));
        var sealedBytes = new byte[header.Length + NonceBytes + TagBytes + cipher.Length];
        header.CopyTo(sealedBytes, 0);
        nonce.CopyTo(sealedBytes, header.Length);
        tag.CopyTo(sealedBytes, header.Length + NonceBytes);
        cipher.CopyTo(sealedBytes, header.Length + NonceBytes + TagBytes);
        return sealedBytes;
    }

    /// <summary>Opens a sealed file; null when it isn't one, was sealed with another key or for another context, or was
    /// changed. Never throws on bad content.</summary>
    public static byte[]? Open(byte[] key, byte[] sealedBytes, string context)
    {
        var header = Header();
        if (sealedBytes.Length < header.Length + NonceBytes + TagBytes || sealedBytes.Length > MaxSealedBytes) return null;
        if (!sealedBytes.AsSpan(0, Magic.Length).SequenceEqual(Magic)) return null;
        // A newer format: not read (the app says to update it).
        if (sealedBytes[Magic.Length] != FormatVersion) return null;
        var nonce = sealedBytes.AsSpan(header.Length, NonceBytes);
        var tag = sealedBytes.AsSpan(header.Length + NonceBytes, TagBytes);
        var cipher = sealedBytes.AsSpan(header.Length + NonceBytes + TagBytes);
        var compressed = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(nonce, cipher, tag, compressed, Associated(header, context));
        }
        catch (CryptographicException)
        {
            return null;
        }
        try
        {
            using var gzip = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = gzip.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (plain.Length + read > MaxPlainBytes) return null;
                plain.Write(chunk, 0, read);
            }
            return plain.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Whether a sealed file is of a newer format than this app reads.</summary>
    public static bool IsNewerFormat(byte[] sealedBytes) =>
        sealedBytes.Length > Magic.Length && sealedBytes.AsSpan(0, Magic.Length).SequenceEqual(Magic) && sealedBytes[Magic.Length] > FormatVersion;

    private static byte[] Header()
    {
        var header = new byte[Magic.Length + 1];
        Magic.CopyTo(header, 0);
        header[Magic.Length] = FormatVersion;
        return header;
    }

    private static byte[] Associated(byte[] header, string context) => [.. header, .. Encoding.UTF8.GetBytes(context)];
}
