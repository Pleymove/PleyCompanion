using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Tests.Launcher;

public class ShortcutRetryScheduleTests
{
    [Fact]
    public void TriesQuicklyThenOnceAMinute()
    {
        var schedule = new ShortcutRetrySchedule();
        var waits = Enumerable.Range(0, 12).Select(_ => schedule.NextDelay().TotalSeconds).ToList();
        Assert.Equal([0.5, 1, 2, 3, 5, 8, 13, 20, 30, 60, 60, 60], waits);
        // The quick tries cover the half minute before the person is told.
        Assert.True(waits.Take(8).Sum() < ShortcutRetrySchedule.NotifyAfter.TotalSeconds + 30);
        schedule.Reset();
        Assert.Equal(0.5, schedule.NextDelay().TotalSeconds);
    }

    [Fact]
    public void AlreadyRegisteredIsWorthRetrying()
    {
        Assert.True(ShortcutRetrySchedule.IsWorthRetrying(1409));
        Assert.False(ShortcutRetrySchedule.IsWorthRetrying(0));
    }
}
