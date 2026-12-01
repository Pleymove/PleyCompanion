// How the Éclat travels: the shape, pace and turn of a flight, in one testable place. The inherited shapes keep
// OpenClicky's flight.
//
// 0.13.0-beta.4, after Pierre's "les déplacements doivent devenir plus naturels et fluides": a reach's pace and length,
// a bow to the side of the straight line, a turn eased in and out.
//
// 0.13.0-beta.6, "affiner les mouvements du curseur":
//
// - Pace: a minimum-jerk reach. Speed and acceleration are both zero at take-off and on landing, so nothing jolts at
//   either end (beta.4's cubic-bezier(0.4, 0, 0.2, 1) left off with a jump in acceleration); the time is warped so the
//   speed peaks a little before mid-flight (about 41 % of the time), like a hand's reach.
// - Duration: grows with the logarithm of the distance (Fitts), so a short hop is quick and a long flight is not
//   endless: 0.32 s to 1.15 s.
// - Shape: a short hop goes straight; past that, a bow to the upper side of the straight line that grows with the
//   distance (15 % of it), at most 56 DIPs, so long flights are relatively flatter.
// - Landing: past a short distance, the tip runs on by a couple of DIPs (at most 2.5) along its arrival, then settles
//   back onto the target, once, without oscillation. It ends exactly on the target.
// - A new target mid-flight: the next flight starts from where the pointer is, with the speed, the heading and the turn
//   it has; the carried speed fades out over at most 0.4 s, so neither the position, nor the speed, nor the angle jumps.
// - Turn: the arrow turns into its direction of travel over the first 30 % of the flight (beta.4: 20 %, a whip on long
//   flights) and back to its resting angle over the last 35 %, by at most 120°: flying down and to the right, right
//   opposite its resting lean, it leans into the flight instead of flipping round. Short hops barely turn.
//
// NaturalFlightPath holds one planned flight and samples it; the static helpers below are its parts.

namespace OpenClicky.Core.Pointing;

public static class NaturalFlight
{
    public const double MinimumSeconds = 0.32;
    public const double MaximumSeconds = 1.15;

    /// <summary>The bow is this share of the distance once the flight is long enough, at most <see cref="MaximumBow"/>.</summary>
    public const double BowShare = 0.15;
    public const double MaximumBow = 56;
    /// <summary>Shorter flights go straight; the bow grows in up to <see cref="FullBowFrom"/>.</summary>
    public const double StraightBelow = 24;
    public const double FullBowFrom = 160;

    public const double TurnInShare = 0.3;
    public const double TurnOutShare = 0.35;
    /// <summary>Hops shorter than this do not turn; the turn grows in up to <see cref="FullTurnFrom"/>.</summary>
    public const double TurnFrom = 40;
    public const double FullTurnFrom = 160;
    /// <summary>The arrow turns at most this far from its resting angle, in degrees.</summary>
    public const double MaximumTurn = 120;

    /// <summary>How far the tip may run past its target before settling back, in DIPs.</summary>
    public const double MaximumOvershoot = 2.5;
    /// <summary>The run-on grows by this much per DIP of flight beyond <see cref="OvershootFrom"/>.</summary>
    public const double OvershootShare = 0.02;
    public const double OvershootFrom = 40;
    /// <summary>The share of the flight spent settling back after running on.</summary>
    public const double SettleShare = 0.16;

    /// <summary>How much earlier than mid-flight the speed peaks (a time warp u + k·u·(1 − u)).</summary>
    public const double PeakShift = 0.3;

    /// <summary>The speed a flight sent on mid-flight carries into the new one fades out over this long at most.</summary>
    public const double CarryFadeSeconds = 0.4;
    /// <summary>A safety bound on the carried speed (DIPs per second): far above a flight's peak, it only stops nonsense.</summary>
    public const double CarriedSpeedLimit = 4000;
    /// <summary>At this speed (DIPs per second) the arrow is fully stretched along its path.</summary>
    public const double StretchFullSpeed = 1000;

    /// <summary>The flight's length in seconds for a distance in DIPs: 0.32 s for a hop, growing with the logarithm of
    /// the distance, at most 1.15 s.</summary>
    public static double DurationSeconds(double distance)
    {
        if (double.IsNaN(distance)) distance = 0;
        return Math.Clamp(0.32 + 0.13 * Math.Log2(1 + Math.Max(distance, 0) / 50.0), MinimumSeconds, MaximumSeconds);
    }

    /// <summary>How far the arc bows from the straight line for a distance in DIPs: none for a short hop, then 15 % of
    /// the distance, at most <see cref="MaximumBow"/>.</summary>
    public static double Bow(double distance)
    {
        if (!(distance > StraightBelow)) return 0;
        var growIn = Smoothstep((distance - StraightBelow) / (FullBowFrom - StraightBelow));
        return Math.Min(distance * BowShare * growIn, MaximumBow);
    }

    /// <summary>The quadratic Bézier's control point: the midpoint pushed sideways, toward the top of the screen (y down),
    /// by <see cref="Bow"/>.</summary>
    public static ScreenPoint ControlPoint(ScreenPoint start, ScreenPoint end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        var middle = new ScreenPoint((start.X + end.X) / 2, (start.Y + end.Y) / 2);
        if (distance < 1e-6) return middle;
        // A unit vector across the line; of its two directions, the one that goes up (or, for a vertical line, left).
        var (nx, ny) = (dy / distance, -dx / distance);
        if (ny > 1e-9 || (Math.Abs(ny) <= 1e-9 && nx > 0)) (nx, ny) = (-nx, -ny);
        var bow = Bow(distance);
        return new ScreenPoint(middle.X + nx * bow, middle.Y + ny * bow);
    }

    /// <summary>How far along its path the flight is at <paramref name="time"/> (0…1 of its duration), without the
    /// run-on: a minimum-jerk curve on warped time, monotone, 0 at 0 and 1 at 1, never beyond; its speed and its
    /// acceleration are zero at both ends.</summary>
    public static double Progress(double time)
    {
        if (double.IsNaN(time)) return 0;
        return MinimumJerk(Warp(Math.Clamp(time, 0, 1)));
    }

    /// <summary>The rate of <see cref="Progress"/> (per unit of flight time).</summary>
    public static double ProgressRate(double time)
    {
        if (double.IsNaN(time) || time <= 0 || time >= 1) return 0;
        return MinimumJerkRate(Warp(time)) * (1 + PeakShift * (1 - 2 * time));
    }

    private static double Warp(double u) => u + PeakShift * u * (1 - u);

    /// <summary>10x³ − 15x⁴ + 6x⁵: from 0 to 1 with zero speed and acceleration at both ends.</summary>
    public static double MinimumJerk(double x)
    {
        var t = Math.Clamp(x, 0, 1);
        return t * t * t * (10 - 15 * t + 6 * t * t);
    }

    public static double MinimumJerkRate(double x)
    {
        if (x <= 0 || x >= 1) return 0;
        return 30 * x * x * (1 - x) * (1 - x);
    }

    /// <summary>How much the arrow follows its direction of travel at <paramref name="time"/> (0…1 of the flight): 0 at
    /// take-off, 1 through the middle, 0 again on landing, eased both ways.</summary>
    public static double TurnWeight(double time) => TurnWeight(time, 0, 1);

    /// <summary>The turn starting from <paramref name="startWeight"/> (a flight sent on while already turned), rising to
    /// <paramref name="fullWeight"/> over the first 30 % of the flight and back to 0 over the last 35 %.</summary>
    public static double TurnWeight(double time, double startWeight, double fullWeight)
    {
        if (double.IsNaN(time)) time = 0;
        var t = Math.Clamp(time, 0, 1);
        var from = Math.Clamp(startWeight, 0, 1);
        var peak = Math.Clamp(fullWeight, 0, 1);
        var turnIn = from + (peak - from) * CursorChoreography.EaseInOut(t / TurnInShare);
        var turnOut = 1 - CursorChoreography.EaseInOut((t - (1 - TurnOutShare)) / TurnOutShare);
        return Math.Clamp(turnIn * turnOut, 0, 1);
    }

    /// <summary>How much a flight of <paramref name="distance"/> DIPs turns at most: none for a short hop, fully past
    /// <see cref="FullTurnFrom"/>.</summary>
    public static double TurnAmount(double distance) =>
        double.IsNaN(distance) ? 0 : Smoothstep((distance - TurnFrom) / (FullTurnFrom - TurnFrom));

    /// <summary>How far the tip runs past the target, in DIPs, for a flight of <paramref name="distance"/>: none up to
    /// <see cref="OvershootFrom"/>, then growing, at most <see cref="MaximumOvershoot"/>.</summary>
    public static double OvershootFor(double distance) =>
        !(distance > OvershootFrom) ? 0 : Math.Min(MaximumOvershoot, OvershootShare * (distance - OvershootFrom));

    /// <summary>The angle <paramref name="weight"/> of the way from <paramref name="from"/> to <paramref name="to"/>
    /// (degrees), the short way round.</summary>
    public static double BlendDegrees(double from, double to, double weight)
    {
        var difference = ((to - from) % 360 + 540) % 360 - 180;
        return from + difference * Math.Clamp(weight, 0, 1);
    }

    private static double Smoothstep(double x)
    {
        var t = Math.Clamp(x, 0, 1);
        return t * t * (3 - 2 * t);
    }
}

/// <summary>A moment of a flight.</summary>
/// <param name="Position">Where the tip is (the flight's coordinates, DIPs).</param>
/// <param name="VelocityX">Its speed along x, in DIPs per second.</param>
/// <param name="VelocityY">Its speed along y, in DIPs per second.</param>
/// <param name="TravelDegrees">The direction of travel, in the overlay's terms: 0 when heading up, 90 heading right
/// (atan2 + 90°). It follows the path, so it never flips round while the tip settles back after running on, and it is
/// unwound over the flight (it may go past ±180°), so it never jumps by a full turn either.</param>
/// <param name="TurnWeight">How much the arrow follows <paramref name="TravelDegrees"/> rather than its resting angle.</param>
/// <param name="TurnDegrees">The arrow's angle: its resting angle turned <paramref name="TurnWeight"/> of the way toward
/// <paramref name="TravelDegrees"/>, by at most <see cref="NaturalFlight.MaximumTurn"/>, continuously (no short-way flip
/// when the travel passes opposite the rest).</param>
/// <param name="Pulse">0…1, how stretched the arrow is: its speed against <see cref="NaturalFlight.StretchFullSpeed"/>.</param>
public readonly record struct FlightSample(ScreenPoint Position, double VelocityX, double VelocityY, double TravelDegrees, double TurnWeight,
    double TurnDegrees, double Pulse)
{
    public double Speed => Math.Sqrt(VelocityX * VelocityX + VelocityY * VelocityY);
}

/// <summary>One planned flight of the Éclat (see NaturalFlight): a quadratic Bézier from where the pointer is to its
/// target, walked at a minimum-jerk pace, with a small run-on past the target and, for a flight sent on mid-flight, the
/// speed it already had fading out early on. Immutable; <see cref="Sample"/> reads any moment of it.</summary>
public sealed class NaturalFlightPath
{
    /// <summary>The Éclat's resting turn, in the overlay's terms (OverlayWindow.RestRotation).</summary>
    public const double EclatRestDegrees = -45;
    /// <summary>The heading is unwound on this many steps of the flight when it is planned.</summary>
    private const int HeadingSteps = 96;

    private readonly double carriedX;
    private readonly double carriedY;
    /// <summary>How long the carried speed takes to fade out, in seconds.</summary>
    private readonly double carryFade;
    /// <summary>How far past 1 the path's progress runs (the run-on, in progress units).</summary>
    private readonly double runOn;
    /// <summary>The share of the flight at which the run-on peaks (1 without one).</summary>
    private readonly double arrivalShare;
    private readonly double startTurnWeight;
    private readonly double fullTurnWeight;
    private readonly double restDegrees;
    /// <summary>The direction of travel at each step, unwound from the start (or from the heading the pointer had).</summary>
    private readonly double[] headings;
    /// <summary>The heading the pointer had when this flight was sent on (NaN: from rest).</summary>
    private readonly double startTravelDegrees = double.NaN;

    public ScreenPoint Start { get; }
    public ScreenPoint Control { get; }
    public ScreenPoint End { get; }
    public double DurationSeconds { get; }
    /// <summary>How far the tip runs past the target, in DIPs (0: it stops on it).</summary>
    public double OvershootDips { get; }
    /// <summary>No travel: reduced motion, or nothing to fly. The pointer is at the end from the start.</summary>
    public bool IsDirect { get; }

    private NaturalFlightPath(ScreenPoint end, double restDegrees)
    {
        Start = Control = End = end;
        IsDirect = true;
        arrivalShare = 1;
        this.restDegrees = restDegrees;
        headings = [restDegrees];
    }

    private NaturalFlightPath(ScreenPoint start, ScreenPoint control, ScreenPoint end, double durationSeconds, double overshootDips,
        double runOn, double carriedX, double carriedY, double startTurnWeight, double fullTurnWeight, double restDegrees, double startTravelDegrees)
    {
        Start = start;
        Control = control;
        End = end;
        DurationSeconds = durationSeconds;
        OvershootDips = overshootDips;
        this.runOn = runOn;
        arrivalShare = runOn > 0 ? 1 - NaturalFlight.SettleShare : 1;
        this.carriedX = carriedX;
        this.carriedY = carriedY;
        carryFade = Math.Min(durationSeconds, NaturalFlight.CarryFadeSeconds);
        this.startTurnWeight = startTurnWeight;
        this.fullTurnWeight = fullTurnWeight;
        this.restDegrees = restDegrees;
        this.startTravelDegrees = startTravelDegrees;
        // Unwind the heading once: from the heading the pointer had (sent on mid-flight) or, from rest, the short way
        // from the resting angle; then each step continues from the last, so the arrow turns, it never jumps round.
        headings = new double[HeadingSteps + 1];
        var reference = double.IsFinite(startTravelDegrees) ? startTravelDegrees : restDegrees;
        for (var step = 0; step <= HeadingSteps; step++)
        {
            reference += Wrap(RawHeading((double)step / HeadingSteps) - reference);
            headings[step] = reference;
        }
    }

    /// <summary>Plans a flight from <paramref name="start"/> to <paramref name="end"/>. A flight sent on mid-flight passes
    /// what the pointer has now (its FlightSample: velocity in DIPs per second, turn weight, travel), so it carries on
    /// without a jump. <paramref name="restDegrees"/> is the arrow's resting turn. Under reduced motion
    /// (<see cref="CursorChoreography.AnimatesFlights"/> false), or with nothing to fly, the flight is direct.</summary>
    public static NaturalFlightPath Plan(ScreenPoint start, ScreenPoint end, CursorChoreography? choreography = null,
        double startVelocityX = 0, double startVelocityY = 0, double startTurnWeight = 0, double startTravelDegrees = double.NaN,
        double restDegrees = EclatRestDegrees)
    {
        var motion = choreography ?? CursorChoreography.Default;
        if (!double.IsFinite(restDegrees)) restDegrees = EclatRestDegrees;
        if (!double.IsFinite(startVelocityX) || !double.IsFinite(startVelocityY)) (startVelocityX, startVelocityY) = (0, 0);
        var distance = start.DistanceTo(end);
        var speed = Math.Sqrt(startVelocityX * startVelocityX + startVelocityY * startVelocityY);
        if (!motion.AnimatesFlights || !double.IsFinite(distance) || (distance < 0.5 && speed < 1))
        {
            return new NaturalFlightPath(end, restDegrees);
        }
        if (speed > NaturalFlight.CarriedSpeedLimit)
        {
            var limit = NaturalFlight.CarriedSpeedLimit / speed;
            startVelocityX *= limit;
            startVelocityY *= limit;
        }
        var control = NaturalFlight.ControlPoint(start, end);
        // The run-on goes along the arrival tangent B'(1) = 2 (end − control): progress 1 + ε is ε·|B'(1)| DIPs past the end.
        var arrivalTangent = 2 * end.DistanceTo(control);
        var overshoot = arrivalTangent > 1e-6 ? NaturalFlight.OvershootFor(distance) : 0;
        var runOn = overshoot > 0 ? overshoot / arrivalTangent : 0;
        return new NaturalFlightPath(start, control, end, NaturalFlight.DurationSeconds(distance), overshoot, runOn, startVelocityX, startVelocityY,
            Math.Clamp(double.IsNaN(startTurnWeight) ? 0 : startTurnWeight, 0, 1), NaturalFlight.TurnAmount(distance), restDegrees,
            double.IsFinite(startTravelDegrees) ? startTravelDegrees : double.NaN);
    }

    /// <summary>Whether the flight is over <paramref name="seconds"/> after it started.</summary>
    public bool IsFinished(double seconds) => IsDirect || seconds >= DurationSeconds;

    /// <summary>The flight <paramref name="seconds"/> after it started: the start before 0, exactly the end (at rest, at
    /// the resting angle) from its duration on.</summary>
    public FlightSample Sample(double seconds)
    {
        if (double.IsNaN(seconds)) seconds = 0;
        if (IsFinished(seconds))
        {
            return new FlightSample(End, 0, 0, headings[^1], 0, restDegrees, 0);
        }
        var elapsed = Math.Max(seconds, 0);
        var u = elapsed / DurationSeconds;
        var (progress, rate) = Pace(u);
        var position = BezierPoint(progress);
        var tangent = BezierTangent(progress);
        var (carry, carryRate) = Carry(elapsed);
        var velocityX = tangent.X * rate / DurationSeconds + carriedX * carryRate;
        var velocityY = tangent.Y * rate / DurationSeconds + carriedY * carryRate;
        // The heading, unwound against the planned steps.
        var step = u * HeadingSteps;
        var index = Math.Min((int)step, HeadingSteps - 1);
        var near = headings[index] + (headings[index + 1] - headings[index]) * (step - index);
        var travel = near + Wrap(RawHeading(u) - near);
        // Sent on mid-flight: exactly the heading the pointer had, eased into this flight's over the turn-in (while it
        // settled back after running on, its velocity pointed backward, but it was facing forward).
        if (!double.IsNaN(startTravelDegrees))
        {
            travel = startTravelDegrees + CursorChoreography.EaseInOut(u / NaturalFlight.TurnInShare) * (travel - startTravelDegrees);
        }
        var weight = NaturalFlight.TurnWeight(u, startTurnWeight, fullTurnWeight);
        var speed = Math.Sqrt(velocityX * velocityX + velocityY * velocityY);
        return new FlightSample(new ScreenPoint(position.X + carriedX * carry, position.Y + carriedY * carry), velocityX, velocityY, travel,
            weight, restDegrees + weight * Math.Clamp(travel - restDegrees, -NaturalFlight.MaximumTurn, NaturalFlight.MaximumTurn),
            Math.Clamp(speed / NaturalFlight.StretchFullSpeed, 0, 1));
    }

    /// <summary>The carried speed fades out over carryFade (τ): c(t) = v₀·τ·h(t/τ), h(x) = x(1 − x)⁴, whose rate is v₀ at
    /// take-off and 0, with no acceleration, from τ on. The pointer runs on a little in its old direction, then turns.
    /// Returns c / v₀ (seconds) and its rate.</summary>
    private (double Offset, double Rate) Carry(double elapsed)
    {
        if (carryFade <= 0 || elapsed >= carryFade) return (0, 0);
        var x = elapsed / carryFade;
        return (carryFade * x * Math.Pow(1 - x, 4), Math.Pow(1 - x, 3) * (1 - 5 * x));
    }

    /// <summary>The direction of travel at <paramref name="u"/> (0…1 of the flight), between −90° and 270°: the path
    /// forward (never the settling back after the run-on) plus the carried speed, so at take-off it is exactly the
    /// velocity. A steady pull along the path grows in over the first half, so the last of the carried speed cannot swing
    /// the arrow round as it slows down onto the target.</summary>
    private double RawHeading(double u)
    {
        var (progress, rate) = Pace(u);
        var (_, carryRate) = Carry(u * DurationSeconds);
        var forward = BezierTangent(Math.Min(progress, 1));
        var forwardLength = Math.Sqrt(forward.X * forward.X + forward.Y * forward.Y);
        var growIn = Math.Clamp(u / 0.5, 0, 1);
        var pull = forwardLength > 1e-9
            ? (Math.Abs(rate) + 0.25 * Start.DistanceTo(End) / forwardLength * growIn * growIn * (3 - 2 * growIn)) / DurationSeconds
            : 0;
        var headingX = forward.X * pull + carriedX * carryRate;
        var headingY = forward.Y * pull + carriedY * carryRate;
        if (Math.Abs(headingX) + Math.Abs(headingY) <= 1e-9) (headingX, headingY) = forward;
        if (Math.Abs(headingX) + Math.Abs(headingY) <= 1e-9) (headingX, headingY) = (End.X - Start.X, End.Y - Start.Y);
        if (Math.Abs(headingX) + Math.Abs(headingY) <= 1e-9) (headingX, headingY) = (carriedX, carriedY);
        if (Math.Abs(headingX) + Math.Abs(headingY) <= 1e-9) return restDegrees;
        return Math.Atan2(headingY, headingX) * (180.0 / Math.PI) + 90.0;
    }

    /// <summary>The path's progress and its rate (per unit of flight time) at <paramref name="u"/>: up to 1 + run-on by
    /// <see cref="arrivalShare"/>, then back to exactly 1, both legs minimum-jerk, so the speed is continuous (zero at
    /// the turn-back) and the acceleration too.</summary>
    private (double Progress, double Rate) Pace(double u)
    {
        if (arrivalShare >= 1) return (NaturalFlight.Progress(u), NaturalFlight.ProgressRate(u));
        if (u <= arrivalShare)
        {
            var reach = u / arrivalShare;
            return ((1 + runOn) * NaturalFlight.Progress(reach), (1 + runOn) * NaturalFlight.ProgressRate(reach) / arrivalShare);
        }
        var settle = (u - arrivalShare) / (1 - arrivalShare);
        return (1 + runOn * (1 - NaturalFlight.MinimumJerk(settle)), -runOn * NaturalFlight.MinimumJerkRate(settle) / (1 - arrivalShare));
    }

    /// <summary>B(t) = (1−t)²·P0 + 2(1−t)t·P1 + t²·P2, also past t = 1 (the run-on continues along the arrival).</summary>
    private ScreenPoint BezierPoint(double t)
    {
        var inverse = 1 - t;
        return new ScreenPoint(
            inverse * inverse * Start.X + 2 * inverse * t * Control.X + t * t * End.X,
            inverse * inverse * Start.Y + 2 * inverse * t * Control.Y + t * t * End.Y);
    }

    /// <summary>B'(t) = 2(1−t)(P1−P0) + 2t(P2−P1).</summary>
    private (double X, double Y) BezierTangent(double t) =>
        (2 * (1 - t) * (Control.X - Start.X) + 2 * t * (End.X - Control.X),
         2 * (1 - t) * (Control.Y - Start.Y) + 2 * t * (End.Y - Control.Y));

    /// <summary>An angle difference brought to −180…180.</summary>
    private static double Wrap(double degrees) => ((degrees % 360) + 540) % 360 - 180;
}
