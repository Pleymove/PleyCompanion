// The Éclat's motion and its "Reduce motion" variant (0.13.0).

using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.Pointing;

public class CursorChoreographyTests
{
    [Fact]
    public void TheDefaultsAreTheStudysNumbers()
    {
        var motion = CursorChoreography.Default;
        Assert.True(motion.AnimatesFlights);
        Assert.Equal(5, motion.TrailEchoes);
        Assert.Equal(0.04, motion.TrailSpacingSeconds);
        Assert.Equal(1.18, motion.LandingScale);
        Assert.Equal(12, motion.HaloMinRadius);
        Assert.Equal(22, motion.HaloMaxRadius);
        Assert.Equal(1.1, motion.OrbitPeriodSeconds);
        Assert.Equal(5, motion.ShakeAmplitude);
        Assert.Equal(0.3, motion.ShakeSeconds);
        Assert.Equal(2, motion.RippleRings);
        Assert.Same(CursorChoreography.Default, CursorChoreography.For(reduceMotion: false));
    }

    [Fact]
    public void ReducedMotionNeitherTravelsNorTrailsNorBreathesNorShakes()
    {
        var motion = CursorChoreography.For(reduceMotion: true);
        Assert.False(motion.AnimatesFlights);
        Assert.Equal(0, motion.TrailEchoes);
        Assert.Equal(0, motion.TrailOpacity(1));
        Assert.Equal(1, motion.BreathScale(0.7));
        Assert.Equal(1, motion.LandingBounce(0.05));
        Assert.Equal(0, motion.ShakeOffset(0.1));
        Assert.False(motion.OrbitMoves);
        Assert.False(motion.RippleGrows);
        Assert.Equal(1, motion.RippleRings);
        Assert.Equal(0, motion.SpeakingPulseHertz);
        Assert.Equal(0, motion.FrameDrawSeconds);
        Assert.Equal(0, motion.SearchRingTurnSeconds);
        // The halo still says "listening", by its opacity, at one size.
        Assert.Equal(motion.HaloRadius(0), motion.HaloRadius(1));
        Assert.True(CursorChoreography.HaloOpacity(1) > CursorChoreography.HaloOpacity(0));
    }

    [Fact]
    public void TheGesturesStartAndEndAtRest()
    {
        var motion = CursorChoreography.Default;
        Assert.Equal(1, motion.BreathScale(0), 6);
        Assert.InRange(motion.BreathScale(motion.BreathPeriodSeconds / 2), 1.039, 1.041);
        Assert.Equal(1.18, motion.LandingBounce(0), 6);
        Assert.Equal(1, motion.LandingBounce(motion.LandingSeconds));
        Assert.Equal(0, motion.ShakeOffset(0), 6);
        Assert.Equal(0, motion.ShakeOffset(motion.ShakeSeconds));
        Assert.True(Math.Abs(motion.ShakeOffset(motion.ShakeSeconds / (4 * motion.ShakeCycles))) > 2);
    }

    [Fact]
    public void TheTrailFadesAwayFromThePointerAndTheHaloFollowsTheVoice()
    {
        var motion = CursorChoreography.Default;
        Assert.Equal(0.35, motion.TrailOpacity(1), 6);
        Assert.Equal(0.05, motion.TrailOpacity(5), 6);
        Assert.True(motion.TrailOpacity(2) < motion.TrailOpacity(1));
        Assert.Equal(0, motion.TrailOpacity(6));
        Assert.Equal(12, motion.HaloRadius(0));
        Assert.Equal(22, motion.HaloRadius(1));
        Assert.Equal(22, motion.HaloRadius(3));
    }
}
