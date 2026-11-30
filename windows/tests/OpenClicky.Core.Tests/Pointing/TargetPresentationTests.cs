// How the cursor shows its target (0.13.0): ripple, frame, search ring or not found.

using OpenClicky.Core.Companion;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.Pointing;

public class TargetPresentationTests
{
    private static readonly ScreenRect Screen = new(0, 0, 1920, 1080);
    private static readonly ScreenRect Button = new(100, 200, 80, 30);

    [Fact]
    public void APlainPointLooksAsPointingAlwaysDid()
    {
        var plain = TargetPresentation.Decide("save button", null, null, Screen);
        Assert.Equal(TargetMark.Ripple, plain.Mark);
        Assert.Equal("save button", plain.BubbleText);
        Assert.True(plain.ShowsClickRipple);
        Assert.Null(plain.FrameRect);

        var wordless = TargetPresentation.Decide(" ", null, null, Screen, phraseIndex: 0);
        Assert.Equal("C'est ici", wordless.BubbleText);
        Assert.Equal("Juste là", TargetPresentation.Decide(null, null, null, Screen, phraseIndex: 1).BubbleText);
    }

    [Fact]
    public void ASureTargetWithARectangleIsFramed()
    {
        var sure = TargetPresentation.Decide(null, Button, PointingConfidence.High, Screen, scale: 1.5);
        Assert.Equal(TargetMark.Frame, sure.Mark);
        Assert.Equal(1, sure.Emphasis);
        Assert.Equal("C'est ici", sure.BubbleText);
        Assert.Equal(new ScreenRect(92.5, 192.5, 95, 45), sure.FrameRect);
        Assert.True(sure.ShowsClickRipple);
    }

    [Fact]
    public void ASureTargetWithoutARectangleRipples()
    {
        var sure = TargetPresentation.Decide("Envoyer", null, PointingConfidence.High, Screen);
        Assert.Equal(TargetMark.Ripple, sure.Mark);
        Assert.Equal("Envoyer", sure.BubbleText);
    }

    [Fact]
    public void AFairlySureTargetIsShownMoreSoftly()
    {
        var framed = TargetPresentation.Decide(null, Button, PointingConfidence.Medium, Screen);
        Assert.Equal(TargetMark.Frame, framed.Mark);
        Assert.Equal(0.7, framed.Emphasis);
        Assert.Equal("Juste là", framed.BubbleText);
        Assert.Equal(TargetMark.Ripple, TargetPresentation.Decide(null, null, PointingConfidence.Medium, Screen).Mark);
    }

    [Fact]
    public void AGuessGetsTheSearchRingAndNeverAClick()
    {
        var guess = TargetPresentation.Decide("save button", Button, PointingConfidence.Low, Screen);
        Assert.Equal(TargetMark.SearchRing, guess.Mark);
        Assert.Equal("Je pense que c'est ici", guess.BubbleText);
        Assert.False(guess.ShowsClickRipple);
        Assert.Null(guess.FrameRect);
    }

    [Fact]
    public void NothingFoundSaysSo()
    {
        var missing = TargetPresentation.Decide("save", Button, PointingConfidence.High, Screen, found: false);
        Assert.Equal(TargetMark.NotFound, missing.Mark);
        Assert.Equal("Je ne le trouve pas", missing.BubbleText);
        Assert.False(missing.ShowsClickRipple);
    }

    [Fact]
    public void TheFrameStaysOnItsScreen()
    {
        var corner = TargetPresentation.FrameAround(new ScreenRect(1890, -3, 40, 20), Screen, 2);
        Assert.Equal(1880, corner.X);
        Assert.Equal(0, corner.Y);
        Assert.Equal(1920, corner.Right);
        Assert.Equal(27, corner.Bottom);

        var secondScreen = new ScreenRect(1920, 0, 2560, 1440);
        var onIt = TargetPresentation.FrameAround(new ScreenRect(1921, 10, 50, 50), secondScreen);
        Assert.Equal(1920, onIt.X);
        Assert.Equal(5, onIt.Y);
    }

    [Fact]
    public void AnEmptyRectangleIsOnlyAPoint()
    {
        var flat = TargetPresentation.Decide(null, new ScreenRect(10, 10, 0, 0), PointingConfidence.High, Screen);
        Assert.Equal(TargetMark.Ripple, flat.Mark);
    }
}
