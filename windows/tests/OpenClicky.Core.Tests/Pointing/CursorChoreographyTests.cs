// The Éclat's motion and its "Reduce motion" variant (0.13.0-beta.2: the mock-up's numbers, calmer, no bounce).

using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.Pointing;

public class CursorChoreographyTests
{
    [Fact]
    public void TheDefaultsAreTheMockUpsNumbers()
    {
        var motion = CursorChoreography.Default;
        Assert.True(motion.AnimatesFlights);
        Assert.Equal(0.06, motion.FlightStretch);
        Assert.Equal(12, motion.HaloMinRadius);
        Assert.Equal(22, motion.HaloMaxRadius);
        Assert.Equal(17, motion.OrbitRadius);
        Assert.Equal(2, motion.RippleRings);
        Assert.True(motion.StreakSeconds > 0);
        Assert.Same(CursorChoreography.Default, CursorChoreography.For(reduceMotion: false));
    }

    [Fact]
    public void ReducedMotionNeitherTravelsNorTrailsNorBreathesNorSways()
    {
        var motion = CursorChoreography.For(reduceMotion: true);
        Assert.False(motion.AnimatesFlights);
        Assert.Equal(0, motion.StreakSeconds);
        Assert.Equal(1, motion.BreathScale(0.7));
        Assert.Equal(1, motion.LandingSettle(0.05));
        Assert.Equal(0, motion.ShakeOffset(0.1));
        Assert.False(motion.OrbitMoves);
        Assert.False(motion.RippleGrows);
        Assert.Equal(1, motion.RippleRings);
        Assert.Equal(1, motion.RippleRing(0, 0.2)!.Value.Scale);
        Assert.Null(motion.RippleRing(1, 0.3));
        Assert.Equal(0, motion.SpeakingPulseHertz);
        Assert.Equal(1, motion.FrameProgress(0));
        Assert.Equal(0, motion.ZoneTurnSeconds);
        // The halo still says "listening", by its opacity, at one size.
        Assert.Equal(motion.HaloRadius(0), motion.HaloRadius(1));
        Assert.True(CursorChoreography.HaloOpacity(1) > CursorChoreography.HaloOpacity(0));
    }

    [Fact]
    public void TheArrivalSettlesWithoutABounce()
    {
        var motion = CursorChoreography.Default;
        Assert.Equal(motion.LandingScale, motion.LandingSettle(0), 6);
        Assert.Equal(1, motion.LandingSettle(motion.LandingSeconds));
        var previous = motion.LandingSettle(0);
        for (var step = 1; step <= 100; step++)
        {
            var scale = motion.LandingSettle(motion.LandingSeconds * step / 100.0);
            Assert.True(scale >= 1, "never smaller than at rest");
            Assert.True(scale <= previous + 1e-9, "only ever shrinks back: no overshoot");
            previous = scale;
        }
    }

    [Fact]
    public void TheGesturesStartAndEndAtRest()
    {
        var motion = CursorChoreography.Default;
        Assert.Equal(1, motion.BreathScale(0), 6);
        Assert.InRange(motion.BreathScale(motion.BreathPeriodSeconds / 2), 1.029, 1.031);
        Assert.Equal(0, motion.ShakeOffset(0), 6);
        Assert.Equal(0, motion.ShakeOffset(motion.ShakeSeconds));
        Assert.True(Math.Abs(motion.ShakeOffset(motion.ShakeSeconds / (4 * motion.ShakeCycles))) > 1.5);
        Assert.True(Math.Abs(motion.ShakeOffset(motion.ShakeSeconds * 0.98)) < 0.1, "the sway fades out");
        Assert.Equal(0, motion.FrameProgress(0));
        Assert.Equal(1, motion.FrameProgress(motion.FrameDrawSeconds), 6);
        Assert.InRange(motion.FrameProgress(motion.FrameDrawSeconds / 2), 0.45, 0.55);
    }

    [Fact]
    public void TheClickRingsGrowAndFadeOneAfterTheOther()
    {
        var motion = CursorChoreography.Default;
        Assert.NotNull(motion.RippleRing(0, 0));
        Assert.Null(motion.RippleRing(1, 0));
        Assert.NotNull(motion.RippleRing(1, motion.RippleRingGapSeconds + 0.01));
        var early = motion.RippleRing(0, 0.05)!.Value;
        var late = motion.RippleRing(0, motion.RippleSeconds - 0.05)!.Value;
        Assert.True(late.Scale > early.Scale);
        Assert.True(late.Opacity < early.Opacity);
        Assert.True(motion.RippleIsActive(motion.RippleSeconds + 0.05));
        Assert.False(motion.RippleIsActive(motion.RippleSeconds + motion.RippleRingGapSeconds + 0.01));
    }

    [Fact]
    public void TheHaloFollowsTheVoiceSmoothly()
    {
        var motion = CursorChoreography.Default;
        Assert.Equal(12, motion.HaloRadius(0));
        Assert.Equal(22, motion.HaloRadius(1));
        Assert.Equal(22, motion.HaloRadius(3));
        // One 60 Hz frame covers only part of a jump, and never overshoots.
        var level = motion.SmoothLevel(0, 1, 1 / 60.0);
        Assert.InRange(level, 0.1, 0.3);
        Assert.InRange(motion.SmoothLevel(0, 1, 1), 0.99, 1.0);
    }

    [Fact]
    public void TheEasingsGoFromZeroToOne()
    {
        Assert.Equal(0, CursorChoreography.EaseOut(0));
        Assert.Equal(1, CursorChoreography.EaseOut(1));
        Assert.Equal(0, CursorChoreography.EaseInOut(0));
        Assert.Equal(1, CursorChoreography.EaseInOut(1), 6);
        Assert.Equal(0.5, CursorChoreography.EaseInOut(0.5), 6);
        Assert.Equal(1, CursorChoreography.EaseOut(2));
    }

    [Fact]
    public void VoiceBarsRiseWithTheLevelTallestInTheMiddle()
    {
        var choreography = CursorChoreography.Default;
        for (var time = 0.0; time < 3; time += 0.05)
        {
            for (var index = 0; index < CursorChoreography.VoiceBarCount; index++)
            {
                var quiet = choreography.VoiceBarHeight(index, 0, time);
                var loud = choreography.VoiceBarHeight(index, 1, time);
                Assert.InRange(quiet, CursorChoreography.VoiceBarMinHeight, CursorChoreography.VoiceBarMinHeight + 1.6 + 1e-9);
                Assert.InRange(loud, quiet, choreography.VoiceBarMaxHeight + 1e-9);
            }
        }
        // Without the ripple: exactly the level along the profile, the middle bar tallest.
        var still = CursorChoreography.Reduced;
        Assert.Equal(CursorChoreography.VoiceBarMinHeight, still.VoiceBarHeight(2, 0, 1.3));
        Assert.Equal(CursorChoreography.VoiceBarMinHeight + CursorChoreography.VoiceBarMaxRise, still.VoiceBarHeight(2, 1, 1.3));
        Assert.True(still.VoiceBarHeight(2, 0.6, 0) > still.VoiceBarHeight(1, 0.6, 0));
        Assert.True(still.VoiceBarHeight(1, 0.6, 0) > still.VoiceBarHeight(0, 0.6, 0));
        Assert.Equal(still.VoiceBarHeight(1, 0.6, 0), still.VoiceBarHeight(3, 0.6, 5));
        Assert.Equal(0, still.VoiceBarsSwapSeconds);
    }

    [Fact]
    public void VoiceBarsRippleInSilenceButNotAsOneBlock()
    {
        var choreography = CursorChoreography.Default;
        var heights = Enumerable.Range(0, CursorChoreography.VoiceBarCount).Select(index => choreography.VoiceBarHeight(index, 0, 0.7)).ToArray();
        Assert.True(heights.Distinct().Count() > 1);
        Assert.NotEqual(choreography.VoiceBarHeight(2, 0, 0.1), choreography.VoiceBarHeight(2, 0, 0.5));
    }

    [Fact]
    public void TheFrameClosesInOnItsElementThenItsGlowSettles()
    {
        var motion = CursorChoreography.Default;
        Assert.Equal(motion.FrameFocusScale, motion.FrameFocus(0), 9);
        Assert.Equal(1, motion.FrameFocus(motion.FrameDrawSeconds), 9);
        Assert.Equal(1, motion.FrameFocus(10), 9);
        var previous = double.MaxValue;
        for (var time = 0.0; time <= motion.FrameDrawSeconds; time += 0.01)
        {
            var focus = motion.FrameFocus(time);
            Assert.InRange(focus, 1, previous);
            previous = focus;
        }
        Assert.Equal(1, motion.FrameGlow(motion.FrameDrawSeconds / 2));
        Assert.Equal(0.55, motion.FrameGlow(motion.FrameDrawSeconds + motion.FrameSettleSeconds), 9);
        Assert.InRange(motion.FrameGlow(motion.FrameDrawSeconds + motion.FrameSettleSeconds / 2), 0.55, 1);

        var still = CursorChoreography.Reduced;
        Assert.Equal(1, still.FrameFocus(0));
        Assert.Equal(0.55, still.FrameGlow(0));
    }
}
