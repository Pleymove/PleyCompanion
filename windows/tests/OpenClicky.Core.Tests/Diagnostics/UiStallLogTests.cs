using OpenClicky.Core.Diagnostics;

namespace OpenClicky.Core.Tests.Diagnostics;

public class UiStallLogTests
{
    [Fact]
    public void AQuickHeartbeatWritesNothing()
    {
        var log = new UiStallLog();
        Assert.Null(log.Answered(TimeSpan.FromMilliseconds(120), "DictationWindow.Render", 3, null));
        Assert.Equal(0, log.StallCount);
        Assert.Equal(TimeSpan.FromMilliseconds(120), log.WorstLatency);
    }

    [Fact]
    public void AStallSaysHowLongAndWhatTheThreadWasDoing()
    {
        var log = new UiStallLog();
        var line = log.Answered(TimeSpan.FromMilliseconds(2300), "input MouseLeftButtonUp on NavigationViewItem", 12, ("X.Y", 4));
        Assert.Equal("ui: the window did not answer for 2.30 s (busy in input MouseLeftButtonUp on NavigationViewItem); 12 posts meanwhile", line);
        Assert.Equal(1, log.StallCount);
    }

    [Fact]
    public void AFloodNamesTheMethodPostedTheMost()
    {
        var log = new UiStallLog();
        var line = log.Answered(TimeSpan.FromSeconds(4), null, 15_000, ("DownloadableVoiceModel.ApplyPendingState", 14_900));
        Assert.Equal("ui: the window did not answer for 4.00 s; 15000 posts meanwhile, 14900 of them DownloadableVoiceModel.ApplyPendingState", line);
    }

    [Fact]
    public void AHangIsReportedAtFiveTenTwentySeconds()
    {
        var log = new UiStallLog();
        Assert.Null(log.StillWaiting(TimeSpan.FromSeconds(4.9), "A.B"));
        Assert.Equal("ui: the window has not answered for 5.00 s (busy in A.B)", log.StillWaiting(TimeSpan.FromSeconds(5), "A.B"));
        Assert.Null(log.StillWaiting(TimeSpan.FromSeconds(9), "A.B"));
        Assert.NotNull(log.StillWaiting(TimeSpan.FromSeconds(10), "A.B"));
        Assert.Null(log.StillWaiting(TimeSpan.FromSeconds(19), "A.B"));
        Assert.NotNull(log.StillWaiting(TimeSpan.FromSeconds(20), "A.B"));
        // Once it answers, the next hang starts again at 5 s.
        log.Answered(TimeSpan.FromSeconds(21), "A.B", 0, null);
        Assert.NotNull(log.StillWaiting(TimeSpan.FromSeconds(5), null));
        Assert.Equal("ui: 1 stall(s), longest 21.00 s, slowest heartbeat 21.00 s", log.Summary());
    }
}
