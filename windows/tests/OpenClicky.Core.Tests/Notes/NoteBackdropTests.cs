using OpenClicky.Core.Notes;
using Xunit;

namespace OpenClicky.Core.Tests.Notes;

public sealed class NoteBackdropTests
{
    private static byte[] Pixels(byte r, byte g, byte b, int count) =>
        Enumerable.Range(0, count).SelectMany(_ => new byte[] { b, g, r, 255 }).ToArray();

    private static double Average(byte[] bgra)
    {
        var (sum, count) = NoteBackdrop.Accumulate(bgra);
        return sum / count;
    }

    [Fact]
    public void WhiteIsOneAndBlackIsZero()
    {
        Assert.Equal(1.0, Average(Pixels(255, 255, 255, 10)), 3);
        Assert.Equal(0.0, Average(Pixels(0, 0, 0, 10)), 3);
    }

    [Fact]
    public void ALightPageGetsDarkTextAndADarkPageLightText()
    {
        Assert.True(NoteBackdrop.WantsDarkText(Average(Pixels(0xF7, 0xF6, 0xF2, 50)), darkTextNow: false));
        Assert.False(NoteBackdrop.WantsDarkText(Average(Pixels(0x12, 0x12, 0x16, 50)), darkTextNow: true));
    }

    [Fact]
    public void InBetweenTheTextKeepsItsColour()
    {
        var middle = (NoteBackdrop.DarkTextFrom + NoteBackdrop.LightTextBelow) / 2;
        Assert.False(NoteBackdrop.WantsDarkText(middle, darkTextNow: false));
        Assert.True(NoteBackdrop.WantsDarkText(middle, darkTextNow: true));
    }

    [Fact]
    public void TheStepSkipsPixelsAndAnIncompletePixelIsIgnored()
    {
        var bgra = Pixels(255, 255, 255, 10).Concat(new byte[] { 1, 2 }).ToArray();
        Assert.Equal(10, NoteBackdrop.Accumulate(bgra).Count);
        Assert.Equal(5, NoteBackdrop.Accumulate(bgra, step: 2).Count);
        Assert.Equal(0, NoteBackdrop.Accumulate(ReadOnlySpan<byte>.Empty).Count);
    }

    [Fact]
    public void TheDarkTextIsTheNoirChoice() =>
        Assert.Equal(NoteColors.Find("noir").Hex, NoteBackdrop.DarkText);
}
