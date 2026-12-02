// Speaking over the answer, in standard hands-free mode (shell.json "handsFreeInterrupt": "on", off by default). The
// microphone, deaf while the answer plays, listens for a voice clearly louder than the answer's own sound coming back
// through it. There is no echo cancellation: the answer's level at the microphone is learned during its first second
// and from every frame that is not taken for a voice, and a voice must be EchoMargin times louder than that, for eight
// of fifteen frames of 20 ms. With a headset the bar is the room's own noise; with loudspeakers it is the answer's echo,
// so a voice must be about four times louder than the answer as the microphone hears it, and an answer that suddenly
// gets much louder than its first seconds could stop itself. That risk is why it stays off unless chosen.

using OpenClicky.Core.Configuration;

namespace OpenClicky.Core.Speech;

public static class BargeInChoice
{
    public static bool FromStored(string? stored) => string.Equals(stored?.Trim(), "on", StringComparison.OrdinalIgnoreCase);

    public static bool Current() => FromStored(OpenClickyConfiguration.Settings.HandsFreeInterrupt);
}

/// <summary>Finds a voice over the answer in 20 ms frames (16 kHz mono). Pure, unit-tested with real and synthetic audio.</summary>
public sealed class BargeInDetector(float roomFloor, float echoMargin = BargeInDetector.EchoMargin, int framesToTrigger = BargeInDetector.FramesToTrigger)
{
    public const int FrameLength = UtteranceDetector.FrameLength;
    /// <summary>The answer's first second only teaches the detector how loud its echo is.</summary>
    public const int LearningFrames = 50;
    /// <summary>The echo level is read from the last three seconds of frames not taken for a voice.</summary>
    public const int EchoWindowFrames = 150;
    /// <summary>A voice is this many times louder than the answer's echo (about 6 dB). Chosen on real voices in CI (run
    /// 46779982910, BargeInProbe): no false stop at 1.5, 2 or 2.5 on 21.6 s of Estelle at three echo levels; 2 keeps a
    /// margin for a real room and still stops on a voice four times the echo.</summary>
    public const float EchoMargin = 2f;
    /// <summary>Never quieter than this, however quiet the room and the echo (twice the hands-free floor).</summary>
    public const float MinimumLevel = 0.012f;
    /// <summary>Eight loud frames among the last fifteen: a voice has gaps between syllables, and twelve missed a quiet
    /// voice over a headset in the same measurement.</summary>
    public const int Window = 15;
    public const int FramesToTrigger = 8;
    /// <summary>What is handed on to the turn when it triggers, so the first word is whole.</summary>
    public const int PrerollFrames = 25;

    private readonly List<float> echoLevels = [];
    private readonly Queue<bool> recent = new();
    private readonly Queue<float[]> heard = new();
    private int framesSeen;

    public float RoomFloor { get; } = roomFloor;
    public float Margin { get; } = echoMargin;
    public int TriggerFrames { get; } = framesToTrigger;
    public bool HasTriggered { get; private set; }

    /// <summary>The answer's level at the microphone: the 90th percentile of the frames that were not a voice.</summary>
    public float EchoLevel
    {
        get
        {
            if (echoLevels.Count == 0) return 0;
            var sorted = echoLevels.Order().ToList();
            return sorted[Math.Min(sorted.Count - 1, sorted.Count * 9 / 10)];
        }
    }

    public float Threshold => Math.Max(MinimumLevel, Math.Max(RoomFloor * UtteranceDetector.LevelOverNoise, EchoLevel * Margin));

    /// <summary>The last frames heard, the voice included, oldest first.</summary>
    public IReadOnlyList<float[]> HeardFrames => heard.ToList();

    /// <summary>One frame; true once, on the frame where a voice over the answer is certain.</summary>
    public bool Process(float[] frame)
    {
        if (HasTriggered) return false;
        heard.Enqueue(frame);
        if (heard.Count > PrerollFrames) heard.Dequeue();
        var level = UtteranceDetector.Level(frame);
        framesSeen++;
        if (framesSeen <= LearningFrames)
        {
            NoteEcho(level);
            return false;
        }
        var loud = level > Threshold;
        if (!loud) NoteEcho(level);
        recent.Enqueue(loud);
        if (recent.Count > Window) recent.Dequeue();
        if (recent.Count(isLoud => isLoud) < TriggerFrames) return false;
        HasTriggered = true;
        return true;
    }

    private void NoteEcho(float level)
    {
        echoLevels.Add(level);
        if (echoLevels.Count > EchoWindowFrames) echoLevels.RemoveAt(0);
    }
}
