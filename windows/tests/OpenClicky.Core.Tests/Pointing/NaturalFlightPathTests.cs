// 0.13.0-beta.6: a planned Éclat flight (NaturalFlightPath). No jump in position, speed or angle, also when a new
// target arrives mid-flight; a run-on of a few DIPs at most; exactly on the target at the end; direct under reduced
// motion.

using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.Pointing;

public class NaturalFlightPathTests
{
    private const double Frame = 1.0 / 240.0;

    public static TheoryData<double, double, double, double> Flights => new()
    {
        { 100, 500, 900, 200 },
        { 900, 200, 100, 500 },
        { 400, 400, 400, 900 },
        { 400, 900, 400, 400 },
        { 300, 300, 360, 330 },
        { 0, 0, 2400, 1300 },
        { 50, 50, 1600, 60 },
        // Down and to the right: the direction of travel passes right opposite the resting angle (−45°).
        { 100, 100, 900, 900 },
        { 100, 100, 400, 400 },
    };

    private static double AngleGap(double a, double b) => Math.Abs(((a - b) % 360 + 540) % 360 - 180);

    /// <summary>The arrow's angle, as the overlay draws it.</summary>
    private static double Turn(FlightSample sample) => sample.TurnDegrees;

    [Fact]
    public void TheArrowRestsAtBothEndsAndFollowsTheTravelInBetween()
    {
        // Straight up: 45° from the resting lean, so the arrow faces its travel through the middle.
        var flight = NaturalFlightPath.Plan(new ScreenPoint(500, 900), new ScreenPoint(500, 100));
        Assert.Equal(NaturalFlightPath.EclatRestDegrees, flight.Sample(0).TurnDegrees, 9);
        Assert.Equal(NaturalFlightPath.EclatRestDegrees, flight.Sample(flight.DurationSeconds).TurnDegrees);
        var middle = flight.Sample(flight.DurationSeconds / 2);
        Assert.Equal(1, middle.TurnWeight, 9);
        Assert.Equal(0, AngleGap(middle.TravelDegrees, middle.TurnDegrees), 9);
        // Down and to the right, opposite its lean: it turns 120° at most.
        var across = NaturalFlightPath.Plan(new ScreenPoint(100, 100), new ScreenPoint(900, 900));
        for (var time = 0.0; time <= across.DurationSeconds; time += Frame)
        {
            Assert.InRange(Math.Abs(across.Sample(time).TurnDegrees - NaturalFlightPath.EclatRestDegrees), 0, NaturalFlight.MaximumTurn + 1e-9);
        }
        var triangle = NaturalFlightPath.Plan(new ScreenPoint(100, 500), new ScreenPoint(1100, 500), restDegrees: -35);
        Assert.Equal(-35, triangle.Sample(triangle.DurationSeconds).TurnDegrees);
    }

    [Theory]
    [MemberData(nameof(Flights))]
    public void AFlightStartsWhereItIsAndEndsExactlyOnTheTarget(double x0, double y0, double x1, double y1)
    {
        var start = new ScreenPoint(x0, y0);
        var end = new ScreenPoint(x1, y1);
        var flight = NaturalFlightPath.Plan(start, end);
        Assert.False(flight.IsDirect);
        Assert.Equal(NaturalFlight.DurationSeconds(start.DistanceTo(end)), flight.DurationSeconds);
        var first = flight.Sample(0);
        Assert.Equal(start.X, first.Position.X, 9);
        Assert.Equal(start.Y, first.Position.Y, 9);
        Assert.Equal(0, first.Speed, 9);
        var last = flight.Sample(flight.DurationSeconds);
        Assert.Equal(end, last.Position);
        Assert.Equal(0, last.Speed);
        Assert.Equal(end, flight.Sample(flight.DurationSeconds + 5).Position);
        Assert.Equal(start.X, flight.Sample(-1).Position.X, 9);
        Assert.True(flight.IsFinished(flight.DurationSeconds));
        Assert.False(flight.IsFinished(flight.DurationSeconds / 2));
    }

    [Theory]
    [MemberData(nameof(Flights))]
    public void PositionSpeedAndTurnNeverJump(double x0, double y0, double x1, double y1)
    {
        var flight = NaturalFlightPath.Plan(new ScreenPoint(x0, y0), new ScreenPoint(x1, y1));
        var samples = new List<FlightSample>();
        for (var time = 0.0; time <= flight.DurationSeconds + Frame; time += Frame) samples.Add(flight.Sample(time));
        var peakSpeed = samples.Max(sample => sample.Speed);
        // A smooth reach changes its speed by a few percent of its peak per 1/240 s; a jump would be most of it.
        var maximumChange = 8 * peakSpeed / flight.DurationSeconds * Frame + 1;
        // And its acceleration changes gently too (no jolt): the change of the change stays tiny.
        var maximumJolt = 0.02 * peakSpeed + 0.5;
        var previousChange = (X: 0.0, Y: 0.0);
        for (var index = 1; index < samples.Count; index++)
        {
            var (previous, sample) = (samples[index - 1], samples[index]);
            var step = previous.Position.DistanceTo(sample.Position);
            // The step is what the speed says it should be (the velocity is the position's true rate).
            var expected = (previous.Speed + sample.Speed) / 2 * Frame;
            Assert.True(step <= expected + 0.05, $"jump of {step:F3} DIPs at frame {index} (speed says {expected:F3})");
            var change = (X: sample.VelocityX - previous.VelocityX, Y: sample.VelocityY - previous.VelocityY);
            var size = Math.Sqrt(change.X * change.X + change.Y * change.Y);
            Assert.True(size <= maximumChange, $"speed jumped by {size:F1} at frame {index} (peak {peakSpeed:F0})");
            var jolt = Math.Sqrt(Math.Pow(change.X - previousChange.X, 2) + Math.Pow(change.Y - previousChange.Y, 2));
            Assert.True(jolt <= maximumJolt, $"jolt of {jolt:F2} at frame {index} (peak {peakSpeed:F0})");
            previousChange = change;
            var swing = AngleGap(Turn(previous), Turn(sample));
            Assert.True(swing < 8, $"the arrow swung {swing:F2}° in 1/240 s at frame {index}");
        }
        Assert.Equal(new ScreenPoint(x1, y1), samples[^1].Position);
    }

    [Fact]
    public void TheVelocityIsThePositionsRate()
    {
        var flight = NaturalFlightPath.Plan(new ScreenPoint(100, 600), new ScreenPoint(800, 250), startVelocityX: -300, startVelocityY: 500);
        for (var time = 0.01; time < flight.DurationSeconds - 0.01; time += 0.01)
        {
            var before = flight.Sample(time - 1e-5).Position;
            var after = flight.Sample(time + 1e-5).Position;
            var sample = flight.Sample(time);
            Assert.Equal((after.X - before.X) / 2e-5, sample.VelocityX, 1);
            Assert.Equal((after.Y - before.Y) / 2e-5, sample.VelocityY, 1);
        }
    }

    [Theory]
    [MemberData(nameof(Flights))]
    public void TheRunOnIsAFewDipsAndSettlesOnce(double x0, double y0, double x1, double y1)
    {
        var start = new ScreenPoint(x0, y0);
        var end = new ScreenPoint(x1, y1);
        var flight = NaturalFlightPath.Plan(start, end);
        Assert.Equal(NaturalFlight.OvershootFor(start.DistanceTo(end)), flight.OvershootDips);
        // The arrival direction: from the control point to the end.
        var (ax, ay) = (end.X - flight.Control.X, end.Y - flight.Control.Y);
        var length = Math.Sqrt(ax * ax + ay * ay);
        (ax, ay) = (ax / length, ay / length);
        var furthest = double.NegativeInfinity;
        var turnsBack = 0;
        var previousPast = double.NegativeInfinity;
        var growing = true;
        for (var time = 0.0; time <= flight.DurationSeconds; time += Frame)
        {
            var position = flight.Sample(time).Position;
            var past = (position.X - end.X) * ax + (position.Y - end.Y) * ay;
            furthest = Math.Max(furthest, past);
            if (growing && past < previousPast - 1e-9) { growing = false; turnsBack++; }
            else if (!growing && past > previousPast + 1e-9) { growing = true; }
            previousPast = past;
        }
        Assert.True(furthest <= flight.OvershootDips + 0.05, $"ran {furthest:F2} DIPs past the target");
        Assert.True(furthest <= NaturalFlight.MaximumOvershoot + 0.05);
        // Long enough flights do run on visibly, then come back once: no oscillation.
        if (start.DistanceTo(end) >= 200) Assert.True(furthest >= 1.5, $"only {furthest:F2} DIPs of run-on");
        Assert.True(turnsBack <= 1, $"{turnsBack} turn-backs");
    }

    [Fact]
    public void ANewTargetMidFlightCarriesOnWithoutAJump()
    {
        var first = NaturalFlightPath.Plan(new ScreenPoint(100, 700), new ScreenPoint(1200, 300));
        foreach (var share in new[] { 0.15, 0.4, 0.6, 0.9 })
        {
            var at = first.DurationSeconds * share;
            var now = first.Sample(at);
            // The new target is behind and below: the pointer has to turn round.
            var next = NaturalFlightPath.Plan(now.Position, new ScreenPoint(300, 900), startVelocityX: now.VelocityX, startVelocityY: now.VelocityY,
                startTurnWeight: now.TurnWeight, startTravelDegrees: now.TravelDegrees);
            var start = next.Sample(0);
            Assert.Equal(now.Position.X, start.Position.X, 9);
            Assert.Equal(now.Position.Y, start.Position.Y, 9);
            Assert.Equal(now.VelocityX, start.VelocityX, 6);
            Assert.Equal(now.VelocityY, start.VelocityY, 6);
            Assert.Equal(now.TurnWeight, start.TurnWeight, 9);
            Assert.True(AngleGap(Turn(now), Turn(start)) < 0.01, $"the arrow swung at {share}");
            // The frame after the switch continues the motion: no jump in position or speed.
            var previousFrame = first.Sample(at - Frame);
            var nextFrame = next.Sample(Frame);
            var before = previousFrame.Position.DistanceTo(now.Position);
            var after = now.Position.DistanceTo(nextFrame.Position);
            // The pointer brakes and turns within a third of a second: about 10 % of its speed per 1/240 s at most, never
            // a jump.
            Assert.True(Math.Abs(after - before) <= 0.12 * Math.Max(before, 1) + 0.2, $"step {before:F2} then {after:F2} at {share}");
            Assert.True(Math.Abs(nextFrame.Speed - now.Speed) <= 0.12 * now.Speed + 15, $"speed {now.Speed:F0} then {nextFrame.Speed:F0} at {share}");
            Assert.Equal(new ScreenPoint(300, 900), next.Sample(next.DurationSeconds).Position);
            // Through the new flight, the arrow never swings abruptly.
            var previousTurn = Turn(start);
            for (var time = Frame; time <= next.DurationSeconds; time += Frame)
            {
                var turn = Turn(next.Sample(time));
                Assert.True(AngleGap(previousTurn, turn) < 10, $"the arrow swung {AngleGap(previousTurn, turn):F1}° at {time:F3} s after {share}");
                previousTurn = turn;
            }
            // The swing the carried speed causes stays modest.
            var detour = 0.0;
            for (var time = 0.0; time <= next.DurationSeconds; time += Frame)
            {
                detour = Math.Max(detour, DistanceFromSegment(next.Sample(time).Position, now.Position, new ScreenPoint(300, 900)));
            }
            Assert.True(detour < 180, $"swung {detour:F0} DIPs away at {share}");
        }
    }

    [Fact]
    public void AVeryFastStartIsLimited()
    {
        var flight = NaturalFlightPath.Plan(new ScreenPoint(500, 500), new ScreenPoint(900, 500), startVelocityX: 0, startVelocityY: 500_000);
        Assert.Equal(NaturalFlight.CarriedSpeedLimit, flight.Sample(0).Speed, 6);
        var nonsense = NaturalFlightPath.Plan(new ScreenPoint(500, 500), new ScreenPoint(900, 500), startVelocityX: double.NaN, startVelocityY: 3);
        Assert.Equal(0, nonsense.Sample(0).Speed, 9);
    }

    [Fact]
    public void NothingToFlyIsDirect()
    {
        var spot = new ScreenPoint(320, 240);
        var still = NaturalFlightPath.Plan(spot, spot);
        Assert.True(still.IsDirect);
        Assert.Equal(0, still.DurationSeconds);
        Assert.Equal(spot, still.Sample(0).Position);
        Assert.Equal(0, still.Sample(0).Speed);
        Assert.Equal(0, still.Sample(0).TurnWeight);
        Assert.True(still.IsFinished(0));
        Assert.False(double.IsNaN(still.Sample(double.NaN).Position.X));
    }

    [Fact]
    public void AZeroLengthFlightThatIsMovingBrakesSmoothly()
    {
        var spot = new ScreenPoint(320, 240);
        var flight = NaturalFlightPath.Plan(spot, spot, startVelocityX: 400, startVelocityY: 0, startTurnWeight: 0.8);
        Assert.False(flight.IsDirect);
        Assert.Equal(NaturalFlight.MinimumSeconds, flight.DurationSeconds);
        Assert.Equal(400, flight.Sample(0).VelocityX, 6);
        Assert.Equal(0.8, flight.Sample(0).TurnWeight, 9);
        for (var time = 0.0; time <= flight.DurationSeconds; time += Frame)
        {
            var sample = flight.Sample(time);
            Assert.False(double.IsNaN(sample.Position.X) || double.IsNaN(sample.TravelDegrees));
            Assert.True(sample.Position.DistanceTo(spot) < 15);
        }
        Assert.Equal(spot, flight.Sample(flight.DurationSeconds).Position);
    }

    [Fact]
    public void AVeryShortHopGoesStraightWithoutTurningOrRunningOn()
    {
        var start = new ScreenPoint(200, 200);
        var end = new ScreenPoint(206, 203);
        var flight = NaturalFlightPath.Plan(start, end);
        Assert.False(flight.IsDirect);
        Assert.Equal(0, flight.OvershootDips);
        Assert.InRange(flight.DurationSeconds, NaturalFlight.MinimumSeconds, 0.35);
        for (var time = 0.0; time <= flight.DurationSeconds; time += Frame)
        {
            var sample = flight.Sample(time);
            Assert.Equal(0, sample.TurnWeight);
            Assert.True(DistanceFromSegment(sample.Position, start, end) < 1e-6);
        }
    }

    [Fact]
    public void ReducedMotionIsDirect()
    {
        var flight = NaturalFlightPath.Plan(new ScreenPoint(100, 100), new ScreenPoint(1500, 900), CursorChoreography.Reduced, 800, 0, 1);
        Assert.True(flight.IsDirect);
        Assert.Equal(0, flight.DurationSeconds);
        Assert.Equal(new ScreenPoint(1500, 900), flight.Sample(0).Position);
        Assert.Equal(0, flight.Sample(0).Speed);
        Assert.Equal(0, flight.Sample(0).Pulse);
    }

    [Fact]
    public void TheStretchFollowsTheSpeed()
    {
        var flight = NaturalFlightPath.Plan(new ScreenPoint(100, 600), new ScreenPoint(1300, 200));
        Assert.Equal(0, flight.Sample(0).Pulse, 9);
        Assert.Equal(0, flight.Sample(flight.DurationSeconds).Pulse);
        var fastest = Enumerable.Range(0, 100).Select(step => flight.Sample(flight.DurationSeconds * step / 100.0)).Max(sample => sample.Pulse);
        Assert.Equal(1, fastest, 9);
        // A short hop barely stretches.
        var hop = NaturalFlightPath.Plan(new ScreenPoint(100, 100), new ScreenPoint(130, 100));
        Assert.True(Enumerable.Range(0, 100).Select(step => hop.Sample(hop.DurationSeconds * step / 100.0)).Max(sample => sample.Pulse) < 0.25);
    }

    [Fact]
    public void TheArrowFacesItsWayAndNeverFlipsWhileSettling()
    {
        // Rightward along the bottom: the travel angle is about 90° (heading right) through the middle.
        var flight = NaturalFlightPath.Plan(new ScreenPoint(100, 500), new ScreenPoint(1100, 500));
        Assert.InRange(flight.Sample(flight.DurationSeconds / 2).TravelDegrees, 80, 100);
        // While it settles back after running on, the direction of travel still points forward.
        for (var time = flight.DurationSeconds * (1 - NaturalFlight.SettleShare); time < flight.DurationSeconds; time += Frame)
        {
            Assert.InRange(flight.Sample(time).TravelDegrees, 60, 120);
        }
    }

    private static double DistanceFromSegment(ScreenPoint point, ScreenPoint a, ScreenPoint b)
    {
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared < 1e-12) return point.DistanceTo(a);
        var t = Math.Clamp(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / lengthSquared, 0, 1);
        return point.DistanceTo(new ScreenPoint(a.X + t * dx, a.Y + t * dy));
    }
}
