// The Éclat's motion (0.13.0), in one testable place: how long each gesture lasts and how far it goes. The overlay reads
// these numbers instead of hard-coding them, and "Reduce motion" (the app's setting or Windows' animation preference)
// swaps in a variant where nothing travels, trails, breathes or shakes: the pointer appears where it is going and every
// state is shown by something that stays still.

namespace OpenClicky.Core.Pointing;

public sealed record CursorChoreography
{
    /// <summary>Flights travel along their arc (false: fade out where it is, fade in at the target).</summary>
    public bool AnimatesFlights { get; init; } = true;
    /// <summary>The fade used in place of a flight under reduced motion, in seconds.</summary>
    public double ReducedFlightFadeSeconds { get; init; } = 0.12;

    /// <summary>Comet trail behind a flight: echoes, the gap between them and their opacity range.</summary>
    public int TrailEchoes { get; init; } = 5;
    public double TrailSpacingSeconds { get; init; } = 0.04;
    public double TrailFirstOpacity { get; init; } = 0.35;
    public double TrailLastOpacity { get; init; } = 0.05;

    /// <summary>Stretch along the direction of travel at full speed (replaces the old 1.3× swell for the Éclat).</summary>
    public double FlightStretch { get; init; } = 0.12;

    /// <summary>The landing bounce: starts this big and springs back to 1 over the duration.</summary>
    public double LandingScale { get; init; } = 1.18;
    public double LandingSeconds { get; init; } = 0.35;

    /// <summary>Breathing while the mouse rests: 1 → 1 + amplitude and back over the period. 0 = still.</summary>
    public double BreathAmplitude { get; init; } = 0.04;
    public double BreathPeriodSeconds { get; init; } = 2.8;
    /// <summary>The mouse must rest this long before the pointer breathes and the frame loop may stop.</summary>
    public double RestAfterSeconds { get; init; } = 1.5;

    /// <summary>The sparkle twinkles every so often while resting (seconds between twinkles; 0 = never).</summary>
    public double SparkleIntervalSeconds { get; init; } = 7.0;

    /// <summary>Listening halo: radius follows the microphone between these (DIPs).</summary>
    public double HaloMinRadius { get; init; } = 12;
    public double HaloMaxRadius { get; init; } = 22;
    /// <summary>The halo's radius follows the level (false: a still halo whose opacity follows it).</summary>
    public bool HaloGrows { get; init; } = true;

    /// <summary>Thinking: two dots orbiting once per period (false: three still dots lit in turn).</summary>
    public bool OrbitMoves { get; init; } = true;
    public double OrbitPeriodSeconds { get; init; } = 1.1;
    public double OrbitRadius { get; init; } = 15;

    /// <summary>Speaking: the glow pulses at this rate when no audio level is known (0 = a steady glow).</summary>
    public double SpeakingPulseHertz { get; init; } = 1.2;

    /// <summary>"Not found": a side-to-side shake of this many DIPs, this many times, over the duration (0 = none).</summary>
    public double ShakeAmplitude { get; init; } = 5;
    public int ShakeCycles { get; init; } = 3;
    public double ShakeSeconds { get; init; } = 0.3;

    /// <summary>The click ripple: two rings that grow (false: one ring that fades where it is).</summary>
    public bool RippleGrows { get; init; } = true;
    public int RippleRings { get; init; } = 2;

    /// <summary>The target frame is drawn round its rectangle over this long (0 = drawn at once), then held, then faded.</summary>
    public double FrameDrawSeconds { get; init; } = 0.25;
    /// <summary>The search ring turns once in this many seconds (0 = still).</summary>
    public double SearchRingTurnSeconds { get; init; } = 4.0;

    public static CursorChoreography Default { get; } = new();

    /// <summary>The variant for "Reduce motion": nothing travels, trails, breathes, orbits, grows or shakes.</summary>
    public static CursorChoreography Reduced { get; } = new()
    {
        AnimatesFlights = false,
        TrailEchoes = 0,
        FlightStretch = 0,
        LandingScale = 1,
        LandingSeconds = 0,
        BreathAmplitude = 0,
        SparkleIntervalSeconds = 0,
        HaloGrows = false,
        OrbitMoves = false,
        SpeakingPulseHertz = 0,
        ShakeAmplitude = 0,
        ShakeCycles = 0,
        ShakeSeconds = 0,
        RippleGrows = false,
        RippleRings = 1,
        FrameDrawSeconds = 0,
        SearchRingTurnSeconds = 0,
    };

    public static CursorChoreography For(bool reduceMotion) => reduceMotion ? Reduced : Default;

    /// <summary>The breathing scale at <paramref name="seconds"/>, 1 when the choreography does not breathe.</summary>
    public double BreathScale(double seconds) =>
        BreathAmplitude <= 0 || BreathPeriodSeconds <= 0 ? 1 : 1 + BreathAmplitude * (0.5 - 0.5 * Math.Cos(2 * Math.PI * seconds / BreathPeriodSeconds));

    /// <summary>The landing bounce <paramref name="seconds"/> after arriving: LandingScale at 0, settling to 1.</summary>
    public double LandingBounce(double seconds)
    {
        if (LandingSeconds <= 0 || LandingScale == 1 || seconds >= LandingSeconds || seconds < 0) return 1;
        var progress = seconds / LandingSeconds;
        return 1 + (LandingScale - 1) * Math.Exp(-4 * progress) * Math.Cos(2.5 * Math.PI * progress) * (1 - progress);
    }

    /// <summary>The shake's horizontal offset <paramref name="seconds"/> after it started; 0 outside it.</summary>
    public double ShakeOffset(double seconds)
    {
        if (ShakeAmplitude <= 0 || ShakeSeconds <= 0 || seconds < 0 || seconds >= ShakeSeconds) return 0;
        var progress = seconds / ShakeSeconds;
        return ShakeAmplitude * Math.Sin(2 * Math.PI * ShakeCycles * progress) * (1 - progress);
    }

    /// <summary>The listening halo's radius for a 0…1 level.</summary>
    public double HaloRadius(double level) =>
        HaloGrows ? HaloMinRadius + (HaloMaxRadius - HaloMinRadius) * Math.Clamp(level, 0, 1) : (HaloMinRadius + HaloMaxRadius) / 2;

    /// <summary>The listening halo's opacity for a 0…1 level.</summary>
    public static double HaloOpacity(double level) => 0.25 + 0.35 * Math.Clamp(level, 0, 1);

    /// <summary>Opacity of the trail echo number <paramref name="index"/> (1 = nearest the pointer).</summary>
    public double TrailOpacity(int index)
    {
        if (TrailEchoes <= 0 || index < 1 || index > TrailEchoes) return 0;
        if (TrailEchoes == 1) return TrailFirstOpacity;
        return TrailFirstOpacity + (TrailLastOpacity - TrailFirstOpacity) * (index - 1) / (TrailEchoes - 1);
    }
}
