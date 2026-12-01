// The Éclat's motion (0.13.0-beta.2), in one testable place: how long each gesture lasts and how far it goes. The
// overlay reads these numbers instead of hard-coding them, and "Reduce motion" (the app's setting or Windows' animation
// preference) swaps in a variant where nothing travels, trails, breathes or sways: the pointer appears where it is going
// and every state is shown by something that stays still.
//
// beta.2 follows the 30 November mock-up, made calmer after Pierre's review of beta.1: no bounce anywhere (the pointer
// settles from slightly larger, without overshoot), a slight stretch in flight, a soft streak instead of ghost copies,
// a slow sway instead of a shake, and frames traced with an ease rather than at a constant speed.
//
// 0.13.0-beta.6, "améliorer les transitions entre écoute, réflexion, parole et pointage": what the Éclat shows in each
// activity (CursorLayers) and how it goes from one to the next (CursorStateBlend). The arrow and the voice bars always
// add up to one, so the two never show at once in full and the pointer never blinks out between them; the bars flatten
// into the arrow's middle as it grows back, the thinking dots come out of it and go back in, the speaking glow fades in
// and out instead of switching. Each change takes 150 to 300 ms with an ease in and out; a change that arrives during
// another starts from what is on screen. Reduced motion shows the new state at once.

using OpenClicky.Core.Companion;

namespace OpenClicky.Core.Pointing;

public sealed record CursorChoreography
{
    /// <summary>Flights travel along their arc (false: fade out where it is, fade in at the target).</summary>
    public bool AnimatesFlights { get; init; } = true;
    /// <summary>The fade used in place of a flight under reduced motion, in seconds.</summary>
    public double ReducedFlightFadeSeconds { get; init; } = 0.12;

    /// <summary>The streak behind a flight: how much of the path it covers (seconds of travel) and its strongest opacity.
    /// 0 seconds: no streak.</summary>
    public double StreakSeconds { get; init; } = 0.14;
    public double StreakOpacity { get; init; } = 0.45;

    /// <summary>Stretch along the direction of travel at full speed (1 + this, halfway through the flight).</summary>
    public double FlightStretch { get; init; } = 0.06;

    /// <summary>The arrival: the pointer lands this much larger and settles to 1 over the duration, easing out, never
    /// below 1 (no bounce).</summary>
    public double LandingScale { get; init; } = 1.07;
    public double LandingSeconds { get; init; } = 0.32;

    /// <summary>Breathing once the mouse rests: 1 → 1 + amplitude and back over the period. 0 = still.</summary>
    public double BreathAmplitude { get; init; } = 0.03;
    public double BreathPeriodSeconds { get; init; } = 2.8;
    /// <summary>The mouse must rest this long before the pointer breathes and the frame loop may stop.</summary>
    public double RestAfterSeconds { get; init; } = 1.5;

    /// <summary>The sparkle twinkles at most this often while resting (seconds between twinkles; 0 = never).</summary>
    public double SparkleIntervalSeconds { get; init; } = 7.0;

    /// <summary>Listening halo: radius follows the microphone between these (DIPs).</summary>
    public double HaloMinRadius { get; init; } = 12;
    public double HaloMaxRadius { get; init; } = 22;
    /// <summary>The halo's radius follows the level (false: a still halo whose opacity follows it).</summary>
    public bool HaloGrows { get; init; } = true;
    /// <summary>How fast the halo follows the microphone (seconds to cover most of a change): smooth, never jittery.</summary>
    public double HaloSmoothingSeconds { get; init; } = 0.09;

    /// <summary>Thinking: two dots orbiting once per period (false: three still dots lit in turn).</summary>
    public bool OrbitMoves { get; init; } = true;
    public double OrbitPeriodSeconds { get; init; } = 1.2;
    public double OrbitRadius { get; init; } = 17;

    /// <summary>Speaking: the glow swells and fades at this rate (0 = a steady glow).</summary>
    public double SpeakingPulseHertz { get; init; } = 1.0;

    /// <summary>"Not found": a soft side-to-side sway of this many DIPs, this many times, fading over the duration.</summary>
    public double ShakeAmplitude { get; init; } = 4;
    public int ShakeCycles { get; init; } = 2;
    public double ShakeSeconds { get; init; } = 0.45;

    /// <summary>The demonstrated click: rings that grow from the tip (false: one ring that fades where it is).</summary>
    public bool RippleGrows { get; init; } = true;
    public int RippleRings { get; init; } = 2;
    public double RippleSeconds { get; init; } = 0.55;
    public double RippleRingGapSeconds { get; init; } = 0.16;

    /// <summary>The target frame is traced round its rectangle over this long (0 = drawn at once), held, then faded.</summary>
    public double FrameDrawSeconds { get; init; } = 0.7;
    /// <summary>The frame closes in on its element while it is traced: it starts this much larger (1: no focus).</summary>
    public double FrameFocusScale { get; init; } = 1.05;
    /// <summary>After closing, the frame's soft glow settles to a quieter level over this many seconds (0: no settling).</summary>
    public double FrameSettleSeconds { get; init; } = 0.6;
    /// <summary>The dashed zone of an estimate turns once in this many seconds (0 = still).</summary>
    public double ZoneTurnSeconds { get; init; } = 9.0;
    /// <summary>The ring under a bare point settles in over this long (0 = at once).</summary>
    public double PointMarkSeconds { get; init; } = 0.5;

    /// <summary>The listening waveform (0.13.0-beta.4): OpenClicky's five bars, in violet, in place of the arrow. Whether
    /// they ripple on their own (a slow wave across the bars, and a flicker that keeps loud speech from moving them as one
    /// block); false: they only follow the microphone.</summary>
    public bool VoiceBarsRipple { get; init; } = true;
    /// <summary>How long the arrow and the bars take to give way to each other, in seconds.</summary>
    public double VoiceBarsSwapSeconds { get; init; } = 0.22;

    /// <summary>Changes between listening, thinking, speaking and pointing are eased (false: shown at once).</summary>
    public bool AnimatesStateChanges { get; init; } = true;
    /// <summary>The bounds of every eased state change, in seconds.</summary>
    public const double MinimumStateChangeSeconds = 0.15;
    public const double MaximumStateChangeSeconds = 0.30;

    public const int VoiceBarCount = 5;
    public const double VoiceBarWidth = 2.6;
    public const double VoiceBarGap = 2.2;
    public const double VoiceBarMinHeight = 3;
    public const double VoiceBarMaxRise = 13;
    /// <summary>Taller in the middle, as in OpenClicky.</summary>
    public static IReadOnlyList<double> VoiceBarProfile { get; } = [0.45, 0.75, 1.0, 0.75, 0.45];

    public static CursorChoreography Default { get; } = new();

    /// <summary>The variant for "Reduce motion": nothing travels, trails, breathes, orbits, grows or sways.</summary>
    public static CursorChoreography Reduced { get; } = new()
    {
        AnimatesFlights = false,
        StreakSeconds = 0,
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
        FrameFocusScale = 1,
        FrameSettleSeconds = 0,
        ZoneTurnSeconds = 0,
        PointMarkSeconds = 0,
        VoiceBarsRipple = false,
        VoiceBarsSwapSeconds = 0,
        AnimatesStateChanges = false,
    };

    public static CursorChoreography For(bool reduceMotion) => reduceMotion ? Reduced : Default;

    /// <summary>What the Éclat is doing, from the voice state and whether it is flying to, or pointing at, a target.
    /// Listening wins (the person is talking); then pointing; then thinking or speaking.</summary>
    public static CursorActivity ActivityFor(CompanionVoiceState voiceState, bool isPointing) => voiceState switch
    {
        CompanionVoiceState.Listening => CursorActivity.Listening,
        _ when isPointing => CursorActivity.Pointing,
        CompanionVoiceState.Processing => CursorActivity.Thinking,
        CompanionVoiceState.Responding => CursorActivity.Speaking,
        _ => CursorActivity.Idle,
    };

    /// <summary>How long the Éclat takes to go from <paramref name="from"/> to <paramref name="to"/>, in seconds: 0.15 to
    /// 0.30 (0 for no change, or under reduced motion). The bars swap with the arrow over VoiceBarsSwapSeconds; the dots
    /// come out quickly (0.18 s); the glow comes in over 0.2 s and fades away more slowly (0.28 s); pointing takes over
    /// fast (0.16 s), because the flight starts at once.</summary>
    public double StateChangeSeconds(CursorActivity from, CursorActivity to)
    {
        if (!AnimatesStateChanges || from == to) return 0;
        var seconds = (from, to) switch
        {
            (_, CursorActivity.Listening) or (CursorActivity.Listening, _) => VoiceBarsSwapSeconds,
            (_, CursorActivity.Pointing) => 0.16,
            (_, CursorActivity.Thinking) => 0.18,
            (_, CursorActivity.Speaking) => 0.2,
            (CursorActivity.Speaking, CursorActivity.Idle) => 0.28,
            (CursorActivity.Pointing, CursorActivity.Idle) => 0.24,
            _ => 0.2,
        };
        return Math.Clamp(seconds, MinimumStateChangeSeconds, MaximumStateChangeSeconds);
    }

    /// <summary>The speaking glow (PleyCursorView.GlowLevel) <paramref name="secondsSpeaking"/> into the answer, scaled
    /// by the glow layer, so it fades in and out with the state instead of switching on or off.</summary>
    public double SpeakingGlow(double secondsSpeaking, double glowLayer)
    {
        var layer = Math.Clamp(glowLayer, 0, 1);
        if (layer <= 0) return 0;
        var pulse = SpeakingPulseHertz > 0 ? 0.5 - 0.5 * Math.Cos(2 * Math.PI * SpeakingPulseHertz * Math.Max(secondsSpeaking, 0)) : 0.6;
        return layer * pulse;
    }

    /// <summary>How far out the thinking dots are, as a share of OrbitRadius, while they appear or go
    /// (<paramref name="presence"/> 0…1): they come out of the arrow's middle and go back into it.</summary>
    public static double OrbitReach(double presence) => 0.4 + 0.6 * EaseOut(presence);

    /// <summary>Cubic ease-out, 0…1 → 0…1.</summary>
    public static double EaseOut(double progress)
    {
        var clamped = Math.Clamp(progress, 0, 1);
        var inverse = 1 - clamped;
        return 1 - inverse * inverse * inverse;
    }

    /// <summary>Cubic ease-in-out, 0…1 → 0…1.</summary>
    public static double EaseInOut(double progress)
    {
        var clamped = Math.Clamp(progress, 0, 1);
        return clamped < 0.5 ? 4 * clamped * clamped * clamped : 1 - Math.Pow(-2 * clamped + 2, 3) / 2;
    }

    /// <summary>The breathing scale at <paramref name="seconds"/>, 1 when the choreography does not breathe.</summary>
    public double BreathScale(double seconds) =>
        BreathAmplitude <= 0 || BreathPeriodSeconds <= 0 ? 1 : 1 + BreathAmplitude * (0.5 - 0.5 * Math.Cos(2 * Math.PI * seconds / BreathPeriodSeconds));

    /// <summary>The arrival's scale <paramref name="seconds"/> after landing: LandingScale at 0, easing out to exactly 1,
    /// never below it.</summary>
    public double LandingSettle(double seconds)
    {
        if (LandingSeconds <= 0 || LandingScale == 1 || seconds >= LandingSeconds || seconds < 0) return 1;
        return LandingScale + (1 - LandingScale) * EaseOut(seconds / LandingSeconds);
    }

    /// <summary>The sway's horizontal offset <paramref name="seconds"/> after it started; 0 outside it. A sine whose
    /// amplitude fades with an ease, so it starts and ends at rest.</summary>
    public double ShakeOffset(double seconds)
    {
        if (ShakeAmplitude <= 0 || ShakeSeconds <= 0 || seconds < 0 || seconds >= ShakeSeconds) return 0;
        var progress = seconds / ShakeSeconds;
        return ShakeAmplitude * Math.Sin(2 * Math.PI * ShakeCycles * progress) * (1 - EaseInOut(progress));
    }

    /// <summary>The height of bar <paramref name="index"/> (0…4) for a 0…1 microphone level (already eased),
    /// <paramref name="seconds"/> into listening: at least VoiceBarMinHeight, at most VoiceBarMinHeight + VoiceBarMaxRise
    /// + the ripple. As OpenClicky: the level raises the bars along the profile; a gentle wave keeps them alive in
    /// silence.</summary>
    public double VoiceBarHeight(int index, double level, double seconds)
    {
        var profile = VoiceBarProfile[Math.Clamp(index, 0, VoiceBarCount - 1)];
        var clamped = Math.Clamp(level, 0, 1);
        if (!VoiceBarsRipple) return VoiceBarMinHeight + VoiceBarMaxRise * clamped * profile;
        var flicker = 0.82 + 0.18 * Math.Sin(seconds * 8.3 + index * 1.7);
        var wave = (Math.Sin(seconds * 3.6 - index * 0.55) + 1) / 2 * 1.6;
        return VoiceBarMinHeight + VoiceBarMaxRise * clamped * profile * flicker + wave;
    }

    /// <summary>The bar's height while the bars come or go (<paramref name="presence"/> 0…1, CursorLayers.Bars): they
    /// flatten into a row of dots as they give way to the arrow, and rise out of it as they take its place.</summary>
    public double VoiceBarHeight(int index, double level, double seconds, double presence)
    {
        var full = VoiceBarHeight(index, level, seconds);
        return VoiceBarMinHeight + (full - VoiceBarMinHeight) * Math.Clamp(presence, 0, 1);
    }

    /// <summary>The tallest a bar can be.</summary>
    public double VoiceBarMaxHeight => VoiceBarMinHeight + VoiceBarMaxRise + (VoiceBarsRipple ? 1.6 : 0);

    /// <summary>The listening halo's radius for a 0…1 level.</summary>
    public double HaloRadius(double level) =>
        HaloGrows ? HaloMinRadius + (HaloMaxRadius - HaloMinRadius) * Math.Clamp(level, 0, 1) : (HaloMinRadius + HaloMaxRadius) / 2;

    /// <summary>The listening halo's opacity for a 0…1 level.</summary>
    public static double HaloOpacity(double level) => 0.25 + 0.35 * Math.Clamp(level, 0, 1);

    /// <summary>Moves <paramref name="current"/> toward <paramref name="target"/> over <paramref name="deltaSeconds"/>
    /// with the halo's smoothing (an exponential follow: no step, no overshoot).</summary>
    public double SmoothLevel(double current, double target, double deltaSeconds)
    {
        if (HaloSmoothingSeconds <= 0 || deltaSeconds <= 0) return target;
        var follow = 1 - Math.Exp(-deltaSeconds / HaloSmoothingSeconds);
        return current + (target - current) * follow;
    }

    /// <summary>The frame's scale round its centre while it is traced: FrameFocusScale at the start, exactly 1 once
    /// traced, eased out (no undershoot).</summary>
    public double FrameFocus(double seconds) =>
        FrameFocusScale == 1 || FrameDrawSeconds <= 0 ? 1 : FrameFocusScale + (1 - FrameFocusScale) * EaseOut(seconds / FrameDrawSeconds);

    /// <summary>The soft glow's strength <paramref name="seconds"/> after the frame started: full while tracing, easing
    /// to 55 % once it has closed.</summary>
    public double FrameGlow(double seconds)
    {
        if (FrameSettleSeconds <= 0) return 0.55;
        var after = seconds - FrameDrawSeconds;
        return after <= 0 ? 1 : 1 - 0.45 * EaseInOut(after / FrameSettleSeconds);
    }

    /// <summary>How much of a frame is traced <paramref name="seconds"/> after it started, 0…1, eased.</summary>
    public double FrameProgress(double seconds) =>
        FrameDrawSeconds <= 0 ? 1 : seconds <= 0 ? 0 : EaseInOut(seconds / FrameDrawSeconds);

    /// <summary>Ring number <paramref name="ring"/> (0-based) of the click, <paramref name="seconds"/> after it:
    /// (scale, opacity), or null when that ring is not showing.</summary>
    public (double Scale, double Opacity)? RippleRing(int ring, double seconds)
    {
        if (ring < 0 || ring >= RippleRings) return null;
        var local = seconds - ring * RippleRingGapSeconds;
        if (local < 0 || local >= RippleSeconds) return null;
        var progress = local / RippleSeconds;
        var scale = RippleGrows ? 0.35 + 0.85 * EaseOut(progress) : 1;
        var opacity = (ring == 0 ? 0.85 : 0.5) * (1 - EaseInOut(progress));
        return (scale, opacity);
    }

    /// <summary>Whether a click that started <paramref name="seconds"/> ago is still drawing.</summary>
    public bool RippleIsActive(double seconds) => seconds >= 0 && seconds < RippleSeconds + Math.Max(0, RippleRings - 1) * RippleRingGapSeconds;
}

/// <summary>What the Éclat is doing, for its look (CursorChoreography.ActivityFor).</summary>
public enum CursorActivity
{
    /// <summary>Following the mouse, nothing said.</summary>
    Idle,
    /// <summary>The voice bars in the arrow's place.</summary>
    Listening,
    /// <summary>The arrow at 80 %, two dots in orbit.</summary>
    Thinking,
    /// <summary>The arrow with a glow that swells and fades.</summary>
    Speaking,
    /// <summary>Flying to, or pointing at, a target: the arrow alone, its streak and the target's mark.</summary>
    Pointing,
}

/// <summary>How much of each of the Éclat's visuals shows, 0…1. <paramref name="Arrow"/> and <paramref name="Bars"/>
/// always add up to 1 (one takes the other's place); <paramref name="ArrowDim"/> is the arrow's own opacity (0.8 while
/// thinking).</summary>
public readonly record struct CursorLayers(double Arrow, double Bars, double Orbit, double Glow, double ArrowDim)
{
    /// <summary>What shows once <paramref name="activity"/> has settled.</summary>
    public static CursorLayers For(CursorActivity activity) => activity switch
    {
        CursorActivity.Listening => new(0, 1, 0, 0, 1),
        CursorActivity.Thinking => new(1, 0, 1, 0, 0.8),
        CursorActivity.Speaking => new(1, 0, 0, 1, 1),
        _ => new(1, 0, 0, 0, 1),
    };

    /// <summary>The arrow's opacity.</summary>
    public double ArrowOpacity => Arrow * ArrowDim;
    /// <summary>The arrow shrinks a little as the bars take its place, and grows back with them gone.</summary>
    public double ArrowScale => 0.7 + 0.3 * Arrow;
    /// <summary>The bars grow out of the arrow's middle, and shrink back into it.</summary>
    public double BarsScale => 0.7 + 0.3 * Bars;

    /// <summary><paramref name="weight"/> (0…1) of the way from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static CursorLayers Blend(CursorLayers from, CursorLayers to, double weight)
    {
        var w = Math.Clamp(weight, 0, 1);
        return new(
            from.Arrow + (to.Arrow - from.Arrow) * w,
            from.Bars + (to.Bars - from.Bars) * w,
            from.Orbit + (to.Orbit - from.Orbit) * w,
            from.Glow + (to.Glow - from.Glow) * w,
            from.ArrowDim + (to.ArrowDim - from.ArrowDim) * w);
    }
}

/// <summary>The Éclat's look as it goes from one activity to the next: an eased blend of CursorLayers over
/// CursorChoreography.StateChangeSeconds. It keeps no clock: the overlay passes the time with each frame, and the blend
/// is over once <see cref="IsAnimating"/> is false, so the frame loop can rest.</summary>
public sealed class CursorStateBlend
{
    private CursorLayers from;
    private CursorLayers to;
    private double startedAt;
    private double duration;

    public CursorStateBlend(CursorActivity initial = CursorActivity.Idle)
    {
        Activity = initial;
        from = to = CursorLayers.For(initial);
    }

    public CursorActivity Activity { get; private set; }

    /// <summary>Moves toward <paramref name="activity"/> and returns what shows at <paramref name="now"/> (seconds). A
    /// change during another starts from what is on screen; under reduced motion the new look shows at once.</summary>
    public CursorLayers Update(CursorActivity activity, double now, CursorChoreography choreography)
    {
        if (activity != Activity)
        {
            var current = ValueAt(now);
            duration = choreography.StateChangeSeconds(Activity, activity);
            from = current;
            to = CursorLayers.For(activity);
            startedAt = now;
            Activity = activity;
        }
        else if (!choreography.AnimatesStateChanges && duration > 0)
        {
            // Reduced motion turned on during a change: finish it now.
            duration = 0;
        }
        return ValueAt(now);
    }

    /// <summary>What shows at <paramref name="now"/>, without changing anything.</summary>
    public CursorLayers ValueAt(double now)
    {
        if (duration <= 0 || now - startedAt >= duration) return to;
        return CursorLayers.Blend(from, to, CursorChoreography.EaseInOut((now - startedAt) / duration));
    }

    /// <summary>Whether a change is still under way at <paramref name="now"/>.</summary>
    public bool IsAnimating(double now) => duration > 0 && now - startedAt < duration;

    /// <summary>Shows <paramref name="activity"/> at once.</summary>
    public void Snap(CursorActivity activity)
    {
        Activity = activity;
        from = to = CursorLayers.For(activity);
        duration = 0;
    }
}
