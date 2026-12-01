// The Éclat's flights: beta.4's natural flight (bow upward, turn eased in and out), refined in beta.6 (minimum-jerk
// pace with an early peak, a straight short hop, a bow that grows with the distance, a turn that depends on it).

using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.Pointing;

public class NaturalFlightTests
{
    [Fact]
    public void ProgressStartsAndEndsAtRestWithoutOvershoot()
    {
        Assert.Equal(0, NaturalFlight.Progress(0));
        Assert.Equal(1, NaturalFlight.Progress(1), 12);
        Assert.Equal(0, NaturalFlight.Progress(-0.5));
        Assert.Equal(1, NaturalFlight.Progress(1.5), 12);
        Assert.Equal(0, NaturalFlight.Progress(double.NaN));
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
    public void ThePaceHasNoJoltAtEitherEnd()
    {
        // Zero speed at both ends…
        Assert.Equal(0, NaturalFlight.ProgressRate(0));
        Assert.Equal(0, NaturalFlight.ProgressRate(1));
        // …and zero acceleration: the speed grows from 0 like t², not like t.
        var early = NaturalFlight.ProgressRate(0.01);
        var later = NaturalFlight.ProgressRate(0.02);
        Assert.True(early < 0.01, $"speed {early} just after take-off");
        Assert.InRange(later / early, 3.0, 5.0);
        var landing = NaturalFlight.ProgressRate(0.99);
        Assert.True(landing < 0.01, $"speed {landing} just before landing");
    }

    [Fact]
    public void TheRateIsTheProgressSlope()
    {
        for (var step = 1; step < 100; step++)
        {
            var time = step / 100.0;
            var slope = (NaturalFlight.Progress(time + 1e-6) - NaturalFlight.Progress(time - 1e-6)) / 2e-6;
            Assert.Equal(slope, NaturalFlight.ProgressRate(time), 4);
        }
    }

    [Fact]
    public void TheSpeedPeaksOnceAndBeforeMidFlight()
    {
        var peakAt = 0.0;
        var peak = 0.0;
        var rising = true;
        for (var step = 1; step < 1000; step++)
        {
            var time = step / 1000.0;
            var rate = NaturalFlight.ProgressRate(time);
            if (rate > peak)
            {
                // Once it has started falling it never rises again: one smooth peak.
                Assert.True(rising, $"the speed rises again at {time}");
                peak = rate;
                peakAt = time;
            }
            else
            {
                rising = false;
            }
        }
        Assert.InRange(peakAt, 0.36, 0.46);
        // More than half the way is covered by mid-flight, so the second half is a softer approach.
        Assert.InRange(NaturalFlight.Progress(0.5), 0.58, 0.7);
    }

    [Fact]
    public void DurationGrowsSlowerThanTheDistance()
    {
        Assert.Equal(NaturalFlight.MinimumSeconds, NaturalFlight.DurationSeconds(0));
        Assert.Equal(NaturalFlight.MinimumSeconds, NaturalFlight.DurationSeconds(-5));
        Assert.Equal(NaturalFlight.MinimumSeconds, NaturalFlight.DurationSeconds(double.NaN));
        Assert.Equal(NaturalFlight.MaximumSeconds, NaturalFlight.DurationSeconds(100_000));
        Assert.Equal(NaturalFlight.MaximumSeconds, NaturalFlight.DurationSeconds(double.PositiveInfinity));
        Assert.InRange(NaturalFlight.DurationSeconds(20), NaturalFlight.MinimumSeconds, 0.4);
        Assert.InRange(NaturalFlight.DurationSeconds(200), 0.55, 0.7);
        Assert.InRange(NaturalFlight.DurationSeconds(1200), 0.85, 1.0);
        var previous = 0.0;
        for (var distance = 0.0; distance <= 4000; distance += 10)
        {
            var seconds = NaturalFlight.DurationSeconds(distance);
            Assert.InRange(seconds, Math.Max(previous, NaturalFlight.MinimumSeconds), NaturalFlight.MaximumSeconds);
            previous = seconds;
            // Sub-linear: twice as far never takes twice as long.
            if (distance > 0) Assert.True(NaturalFlight.DurationSeconds(2 * distance) < 2 * seconds);
        }
    }

    [Theory]
    [InlineData(0, 0, 300, 0)]
    [InlineData(300, 0, 0, 0)]
    [InlineData(0, 0, 200, 200)]
    [InlineData(200, 200, 0, 0)]
    [InlineData(0, 300, 0, 0)]
    [InlineData(0, 0, 0, 300)]
    [InlineData(0, 0, 90, 40)]
    public void TheArcBowsUpwardOrLeft(double x0, double y0, double x1, double y1)
    {
        var start = new ScreenPoint(x0, y0);
        var end = new ScreenPoint(x1, y1);
        var control = NaturalFlight.ControlPoint(start, end);
        var middle = new ScreenPoint((x0 + x1) / 2, (y0 + y1) / 2);
        var offset = Math.Sqrt(Math.Pow(control.X - middle.X, 2) + Math.Pow(control.Y - middle.Y, 2));
        var distance = start.DistanceTo(end);
        Assert.Equal(NaturalFlight.Bow(distance), offset, 6);
        // Perpendicular to the line.
        Assert.Equal(0, (control.X - middle.X) * (x1 - x0) + (control.Y - middle.Y) * (y1 - y0), 6);
        // Upward, or to the left for a vertical flight.
        if (Math.Abs(control.Y - middle.Y) > 1e-9) Assert.True(control.Y < middle.Y);
        else Assert.True(control.X < middle.X);
    }

    [Fact]
    public void TheBowDependsOnTheDistance()
    {
        // A short hop goes straight.
        Assert.Equal(0, NaturalFlight.Bow(0));
        Assert.Equal(0, NaturalFlight.Bow(NaturalFlight.StraightBelow));
        Assert.Equal(0, NaturalFlight.Bow(double.NaN));
        Assert.True(NaturalFlight.Bow(40) < 1);
        // Then it grows with the distance, never shrinking, up to its ceiling.
        var previous = 0.0;
        for (var distance = 0.0; distance <= 3000; distance += 5)
        {
            var bow = NaturalFlight.Bow(distance);
            Assert.InRange(bow, previous, NaturalFlight.MaximumBow);
            previous = bow;
        }
        Assert.Equal(300 * NaturalFlight.BowShare, NaturalFlight.Bow(300), 9);
        Assert.Equal(NaturalFlight.MaximumBow, NaturalFlight.Bow(2000));
        // Relatively flatter on long flights.
        Assert.True(NaturalFlight.Bow(2000) / 2000 < NaturalFlight.Bow(300) / 300);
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

    [Fact]
    public void ATurnAlreadyUnderWayCarriesOn()
    {
        // Sent on while turned 70 %: the new flight starts at 70 %, not back at rest.
        Assert.Equal(0.7, NaturalFlight.TurnWeight(0, 0.7, 1), 9);
        Assert.Equal(1, NaturalFlight.TurnWeight(0.5, 0.7, 1), 9);
        // A short hop sent on from a turn eases back toward its smaller turn.
        Assert.Equal(0.7, NaturalFlight.TurnWeight(0, 0.7, 0), 9);
        Assert.Equal(0, NaturalFlight.TurnWeight(0.5, 0.7, 0), 9);
        Assert.Equal(0, NaturalFlight.TurnWeight(1, 0.7, 1), 9);
    }

    [Fact]
    public void ShortHopsDoNotTurn()
    {
        Assert.Equal(0, NaturalFlight.TurnAmount(0));
        Assert.Equal(0, NaturalFlight.TurnAmount(NaturalFlight.TurnFrom));
        Assert.InRange(NaturalFlight.TurnAmount(50), 0.01, 0.99);
        Assert.Equal(1, NaturalFlight.TurnAmount(NaturalFlight.FullTurnFrom));
        Assert.Equal(1, NaturalFlight.TurnAmount(900));
    }

    [Fact]
    public void TheRunOnIsAFewDipsAtMost()
    {
        Assert.Equal(0, NaturalFlight.OvershootFor(0));
        Assert.Equal(0, NaturalFlight.OvershootFor(NaturalFlight.OvershootFrom));
        Assert.Equal(0, NaturalFlight.OvershootFor(double.NaN));
        Assert.InRange(NaturalFlight.OvershootFor(80), 0.1, NaturalFlight.MaximumOvershoot);
        Assert.Equal(NaturalFlight.MaximumOvershoot, NaturalFlight.OvershootFor(5000));
        Assert.True(NaturalFlight.MaximumOvershoot <= 3);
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
