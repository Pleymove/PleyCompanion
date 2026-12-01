// How the Éclat travels (0.13.0-beta.4, after Pierre's "les déplacements doivent devenir plus naturels et fluides"):
// the shape, pace and turn of a flight, in one testable place. The inherited shapes keep OpenClicky's flight.
//
// - Pace: a reach starts briskly and ends with a long, soft approach (the cubic-bezier(0.4, 0, 0.2, 1) timing that
//   interfaces use for natural movement), instead of a symmetric smoothstep that brakes as hard as it starts.
// - Duration: grows with the logarithm of the distance, like a hand's reach (Fitts), so a short hop is not slow and a
//   long flight is not endless: 0.5 s to 1.2 s.
// - Shape: a gentle bow to the side of the straight line (a seventh of the distance, at most 56 DIPs), bulging upward
//   whatever the direction, rather than always lifting straight up.
// - Turn: the arrow turns into its direction of travel over the first fifth of the flight and back to its resting
//   angle over the last third, so it never snaps round at take-off and lands already pointing like a cursor.

namespace OpenClicky.Core.Pointing;

public static class NaturalFlight
{
    public const double MinimumSeconds = 0.5;
    public const double MaximumSeconds = 1.2;
    public const double BowShare = 1.0 / 7.0;
    public const double MaximumBow = 56;
    public const double TurnInShare = 0.2;
    public const double TurnOutShare = 0.33;

    /// <summary>The flight's length in seconds for a distance in DIPs.</summary>
    public static double DurationSeconds(double distance) =>
        Math.Clamp(0.42 + 0.13 * Math.Log2(1 + Math.Max(distance, 0) / 40.0), MinimumSeconds, MaximumSeconds);

    /// <summary>The quadratic Bézier's control point: the midpoint pushed sideways, toward the top of the screen (y down),
    /// by a seventh of the distance (at most <see cref="MaximumBow"/>).</summary>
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
        var bow = Math.Min(distance * BowShare, MaximumBow);
        return new ScreenPoint(middle.X + nx * bow, middle.Y + ny * bow);
    }

    /// <summary>How far along its path the flight is at <paramref name="time"/> (0…1 of its duration): the
    /// cubic-bezier(0.4, 0, 0.2, 1) timing curve, monotone, 0 at 0 and 1 at 1, never beyond.</summary>
    public static double Progress(double time)
    {
        var t = Math.Clamp(time, 0, 1);
        if (t is 0 or 1) return t;
        // Solve x(u) = t by bisection (x is increasing), then read y(u).
        double low = 0, high = 1, u = t;
        for (var iteration = 0; iteration < 40; iteration++)
        {
            u = (low + high) / 2;
            if (Bezier(u, 0.4, 0.2) < t) low = u; else high = u;
        }
        return Math.Clamp(Bezier(u, 0, 1), 0, 1);
    }

    private static double Bezier(double u, double p1, double p2)
    {
        var v = 1 - u;
        return 3 * v * v * u * p1 + 3 * v * u * u * p2 + u * u * u;
    }

    /// <summary>How much the arrow follows its direction of travel at <paramref name="time"/> (0…1 of the flight): 0 at
    /// take-off, 1 through the middle, 0 again on landing, eased both ways.</summary>
    public static double TurnWeight(double time)
    {
        var t = Math.Clamp(time, 0, 1);
        var turnIn = CursorChoreography.EaseInOut(t / TurnInShare);
        var turnOut = 1 - CursorChoreography.EaseInOut((t - (1 - TurnOutShare)) / TurnOutShare);
        return Math.Clamp(turnIn * turnOut, 0, 1);
    }

    /// <summary>The angle <paramref name="weight"/> of the way from <paramref name="from"/> to <paramref name="to"/>
    /// (degrees), the short way round.</summary>
    public static double BlendDegrees(double from, double to, double weight)
    {
        var difference = ((to - from) % 360 + 540) % 360 - 180;
        return from + difference * Math.Clamp(weight, 0, 1);
    }
}
