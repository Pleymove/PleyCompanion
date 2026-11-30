// What the UI thread watchdog writes to the log (0.12.9). The Windows side (UiThreadWatchdog) sends a heartbeat to the
// UI thread four times a second at input priority and notes what the thread is running; this class decides what is
// worth a line and says it plainly, with no personal data: durations, counts and the names of the methods involved.

using System.Globalization;

namespace OpenClicky.Core.Diagnostics;

public sealed class UiStallLog
{
    /// <summary>A heartbeat slower than this is a stall worth a line (people feel 0.7 s as the window not answering).</summary>
    public static readonly TimeSpan StallThreshold = TimeSpan.FromMilliseconds(700);

    /// <summary>While a stall lasts, a line at 5 s, then 10, 20, 40… so a hang that never ends still leaves a trace.</summary>
    public static readonly TimeSpan FirstOngoingReport = TimeSpan.FromSeconds(5);

    private TimeSpan nextOngoingReport = FirstOngoingReport;

    public int StallCount { get; private set; }

    public TimeSpan LongestStall { get; private set; }

    /// <summary>The slowest heartbeat seen, stall or not.</summary>
    public TimeSpan WorstLatency { get; private set; }

    /// <summary>A heartbeat still unanswered after <paramref name="waited"/>: a line when the next report is due, else null.</summary>
    public string? StillWaiting(TimeSpan waited, string? busyWith)
    {
        if (waited < nextOngoingReport) return null;
        nextOngoingReport = waited + waited;
        return $"ui: the window has not answered for {Seconds(waited)}{Doing(busyWith)}";
    }

    /// <summary>A heartbeat came back after <paramref name="latency"/>: a line when it was a stall, else null.</summary>
    /// <param name="busyWith">What the UI thread spent the longest on meanwhile (a method or an input event), if seen.</param>
    /// <param name="queued">Work posted to the UI thread during the wait.</param>
    /// <param name="mostQueued">The method posted the most meanwhile, with its count.</param>
    public string? Answered(TimeSpan latency, string? busyWith, int queued, (string Name, int Count)? mostQueued)
    {
        nextOngoingReport = FirstOngoingReport;
        if (latency > WorstLatency) WorstLatency = latency;
        if (latency < StallThreshold) return null;
        StallCount++;
        if (latency > LongestStall) LongestStall = latency;
        var flood = queued >= 200 && mostQueued is { } top
            ? $"; {queued} posts meanwhile, {top.Count} of them {top.Name}"
            : queued > 0 ? $"; {queued} posts meanwhile" : "";
        return $"ui: the window did not answer for {Seconds(latency)}{Doing(busyWith)}{flood}";
    }

    /// <summary>One line for the end of a run (the navigation stress test, the app quitting).</summary>
    public string Summary() =>
        $"ui: {StallCount} stall(s), longest {Seconds(LongestStall)}, slowest heartbeat {Seconds(WorstLatency)}";

    private static string Doing(string? busyWith) => string.IsNullOrWhiteSpace(busyWith) ? "" : $" (busy in {busyWith})";

    private static string Seconds(TimeSpan span) => span.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + " s";
}
