using System.Text;
using OpenClicky.Core.Sync;
using Xunit;

namespace OpenClicky.Core.Tests.Sync;

public sealed class SyncCryptoTests
{
    private static readonly byte[] Salt = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();

    [Fact]
    public void ASealedFileOpensWithTheSameKeyAndContextOnly()
    {
        var key = SyncCrypto.DeriveKey("une phrase secrète", Salt, 1_000);
        var plain = Encoding.UTF8.GetBytes("Notes de réunion : budget 2027");
        var sealedBytes = SyncCrypto.Seal(key, plain, "device:a:b");
        Assert.DoesNotContain("budget", Encoding.UTF8.GetString(sealedBytes));
        Assert.Equal(plain, SyncCrypto.Open(key, sealedBytes, "device:a:b"));
        Assert.Null(SyncCrypto.Open(key, sealedBytes, "device:a:c"));
        Assert.Null(SyncCrypto.Open(SyncCrypto.DeriveKey("une autre phrase", Salt, 1_000), sealedBytes, "device:a:b"));
    }

    [Fact]
    public void AChangedByteIsRefused()
    {
        var key = SyncCrypto.DeriveKey("une phrase secrète", Salt, 1_000);
        var sealedBytes = SyncCrypto.Seal(key, Encoding.UTF8.GetBytes("contenu"), "x");
        for (var index = 0; index < sealedBytes.Length; index += 3)
        {
            var copy = (byte[])sealedBytes.Clone();
            copy[index] ^= 0x40;
            Assert.Null(SyncCrypto.Open(key, copy, "x"));
        }
        Assert.Null(SyncCrypto.Open(key, [1, 2, 3], "x"));
    }

    [Fact]
    public void TheSamePassphraseGivesTheSameKeyWhateverItsUnicodeForm()
    {
        var composed = SyncCrypto.DeriveKey("café crème", Salt, 1_000);
        var decomposed = SyncCrypto.DeriveKey("café crème", Salt, 1_000);
        Assert.Equal(composed, decomposed);
        Assert.NotEqual(composed, SyncCrypto.DeriveKey("café crème", Salt.Reverse().ToArray(), 1_000));
    }

    [Fact]
    public void AShortPassphraseIsRefused()
    {
        Assert.NotNull(SyncCrypto.CheckPassphrase(""));
        Assert.NotNull(SyncCrypto.CheckPassphrase("court"));
        Assert.NotNull(SyncCrypto.CheckPassphrase("   abc   "));
        Assert.Null(SyncCrypto.CheckPassphrase("le chat dort au soleil"));
    }

    [Fact]
    public void ANewerFormatIsRecognised()
    {
        var key = SyncCrypto.DeriveKey("une phrase secrète", Salt, 1_000);
        var sealedBytes = SyncCrypto.Seal(key, [1], "x");
        Assert.False(SyncCrypto.IsNewerFormat(sealedBytes));
        sealedBytes[8] = 2;
        Assert.True(SyncCrypto.IsNewerFormat(sealedBytes));
        Assert.Null(SyncCrypto.Open(key, sealedBytes, "x"));
    }
}
