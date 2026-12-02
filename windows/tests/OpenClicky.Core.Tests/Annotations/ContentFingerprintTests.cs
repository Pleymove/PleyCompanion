using OpenClicky.Core.Annotations;
using Xunit;

namespace OpenClicky.Core.Tests.Annotations;

public sealed class ContentFingerprintTests
{
    /// <summary>Une zone de « texte » : des lignes de traits sombres sur fond clair, décalées de <paramref name="shift"/> pixels.</summary>
    private static byte[] Lines(int width, int height, int shift = 0, int noise = 0, int brightness = 0, int seed = 1)
    {
        var random = new Random(seed);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var row = y + shift;
            var inLine = row % 18 is >= 4 and < 12;
            for (var x = 0; x < width; x++)
            {
                var word = (x / 9 + row / 18) % 5 != 0;
                var value = inLine && word && x % 9 < 7 ? 40 : 235;
                value = Math.Clamp(value + brightness + (noise == 0 ? 0 : random.Next(-noise, noise + 1)), 0, 255);
                var at = (y * width + x) * 4;
                pixels[at] = pixels[at + 1] = pixels[at + 2] = (byte)value;
                pixels[at + 3] = 255;
            }
        }
        return pixels;
    }

    private static byte[] Flat(int width, int height, byte value, int noise = 0)
    {
        var random = new Random(3);
        var pixels = new byte[width * height * 4];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            var v = (byte)Math.Clamp(value + (noise == 0 ? 0 : random.Next(-noise, noise + 1)), 0, 255);
            pixels[index] = pixels[index + 1] = pixels[index + 2] = v;
            pixels[index + 3] = 255;
        }
        return pixels;
    }

    [Fact]
    public void TheSameContentMatchesItself()
    {
        var first = ContentFingerprint.Of(Lines(120, 80), 120, 80);
        var again = ContentFingerprint.Of(Lines(120, 80), 120, 80);
        Assert.True(first.IsReliable);
        Assert.Equal(0, first.Distance(again));
        Assert.True(first.Matches(again));
    }

    [Fact]
    public void RenderingNoiseDoesNotChangeTheContent()
    {
        var clean = ContentFingerprint.Of(Lines(120, 80), 120, 80);
        var noisy = ContentFingerprint.Of(Lines(120, 80, noise: 4, seed: 7), 120, 80);
        Assert.True(clean.Matches(noisy));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(18)]
    [InlineData(54)]
    public void ScrolledContentDoesNotMatch(int shift)
    {
        var before = ContentFingerprint.Of(Lines(120, 80), 120, 80);
        var after = ContentFingerprint.Of(Lines(120, 80, shift), 120, 80);
        Assert.False(before.Matches(after));
    }

    [Fact]
    public void ADarkerOrLighterAreaDoesNotMatch()
    {
        var before = ContentFingerprint.Of(Lines(120, 80), 120, 80);
        var dimmed = ContentFingerprint.Of(Lines(120, 80, brightness: -60), 120, 80);
        Assert.False(before.Matches(dimmed));
    }

    [Fact]
    public void AnAlmostUniformAreaIsNotReliable()
    {
        var plain = ContentFingerprint.Of(Flat(100, 60, 128, noise: 3), 100, 60);
        Assert.False(plain.IsReliable);
        Assert.True(ContentFingerprint.Of(Lines(100, 60), 100, 60).IsReliable);
    }

    [Fact]
    public void TinyAreasStillGiveAFingerprint()
    {
        var small = ContentFingerprint.Of(Lines(10, 7), 10, 7);
        Assert.True(small.Matches(ContentFingerprint.Of(Lines(10, 7), 10, 7)));
    }

    [Fact]
    public void ABufferSmallerThanTheImageIsRefused()
    {
        Assert.Throws<ArgumentException>(() => ContentFingerprint.Of(new byte[10], 4, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => ContentFingerprint.Of(Array.Empty<byte>(), 0, 4));
    }
}

public sealed class BlindContentCheckTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 7, 0, 0, TimeSpan.Zero);
    private static ContentFingerprint Content(int shift = 0)
    {
        var pixels = new byte[64 * 48 * 4];
        for (var y = 0; y < 48; y++)
        for (var x = 0; x < 64; x++)
        {
            var v = (byte)(((x / 8 + (y + shift) / 8) % 2 == 0) ? 30 : 220);
            var at = (y * 64 + x) * 4;
            pixels[at] = pixels[at + 1] = pixels[at + 2] = v;
        }
        return ContentFingerprint.Of(pixels, 64, 48);
    }

    [Fact]
    public void NoInputNoSample()
    {
        var check = new BlindContentCheck(Content());
        Assert.True(check.Shows(null, T0, () => throw new InvalidOperationException("no sample without input")));
        Assert.Equal(0, check.Samples);
    }

    [Fact]
    public void AnInputHidesAtOnceThenTheUnchangedContentShowsAgain()
    {
        var check = new BlindContentCheck(Content());
        var input = T0;
        Assert.False(check.Shows(input, input + TimeSpan.FromMilliseconds(40), () => throw new InvalidOperationException("too early")));
        Assert.True(check.Shows(input, input + TimeSpan.FromMilliseconds(200), () => Content()));
        Assert.Equal(1, check.Samples);
        // The same input is not judged twice: no new sample.
        Assert.True(check.Shows(input, input + TimeSpan.FromSeconds(5), () => throw new InvalidOperationException("judged already")));
    }

    [Fact]
    public void ChangedContentStaysHiddenWithoutSamplingAgainUntilTheNextInput()
    {
        var check = new BlindContentCheck(Content());
        Assert.False(check.Shows(T0, T0 + TimeSpan.FromMilliseconds(200), () => Content(shift: 8)));
        for (var second = 1; second < 10; second++)
            Assert.False(check.Shows(T0, T0 + TimeSpan.FromSeconds(second), () => throw new InvalidOperationException("no continuous sampling")));
        Assert.Equal(1, check.Samples);

        // Scrolled back: the next input finds the content of the start again.
        var back = T0 + TimeSpan.FromSeconds(10);
        Assert.True(check.Shows(back, back + TimeSpan.FromMilliseconds(200), () => Content()));
        Assert.Equal(2, check.Samples);
    }

    [Fact]
    public void SamplesAreSpacedEvenWhenInputsFollowEachOther()
    {
        var check = new BlindContentCheck(Content());
        Assert.True(check.Shows(T0, T0 + TimeSpan.FromMilliseconds(160), () => Content()));
        var second = T0 + TimeSpan.FromMilliseconds(170);
        Assert.False(check.Shows(second, second + TimeSpan.FromMilliseconds(160), () => throw new InvalidOperationException("closer than Spacing")));
        Assert.True(check.Shows(second, T0 + TimeSpan.FromMilliseconds(700), () => Content()));
        Assert.Equal(2, check.Samples);
    }

    [Fact]
    public void AnAreaThatCannotBeReadNowStaysHiddenAndIsReadLater()
    {
        var check = new BlindContentCheck(Content());
        Assert.False(check.Shows(T0, T0 + TimeSpan.FromMilliseconds(200), () => null));
        Assert.Equal(0, check.Samples);
        Assert.True(check.Shows(T0, T0 + TimeSpan.FromMilliseconds(500), () => Content()));
        Assert.Equal(1, check.Samples);
    }
}
