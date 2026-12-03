// How the cursor shows its target (0.13.0-beta.2): point, frame, zone or not found, never more precise than it was told.

using OpenClicky.Core.Companion;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.Pointing;

public class TargetPresentationTests
{
    private static readonly ScreenRect Screen = new(0, 0, 1920, 1080);
    private static readonly ScreenRect Button = new(100, 200, 80, 30);

    [Fact]
    public void APlainPointIsTouchedByTheTipWithoutAFrame()
    {
        var plain = TargetPresentation.Decide("save button", null, null, Screen);
        Assert.Equal(TargetMark.Point, plain.Mark);
        Assert.Equal("save button", plain.BubbleText);
        Assert.True(plain.ShowsClickRipple);
        Assert.Null(plain.FrameRect);

        var wordless = TargetPresentation.Decide(" ", null, null, Screen, phraseIndex: 0);
        Assert.Equal("C’est ici", wordless.BubbleText);
        Assert.Equal("Juste là", TargetPresentation.Decide(null, null, null, Screen, phraseIndex: 1).BubbleText);
    }

    [Fact]
    public void ASureTargetWithARectangleIsFramed()
    {
        var sure = TargetPresentation.Decide(null, Button, PointingConfidence.High, Screen, scale: 1.5);
        Assert.Equal(TargetMark.Frame, sure.Mark);
        Assert.Equal(1, sure.Emphasis);
        Assert.Equal("C’est ici", sure.BubbleText);
        Assert.Equal(new ScreenRect(94, 194, 92, 42), sure.FrameRect);
        Assert.True(sure.ShowsClickRipple);
    }

    [Fact]
    public void ASureTargetWithoutARectangleIsOnlyAPoint()
    {
        var sure = TargetPresentation.Decide("Envoyer", null, PointingConfidence.High, Screen);
        Assert.Equal(TargetMark.Point, sure.Mark);
        Assert.Equal("Envoyer", sure.BubbleText);
    }

    [Fact]
    public void AFairlySureTargetIsShownMoreSoftly()
    {
        var framed = TargetPresentation.Decide(null, Button, PointingConfidence.Medium, Screen);
        Assert.Equal(TargetMark.Frame, framed.Mark);
        Assert.Equal(0.7, framed.Emphasis);
        Assert.Equal("Juste là", framed.BubbleText);
        Assert.Equal(TargetMark.Point, TargetPresentation.Decide(null, null, PointingConfidence.Medium, Screen).Mark);
    }

    [Fact]
    public void AGuessIsAZoneAndNeverAClick()
    {
        var guess = TargetPresentation.Decide("save button", Button, PointingConfidence.Low, Screen);
        Assert.Equal(TargetMark.Zone, guess.Mark);
        Assert.Equal("Je pense que c’est ici", guess.BubbleText);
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
        Assert.Equal(1882, corner.X);
        Assert.Equal(0, corner.Y);
        Assert.Equal(1920, corner.Right);
        Assert.Equal(25, corner.Bottom);

        var secondScreen = new ScreenRect(1920, 0, 2560, 1440);
        var onIt = TargetPresentation.FrameAround(new ScreenRect(1921, 10, 50, 50), secondScreen);
        Assert.Equal(1920, onIt.X);
        Assert.Equal(6, onIt.Y);
    }

    [Fact]
    public void AnEmptyRectangleIsOnlyAPoint()
    {
        var flat = TargetPresentation.Decide(null, new ScreenRect(10, 10, 0, 0), PointingConfidence.High, Screen);
        Assert.Equal(TargetMark.Point, flat.Mark);
    }

    [Fact]
    public void AnEstimateWithARadiusShowsAZoneOfThatSize()
    {
        var zone = TargetPresentation.Decide(new PointingTarget(new ScreenPoint(300, 300), Screen, "Envoyer", ZoneRadius: 120), scale: 2);
        Assert.Equal(TargetMark.Zone, zone.Mark);
        Assert.Equal(60, zone.ZoneRadius);
        Assert.Equal("Je pense que c’est ici", zone.BubbleText);
        Assert.False(zone.ShowsClickRipple);
        Assert.Equal(TargetPresentation.DefaultZoneRadiusDips, TargetPresentation.Decide(null, null, PointingConfidence.Low, Screen).ZoneRadius);
        Assert.Equal(TargetPresentation.MaxZoneRadiusDips, TargetPresentation.Decide(new PointingTarget(new ScreenPoint(1, 1), Screen, ZoneRadius: 5000)).ZoneRadius);
        // A radius makes it an estimate even with a rectangle and a high confidence.
        Assert.Equal(PointingPrecision.Zone, new PointingTarget(new ScreenPoint(1, 1), Screen, null, Button, PointingConfidence.High, 40).Precision);
    }

    [Fact]
    public void ThePrecisionFollowsWhatTheFinderKnows()
    {
        Assert.Equal(PointingPrecision.Point, new PointingTarget(new ScreenPoint(1, 1), Screen).Precision);
        Assert.Equal(PointingPrecision.Element, new PointingTarget(new ScreenPoint(1, 1), Screen, null, Button).Precision);
        Assert.Equal(PointingPrecision.Element, new PointingTarget(new ScreenPoint(1, 1), Screen, null, Button, PointingConfidence.Medium).Precision);
        Assert.Equal(PointingPrecision.Zone, new PointingTarget(new ScreenPoint(1, 1), Screen, null, Button, PointingConfidence.Low).Precision);
        Assert.Equal(PointingPrecision.Point, new PointingTarget(new ScreenPoint(1, 1), Screen, null, new ScreenRect(1, 1, 0, 4), PointingConfidence.High).Precision);
    }
}
