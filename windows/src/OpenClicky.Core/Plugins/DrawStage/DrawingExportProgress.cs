// How far a drawing's export has gone, said beside the drawing while it is saved: a fraction that only moves forward
// and reaches its end only once the file is written, and the time left once it can be told. A video is recorded frame by
// frame until the page says the drawing is finished, then a short tail: its length is known only at the end, so the
// fraction is worked out from what is known so far and never shows 100 % while frames are still being recorded.

namespace OpenClicky.Core.Plugins.DrawStage;

public static class DrawingExportProgress
{
    /// <summary>Where recording the frames ends: the rest, up to 1, is the file being finished.</summary>
    public const double Recorded = 0.97;

    /// <summary>The fraction for <paramref name="framesDone"/> frames recorded, of a timeline of <paramref name="count"/>
    /// frames: the page said the drawing was finished at frame <paramref name="finishedAt"/> (null while it hasn't), after
    /// which <paramref name="tail"/> more frames are recorded, <paramref name="most"/> at most. From 0 to
    /// <see cref="Recorded"/>.</summary>
    public static double VideoFraction(int framesDone, int count, int? finishedAt, int tail, int most)
    {
        count = Math.Max(1, count);
        tail = Math.Max(0, tail);
        most = Math.Max(count, most);
        framesDone = Math.Clamp(framesDone, 0, most);
        int total;
        if (finishedAt is { } at) total = Math.Clamp(Math.Max(count, at + tail), 1, most);
        // Past the timeline, the drawing not finished yet: at least a tail more, so the end is never reached early.
        else if (framesDone >= count) total = Math.Min(most, framesDone + Math.Max(1, tail));
        else total = count;
        total = Math.Max(total, framesDone);
        return Recorded * framesDone / total;
    }

    /// <summary>The time left, in French, once a fraction this far in can tell it (from 5 % and 2 s in); null before.</summary>
    public static string? Remaining(TimeSpan elapsed, double fraction)
    {
        if (fraction < 0.05 || fraction >= 1 || elapsed < TimeSpan.FromSeconds(2)) return null;
        var seconds = elapsed.TotalSeconds * (1 - fraction) / fraction;
        return seconds switch
        {
            < 10 => "moins de 10 s restantes",
            // Rounded to 5 s, never « 60 s » (it reads « 1 min », as the next step does).
            < 57.5 => $"environ {(int)Math.Round(seconds / 5) * 5} s restantes",
            < 90 => "environ 1 min restante",
            _ => $"environ {(int)Math.Round(seconds / 60)} min restantes",
        };
    }

    /// <summary>What is being done, how far (in whole percents, never 100 before the end) and the time left when it is
    /// known: « Enregistrement de la vidéo… 42 % · environ 40 s restantes ».</summary>
    public static string Text(string doing, TimeSpan elapsed, double fraction)
    {
        var percent = $"{doing} {(int)Math.Floor(Math.Clamp(fraction, 0, 0.99) * 100)}\u00A0%";
        return Remaining(elapsed, fraction) is { } left ? $"{percent} · {left}" : percent;
    }
}

/// <summary>How an export weighed on the app, measured while it ran (the drawings smoke on Windows): the memory it took
/// and how long the UI thread kept an input waiting.</summary>
public sealed class DrawingExportLoad
{
    private readonly List<double> latencies = [];
    private long firstBytes = -1, peakBytes;

    /// <summary>How long an input would have waited for the UI thread, in milliseconds (one probe).</summary>
    public void AddLatency(double milliseconds)
    {
        if (double.IsFinite(milliseconds) && milliseconds >= 0) latencies.Add(milliseconds);
    }

    /// <summary>The process's memory at one moment (private bytes).</summary>
    public void AddMemory(long bytes)
    {
        if (bytes <= 0) return;
        if (firstBytes < 0) firstBytes = bytes;
        peakBytes = Math.Max(peakBytes, bytes);
    }

    public int Probes => latencies.Count;

    /// <summary>The longest wait, in milliseconds.</summary>
    public double LongestWait => latencies.Count == 0 ? 0 : latencies.Max();

    /// <summary>The wait 95 probes in 100 stayed under, in milliseconds.</summary>
    public double Wait95
    {
        get
        {
            if (latencies.Count == 0) return 0;
            var sorted = latencies.Order().ToList();
            return sorted[Math.Clamp((int)Math.Ceiling(sorted.Count * 0.95) - 1, 0, sorted.Count - 1)];
        }
    }

    /// <summary>Probes that waited longer than <paramref name="milliseconds"/> (a stall an input would notice: 100 ms).</summary>
    public int StallsOver(double milliseconds) => latencies.Count(each => each > milliseconds);

    /// <summary>The highest memory seen, and how much above the first sample it was, in MB.</summary>
    public (double PeakMegabytes, double RiseMegabytes) Memory =>
        firstBytes < 0 ? (0, 0) : (peakBytes / 1048576.0, (peakBytes - firstBytes) / 1048576.0);

    /// <summary>One line for the log.</summary>
    public string Summary()
    {
        var (peak, rise) = Memory;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"memory peak {peak:0} MB (+{rise:0} MB), UI wait max {LongestWait:0} ms, p95 {Wait95:0} ms, {StallsOver(100)} stalls over 100 ms in {Probes} probes");
    }
}
