// 0.13.0-beta.4: the Éclat's flights start briskly, approach softly, bow upward and turn smoothly.

using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.Pointing;

public class NaturalFlightTests
{
    [Fact]
    public void ProgressStartsAndEndsAtRestWithoutOvershoot()
    {
        Assert.Equal(0, NaturalFlight.Progress(0));
        Assert.Equal(1, NaturalFlight.Progress(1));
        Assert.Equal(0, NaturalFlight.Progress(-0.5));
        Assert.Equal(1, NaturalFlight.Progress(1.5));
        var previous = 0.0;
        for (var step = 1; step <= 200; step++)
        {
            var value = NaturalFlight.Progress(step / 200.0);
            Assert.InRange(value, previous, 1);
            previous = value;
        }
        // Gentle at both ends: the first and last 2 % move little.
        Assert.True(NaturalFlight.Progress(0.02) < 0.01);
        Assert.True(1 - NaturalFlight.Progress(0.98) < 0.01);
    }

    [Fact]
    public void TheApproachIsLongerThanTheTakeOff()
    {
        // More than half the way is covered by mid-flight, so the second half is a softer approach.
        Assert.True(NaturalFlight.Progress(0.5) > 0.7);
        // And the last fifth still moves, without braking hard.
        Assert.InRange(NaturalFlight.Progress(0.8), 0.9, 0.99);
    }

    [Fact]
    public void DurationGrowsSlowlyWithDistance()
    {
        Assert.Equal(NaturalFlight.MinimumSeconds, NaturalFlight.DurationSeconds(0));
        var hop = NaturalFlight.DurationSeconds(200);
        var across = NaturalFlight.DurationSeconds(1200);
        Assert.InRange(hop, 0.6, 0.85);
        Assert.InRange(across, 0.95, NaturalFlight.MaximumSeconds);
        Assert.Equal(NaturalFlight.MaximumSeconds, NaturalFlight.DurationSeconds(100_000));
        Assert.True(across < 2 * hop);
    }

    [Theory]
    [InlineData(0, 0, 300, 0)]
    [InlineData(300, 0, 0, 0)]
    [InlineData(0, 0, 200, 200)]
    [InlineData(200, 200, 0, 0)]
    [InlineData(0, 300, 0, 0)]
    [InlineData(0, 0, 0, 300)]
    public void TheArcBowsUpwardOrLeftBySeventhOfTheDistance(double x0, double y0, double x1, double y1)
    {
        var start = new ScreenPoint(x0, y0);
        var end = new ScreenPoint(x1, y1);
        var control = NaturalFlight.ControlPoint(start, end);
        var middle = new ScreenPoint((x0 + x1) / 2, (y0 + y1) / 2);
        var offset = Math.Sqrt(Math.Pow(control.X - middle.X, 2) + Math.Pow(control.Y - middle.Y, 2));
        var distance = start.DistanceTo(end);
        Assert.Equal(Math.Min(distance / 7, NaturalFlight.MaximumBow), offset, 6);
        // Perpendicular to the line.
        Assert.Equal(0, (control.X - middle.X) * (x1 - x0) + (control.Y - middle.Y) * (y1 - y0), 6);
        // Upward, or to the left for a vertical flight.
        if (Math.Abs(control.Y - middle.Y) > 1e-9) Assert.True(control.Y < middle.Y);
        else Assert.True(control.X < middle.X);
    }

    [Fact]
    public void AZeroLengthFlightHasItsControlOnTheSpot()
    {
        var point = new ScreenPoint(10, 20);
        Assert.Equal(point, NaturalFlight.ControlPoint(point, point));
    }

    [Fact]
    public void TheArrowTurnsInThenBackWithoutJumps()
    {
        Assert.Equal(0, NaturalFlight.TurnWeight(0), 9);
        Assert.Equal(0, NaturalFlight.TurnWeight(1), 9);
        Assert.Equal(1, NaturalFlight.TurnWeight(0.5), 9);
        for (var step = 1; step <= 400; step++)
        {
            var change = Math.Abs(NaturalFlight.TurnWeight(step / 400.0) - NaturalFlight.TurnWeight((step - 1) / 400.0));
            Assert.True(change < 0.04, $"jump of {change} at step {step}");
        }
    }

    [Theory]
    [InlineData(-45, 125, 0.5, 40)]
    [InlineData(-45, 170, 0.5, -117.5)]
    [InlineData(170, -170, 0.5, 180)]
    [InlineData(10, 50, 0, 10)]
    [InlineData(10, 50, 1, 50)]
    public void AnglesBlendTheShortWayRound(double from, double to, double weight, double expected)
    {
        var blended = NaturalFlight.BlendDegrees(from, to, weight);
        Assert.Equal(0, ((blended - expected) % 360 + 540) % 360 - 180, 6);
    }
}
