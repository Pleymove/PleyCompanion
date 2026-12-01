//
//  DrawingTimeline.cs
//  PleyCompanion (Windows)
//
//  When each spoken line of a finished drawing starts and ends when it is played again: for its
//  video (DrawingRecorder, frame by frame on the page's virtual clock) and for its exported
//  animation (the HTML player). A short lead first (the card and anything drawn ahead of the
//  voice appear), then each line in turn after its pause, as long as it was spoken, then a tail
//  with the finished drawing.
//

namespace OpenClicky.Core.Plugins.DrawStage;

/// <summary>Line <paramref name="Line"/> starts (or ends) at <paramref name="At"/> seconds.</summary>
public readonly record struct DrawingCue(double At, int Line, bool Starts);

/// <summary>One line's place on the timeline, in seconds from the start.</summary>
public readonly record struct DrawingLineTime(double Start, double End);

public sealed class DrawingTimeline
{
    /// <summary>Before the first line, the card and anything drawn ahead of the voice appear.</summary>
    public const double Lead = 0.6;

    /// <summary>After the last line, the finished drawing stays on for a moment.</summary>
    public const double Tail = 1.5;

    /// <summary>The first line's pause is cut to this (the question's own silence isn't replayed).</summary>
    public const double LongestFirstPause = 1;

    /// <summary>A line shorter than this (or without a length) is given this long.</summary>
    public const double ShortestLine = 0.4;

    /// <summary>The longest a replay may last (a video is cut there).</summary>
    public const double Longest = 240;

    public IReadOnlyList<DrawingLineTime> Lines { get; }

    /// <summary>Every line's start and end, in order of time (a line ends before the next starts).</summary>
    public IReadOnlyList<DrawingCue> Cues { get; }

    /// <summary>When the replay ends: the last line's end and the tail.</summary>
    public double End { get; }

    private DrawingTimeline(IReadOnlyList<DrawingLineTime> lines, IReadOnlyList<DrawingCue> cues, double end)
    {
        Lines = lines;
        Cues = cues;
        End = end;
    }

    public static DrawingTimeline Of(IReadOnlyList<DrawnLine> lines)
    {
        var times = new List<DrawingLineTime>(lines.Count);
        var cues = new List<DrawingCue>(lines.Count * 2);
        var at = Lead;
        for (var k = 0; k < lines.Count; k++)
        {
            var pause = Sane(lines[k].PauseBefore, 0);
            at += k == 0 ? Math.Min(pause, LongestFirstPause) : pause;
            var start = at;
            at += Math.Max(ShortestLine, Sane(lines[k].Seconds, ShortestLine));
            times.Add(new DrawingLineTime(start, at));
            cues.Add(new DrawingCue(start, k, true));
            cues.Add(new DrawingCue(at, k, false));
        }
        return new DrawingTimeline(times, cues, Math.Min(Longest, at + Tail));
    }

    /// <summary>How many frames a replay at <paramref name="framesPerSecond"/> has (frame n is at n / fps, the last at or
    /// just past <see cref="End"/>).</summary>
    public int FrameCount(int framesPerSecond) => Math.Max(1, (int)Math.Ceiling(End * framesPerSecond - 1e-6) + 1);

    private static double Sane(double seconds, double fallback) => double.IsFinite(seconds) && seconds >= 0 ? Math.Min(seconds, 60) : fallback;
}
