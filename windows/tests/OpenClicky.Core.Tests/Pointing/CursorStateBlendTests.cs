// 0.13.0-beta.6: the Éclat's changes between listening, thinking, speaking and pointing (CursorLayers,
// CursorStateBlend): eased, 150 to 300 ms, never two looks at once in full, never a blink, at once under reduced motion.

using OpenClicky.Core.Companion;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Tests.Pointing;

public class CursorStateBlendTests
{
    private static readonly CursorActivity[] Activities = Enum.GetValues<CursorActivity>();

    [Theory]
    [InlineData(CompanionVoiceState.Idle, false, CursorActivity.Idle)]
    [InlineData(CompanionVoiceState.Listening, false, CursorActivity.Listening)]
    [InlineData(CompanionVoiceState.Processing, false, CursorActivity.Thinking)]
    [InlineData(CompanionVoiceState.Responding, false, CursorActivity.Speaking)]
    [InlineData(CompanionVoiceState.Idle, true, CursorActivity.Pointing)]
    [InlineData(CompanionVoiceState.Processing, true, CursorActivity.Pointing)]
    [InlineData(CompanionVoiceState.Responding, true, CursorActivity.Pointing)]
    [InlineData(CompanionVoiceState.Listening, true, CursorActivity.Listening)]
    public void TheActivityComesFromTheVoiceAndThePointing(CompanionVoiceState voice, bool pointing, CursorActivity expected) =>
        Assert.Equal(expected, CursorChoreography.ActivityFor(voice, pointing));

    [Fact]
    public void EachActivityShowsOneLook()
    {
        Assert.Equal(new CursorLayers(1, 0, 0, 0, 1), CursorLayers.For(CursorActivity.Idle));
        Assert.Equal(new CursorLayers(0, 1, 0, 0, 1), CursorLayers.For(CursorActivity.Listening));
        Assert.Equal(new CursorLayers(1, 0, 1, 0, 0.8), CursorLayers.For(CursorActivity.Thinking));
        Assert.Equal(new CursorLayers(1, 0, 0, 1, 1), CursorLayers.For(CursorActivity.Speaking));
        Assert.Equal(new CursorLayers(1, 0, 0, 0, 1), CursorLayers.For(CursorActivity.Pointing));
        // As in beta.4: the arrow at 80 % while thinking, shrunk to 70 % under the bars.
        Assert.Equal(0.8, CursorLayers.For(CursorActivity.Thinking).ArrowOpacity, 9);
        Assert.Equal(0.7, CursorLayers.For(CursorActivity.Listening).ArrowScale, 9);
        Assert.Equal(1, CursorLayers.For(CursorActivity.Listening).BarsScale, 9);
    }

    [Fact]
    public void EveryChangeTakesBetween150And300Milliseconds()
    {
        var motion = CursorChoreography.Default;
        foreach (var from in Activities)
        {
            foreach (var to in Activities)
            {
                var seconds = motion.StateChangeSeconds(from, to);
                if (from == to) Assert.Equal(0, seconds);
                else Assert.InRange(seconds, 0.15, 0.30);
            }
        }
        // The bars swap with the arrow over the beta.4 swap time; the glow leaves more slowly than it comes.
        Assert.Equal(motion.VoiceBarsSwapSeconds, motion.StateChangeSeconds(CursorActivity.Idle, CursorActivity.Listening));
        Assert.Equal(motion.VoiceBarsSwapSeconds, motion.StateChangeSeconds(CursorActivity.Listening, CursorActivity.Thinking));
        Assert.True(motion.StateChangeSeconds(CursorActivity.Speaking, CursorActivity.Idle) > motion.StateChangeSeconds(CursorActivity.Thinking, CursorActivity.Speaking));
    }

    [Fact]
    public void ReducedMotionChangesAtOnce()
    {
        var still = CursorChoreography.Reduced;
        Assert.False(still.AnimatesStateChanges);
        foreach (var from in Activities)
        {
            foreach (var to in Activities) Assert.Equal(0, still.StateChangeSeconds(from, to));
        }
        var blend = new CursorStateBlend();
        Assert.Equal(CursorLayers.For(CursorActivity.Listening), blend.Update(CursorActivity.Listening, 10, still));
        Assert.False(blend.IsAnimating(10));
        Assert.Equal(CursorLayers.For(CursorActivity.Thinking), blend.Update(CursorActivity.Thinking, 10.01, still));
    }

    [Fact]
    public void ReducedMotionTurnedOnMidChangeFinishesIt()
    {
        var blend = new CursorStateBlend();
        blend.Update(CursorActivity.Listening, 5, CursorChoreography.Default);
        Assert.True(blend.IsAnimating(5.05));
        Assert.Equal(CursorLayers.For(CursorActivity.Listening), blend.Update(CursorActivity.Listening, 5.05, CursorChoreography.Reduced));
        Assert.False(blend.IsAnimating(5.06));
    }

    [Fact]
    public void TheWholeConversationNeverDoublesNorBlinks()
    {
        var motion = CursorChoreography.Default;
        var blend = new CursorStateBlend();
        // Listening, thinking, speaking, then pointing while speaking, back to speaking and to rest; then the same
        // sequence again with each change cut short by the next one.
        var script = new (double At, CursorActivity Activity)[]
        {
            (0.5, CursorActivity.Listening), (2.0, CursorActivity.Thinking), (3.0, CursorActivity.Speaking),
            (4.0, CursorActivity.Pointing), (6.0, CursorActivity.Speaking), (7.0, CursorActivity.Idle),
            (8.00, CursorActivity.Listening), (8.10, CursorActivity.Thinking), (8.17, CursorActivity.Speaking),
            (8.25, CursorActivity.Listening), (8.30, CursorActivity.Pointing), (8.38, CursorActivity.Idle),
        };
        var previous = blend.ValueAt(0);
        var step = 1.0 / 240;
        var next = 0;
        var activity = CursorActivity.Idle;
        for (var now = 0.0; now < 10; now += step)
        {
            while (next < script.Length && script[next].At <= now) activity = script[next++].Activity;
            var layers = blend.Update(activity, now, motion);
            // One takes the other's place: arrow and bars add up to one, so neither both in full nor neither at all.
            Assert.Equal(1, layers.Arrow + layers.Bars, 9);
            Assert.True(Math.Max(layers.ArrowOpacity, layers.Bars) >= 0.4, $"the pointer nearly vanished at {now:F3} s");
            foreach (var value in new[] { layers.Arrow, layers.Bars, layers.Orbit, layers.Glow, layers.ArrowDim })
            {
                Assert.InRange(value, 0, 1);
            }
            // No jump between two frames: at most the steepest step of the shortest ease (slope 3 × 1/240 ÷ 0.15 s).
            var largest = new[]
            {
                Math.Abs(layers.Arrow - previous.Arrow), Math.Abs(layers.Bars - previous.Bars), Math.Abs(layers.Orbit - previous.Orbit),
                Math.Abs(layers.Glow - previous.Glow), Math.Abs(layers.ArrowDim - previous.ArrowDim),
            }.Max();
            Assert.True(largest <= 3 * step / CursorChoreography.MinimumStateChangeSeconds + 1e-9, $"a jump of {largest:F3} at {now:F3} s");
            previous = layers;
        }
        Assert.Equal(CursorLayers.For(CursorActivity.Idle), blend.ValueAt(10));
        Assert.False(blend.IsAnimating(10));
    }

    [Fact]
    public void AChangeSettlesAndThenStopsAnimating()
    {
        var motion = CursorChoreography.Default;
        var blend = new CursorStateBlend();
        Assert.False(blend.IsAnimating(0));
        blend.Update(CursorActivity.Speaking, 1, motion);
        var seconds = motion.StateChangeSeconds(CursorActivity.Idle, CursorActivity.Speaking);
        Assert.True(blend.IsAnimating(1 + seconds / 2));
        var halfway = blend.ValueAt(1 + seconds / 2);
        Assert.Equal(0.5, halfway.Glow, 6);
        Assert.False(blend.IsAnimating(1 + seconds + 1e-9));
        Assert.Equal(CursorLayers.For(CursorActivity.Speaking), blend.ValueAt(1 + seconds + 1e-9));
        // The same activity again changes nothing.
        Assert.Equal(CursorLayers.For(CursorActivity.Speaking), blend.Update(CursorActivity.Speaking, 1 + seconds + 0.01, motion));
        Assert.False(blend.IsAnimating(1 + seconds + 0.01));
        blend.Snap(CursorActivity.Listening);
        Assert.Equal(CursorActivity.Listening, blend.Activity);
        Assert.Equal(CursorLayers.For(CursorActivity.Listening), blend.ValueAt(0));
    }

    [Fact]
    public void ANewChangeStartsFromWhatIsOnScreen()
    {
        var motion = CursorChoreography.Default;
        var blend = new CursorStateBlend();
        blend.Update(CursorActivity.Listening, 0, motion);
        var midway = blend.ValueAt(0.1);
        Assert.InRange(midway.Bars, 0.2, 0.8);
        // Thinking arrives before the bars are fully in: the look carries on from there, no snap back or forward.
        var after = blend.Update(CursorActivity.Thinking, 0.1, motion);
        Assert.Equal(midway, after);
        Assert.Equal(CursorLayers.For(CursorActivity.Thinking), blend.ValueAt(0.1 + motion.StateChangeSeconds(CursorActivity.Listening, CursorActivity.Thinking)));
    }

    [Fact]
    public void TheSpeakingGlowFadesWithItsLayer()
    {
        var motion = CursorChoreography.Default;
        Assert.Equal(0, motion.SpeakingGlow(0, 1), 9);
        Assert.Equal(1, motion.SpeakingGlow(0.5, 1), 9);
        Assert.Equal(0.5, motion.SpeakingGlow(0.5, 0.5), 9);
        Assert.Equal(0, motion.SpeakingGlow(0.5, 0));
        Assert.Equal(0, motion.SpeakingGlow(-3, 1), 9);
        // Reduced motion: a steady glow, still faded by its layer.
        Assert.Equal(0.6, CursorChoreography.Reduced.SpeakingGlow(0.37, 1), 9);
        Assert.Equal(0.3, CursorChoreography.Reduced.SpeakingGlow(0.37, 0.5), 9);
    }

    [Fact]
    public void TheDotsComeOutOfTheArrowsMiddle()
    {
        Assert.Equal(0.4, CursorChoreography.OrbitReach(0), 9);
        Assert.Equal(1, CursorChoreography.OrbitReach(1), 9);
        var previous = 0.0;
        for (var presence = 0.0; presence <= 1; presence += 0.01)
        {
            var reach = CursorChoreography.OrbitReach(presence);
            Assert.InRange(reach, previous, 1);
            previous = reach;
        }
    }

    [Fact]
    public void TheBarsFlattenIntoTheArrowAsTheyGo()
    {
        var motion = CursorChoreography.Default;
        for (var index = 0; index < CursorChoreography.VoiceBarCount; index++)
        {
            Assert.Equal(CursorChoreography.VoiceBarMinHeight, motion.VoiceBarHeight(index, 0.9, 1.3, 0), 9);
            Assert.Equal(motion.VoiceBarHeight(index, 0.9, 1.3), motion.VoiceBarHeight(index, 0.9, 1.3, 1), 9);
            var half = motion.VoiceBarHeight(index, 0.9, 1.3, 0.5);
            Assert.InRange(half, CursorChoreography.VoiceBarMinHeight, motion.VoiceBarHeight(index, 0.9, 1.3));
        }
    }
}
