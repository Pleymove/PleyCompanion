// Speaking over the answer in hands-free mode: an answer heard back through loudspeakers never stops itself, a voice
// clearly louder than it does within about a quarter of a second, and the voice is handed on whole to the next turn.

using OpenClicky.Core.Speech;

namespace OpenClicky.Core.Tests.Speech;

public class BargeInTests
{
    private const float Room = 0.002f;

    /// <summary>An answer-like signal: syllables of a tone at <paramref name="level"/> RMS, with short gaps between words.</summary>
    private static float[] Answer(int frame, float level)
    {
        var syllable = frame % 12 < 9;
        var peak = level * MathF.Sqrt(2) * (syllable ? 1 : 0.1f) * (1 + 0.3f * MathF.Sin(frame * 0.7f));
        return Tone(frame, peak, 180);
    }

    private static float[] Tone(int frame, float peak, float hertz) =>
        Enumerable.Range(0, BargeInDetector.FrameLength).Select(index =>
        {
            var time = (float)(frame * BargeInDetector.FrameLength + index) / UtteranceDetector.SampleRate;
            return peak * MathF.Sin(2 * MathF.PI * hertz * time) + Room * MathF.Sin(2 * MathF.PI * 50 * time);
        }).ToArray();

    private static float[] Plus(float[] first, float[] second) => first.Zip(second, (a, b) => a + b).ToArray();

    /// <summary>The frame where it triggers, or null.</summary>
    private static int? Run(BargeInDetector detector, int frames, Func<int, float[]> microphone)
    {
        for (var frame = 0; frame < frames; frame++)
            if (detector.Process(microphone(frame))) return frame;
        return null;
    }

    [Theory]
    [InlineData(0.01f)]
    [InlineData(0.05f)]
    [InlineData(0.2f)]
    public void TheAnswersOwnEchoNeverStopsIt(float echo)
    {
        Assert.Null(Run(new BargeInDetector(Room), 50 * 30, frame => Answer(frame, echo)));
    }

    [Fact]
    public void AVoiceClearlyLouderThanTheEchoStopsItWithinAQuarterOfASecond()
    {
        var detector = new BargeInDetector(Room);
        const int voiceFrom = 150;
        var at = Run(detector, 400, frame => frame < voiceFrom
            ? Answer(frame, 0.05f)
            : Plus(Answer(frame, 0.05f), Tone(frame, 0.5f, 240)));
        Assert.NotNull(at);
        Assert.InRange(at!.Value - voiceFrom, BargeInDetector.FramesToTrigger - 1, BargeInDetector.Window);
        Assert.True(detector.HasTriggered);
        Assert.False(detector.Process(Tone(401, 0.5f, 240)));
    }

    [Fact]
    public void AVoiceNoLouderThanTheEchoDoesNotStopIt()
    {
        var at = Run(new BargeInDetector(Room), 400, frame => frame < 150
            ? Answer(frame, 0.05f)
            : Plus(Answer(frame, 0.05f), Tone(frame, 0.05f, 240)));
        Assert.Null(at);
    }

    [Fact]
    public void WithAHeadsetTheBarIsTheRoomNotTheAnswer()
    {
        var detector = new BargeInDetector(Room);
        var at = Run(detector, 300, frame => frame < 100 ? Tone(frame, 0, 0) : Tone(frame, 0.04f, 240));
        Assert.NotNull(at);
        Assert.Equal(BargeInDetector.MinimumLevel, detector.Threshold);
    }

    [Fact]
    public void NothingInTheFirstSecondStopsTheAnswer()
    {
        var at = Run(new BargeInDetector(Room), BargeInDetector.LearningFrames, frame => Tone(frame, 0.5f, 240));
        Assert.Null(at);
    }

    [Fact]
    public void TheVoiceIsHandedOnSoItsTurnStartsAtOnce()
    {
        var bargeIn = new BargeInDetector(Room);
        var frame = 0;
        while (!bargeIn.Process(frame < 100 ? Answer(frame, 0.01f) : Tone(frame, 0.3f, 240))) frame++;
        var heard = bargeIn.HeardFrames;
        Assert.Equal(BargeInDetector.PrerollFrames, heard.Count);

        var turn = new UtteranceDetector();
        turn.Seed(Room);
        Assert.True(turn.IsWarm);
        var events = heard.Select(turn.Process).Where(detected => detected is not null).ToList();
        Assert.IsType<UtteranceDetector.Event.Started>(Assert.Single(events));
        Assert.True(turn.IsInTurn);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("off", false)]
    [InlineData("on", true)]
    [InlineData(" ON ", true)]
    [InlineData("yes", false)]
    public void ItIsOffUnlessChosen(string? stored, bool on) => Assert.Equal(on, BargeInChoice.FromStored(stored));
}
