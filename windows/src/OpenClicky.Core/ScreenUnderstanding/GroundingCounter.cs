// How many times Claude was asked to find an element today (0.13.2, lot L8): the only paid step of the pointing chain.
// Written to the local log only; nothing is sent anywhere.

namespace OpenClicky.Core.ScreenUnderstanding;

public sealed class GroundingCounter(Func<DateTimeOffset>? now = null)
{
    public static GroundingCounter Shared { get; } = new();

    private readonly Func<DateTimeOffset> now = now ?? (() => DateTimeOffset.Now);
    private readonly object gate = new();
    private DateOnly day;
    private int count;

    /// <summary>Counts one call and returns today's total (local day; the count starts again at midnight).</summary>
    public int Record()
    {
        lock (gate)
        {
            var today = DateOnly.FromDateTime(now().LocalDateTime);
            if (today != day)
            {
                day = today;
                count = 0;
            }
            return ++count;
        }
    }

    /// <summary>The log line for a call just counted.</summary>
    public static string LogLine(int callsToday) => $"grounding: {callsToday} call{(callsToday == 1 ? "" : "s")} today";
}
