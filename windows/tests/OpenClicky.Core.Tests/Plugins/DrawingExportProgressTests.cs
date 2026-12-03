using OpenClicky.Core.Plugins.DrawStage;

namespace OpenClicky.Core.Tests.Plugins;

public sealed class DrawingExportProgressTests
{
    [Fact]
    public void AVideoNeverReachesItsEndWhileFramesAreStillRecorded()
    {
        // 300 frames of timeline at 30 fps, a tail of 15, at most 10 s more.
        const int count = 300, tail = 15, most = 600;
        Assert.Equal(0, DrawingExportProgress.VideoFraction(0, count, null, tail, most));
        Assert.Equal(DrawingExportProgress.Recorded / 2, DrawingExportProgress.VideoFraction(150, count, null, tail, most), 6);
        // Past the timeline, not finished yet: still short of the end.
        Assert.True(DrawingExportProgress.VideoFraction(300, count, null, tail, most) < DrawingExportProgress.Recorded);
        Assert.True(DrawingExportProgress.VideoFraction(450, count, null, tail, most) < DrawingExportProgress.Recorded);
        // Finished at frame 320: the end is frame 335.
        Assert.True(DrawingExportProgress.VideoFraction(334, count, 320, tail, most) < DrawingExportProgress.Recorded);
        Assert.Equal(DrawingExportProgress.Recorded, DrawingExportProgress.VideoFraction(335, count, 320, tail, most), 6);
        // The cap: never past « most », never above the recorded part.
        Assert.Equal(DrawingExportProgress.Recorded, DrawingExportProgress.VideoFraction(600, count, null, tail, most), 6);
        Assert.Equal(DrawingExportProgress.Recorded, DrawingExportProgress.VideoFraction(900, count, null, tail, most), 6);
    }

    [Fact]
    public void ItGoesForwardAllTheWay()
    {
        const int count = 120, tail = 8, most = 420;
        var last = 0.0;
        int? finishedAt = null;
        for (var n = 1; n <= 160; n++)
        {
            if (n == 140) finishedAt = n;
            var fraction = DrawingExportProgress.VideoFraction(n, count, finishedAt, tail, most);
            Assert.InRange(fraction, 0, DrawingExportProgress.Recorded);
            // Shown only when it moves forward (the recorder keeps the last shown): it never goes back by much.
            Assert.True(fraction >= last - 0.06, $"frame {n}: {fraction} after {last}");
            last = Math.Max(last, fraction);
        }
        Assert.Equal(DrawingExportProgress.Recorded, last, 6);
    }

    [Fact]
    public void TheTimeLeftIsSaidOnceItCanBeTold()
    {
        Assert.Null(DrawingExportProgress.Remaining(TimeSpan.FromSeconds(1), 0.5));
        Assert.Null(DrawingExportProgress.Remaining(TimeSpan.FromSeconds(10), 0.01));
        Assert.Null(DrawingExportProgress.Remaining(TimeSpan.FromSeconds(10), 1));
        Assert.Equal("moins de 10 s restantes", DrawingExportProgress.Remaining(TimeSpan.FromSeconds(20), 0.9));
        Assert.Equal("environ 40 s restantes", DrawingExportProgress.Remaining(TimeSpan.FromSeconds(40), 0.5));
        Assert.Equal("environ 1 min restante", DrawingExportProgress.Remaining(TimeSpan.FromSeconds(25), 0.25));
        // Seen on Windows: 58 s left read « environ 60 s » next to « environ 1 min ».
        Assert.Equal("environ 1 min restante", DrawingExportProgress.Remaining(TimeSpan.FromSeconds(58), 0.5));
        Assert.Equal("environ 55 s restantes", DrawingExportProgress.Remaining(TimeSpan.FromSeconds(56), 0.5));
        Assert.Equal("environ 3 min restantes", DrawingExportProgress.Remaining(TimeSpan.FromSeconds(60), 0.25));
        Assert.Equal("Enregistrement de la vidéo… 50 % · environ 40 s restantes",
            DrawingExportProgress.Text("Enregistrement de la vidéo…", TimeSpan.FromSeconds(40), 0.5));
        Assert.Equal("Enregistrement de la vidéo… 3 %", DrawingExportProgress.Text("Enregistrement de la vidéo…", TimeSpan.FromSeconds(1), 0.03));
        // Never « 100 % » before the end.
        Assert.StartsWith("Finalisation… 99 %", DrawingExportProgress.Text("Finalisation…", TimeSpan.FromSeconds(10), 1));
    }

    [Fact]
    public void TheLoadOfAnExportIsSummed()
    {
        var load = new DrawingExportLoad();
        Assert.Equal("memory peak 0 MB (+0 MB), UI wait max 0 ms, p95 0 ms, 0 stalls over 100 ms in 0 probes", load.Summary());
        for (var k = 1; k <= 100; k++) load.AddLatency(k);
        load.AddLatency(250);
        load.AddLatency(double.NaN);
        load.AddMemory(200L * 1048576);
        load.AddMemory(320L * 1048576);
        load.AddMemory(260L * 1048576);
        load.AddMemory(0);
        Assert.Equal(101, load.Probes);
        Assert.Equal(250, load.LongestWait);
        Assert.Equal(96, load.Wait95);
        Assert.Equal(1, load.StallsOver(100));
        Assert.Equal((320, 120), load.Memory);
        Assert.Equal("memory peak 320 MB (+120 MB), UI wait max 250 ms, p95 96 ms, 1 stalls over 100 ms in 101 probes", load.Summary());
    }

    [Fact]
    public void TheVideoQualityIsSaidInFrench()
    {
        Assert.Equal("1080p · 30 images/s · avec la voix", DrawingVideoQuality.Summary(30, 1080, true));
        Assert.Equal("1440p · 60 images/s · sans la voix", DrawingVideoQuality.Summary(60, 1440, false));
        // Unknown values read as the defaults, as the settings do.
        Assert.Equal("1080p · 30 images/s · avec la voix", DrawingVideoQuality.Summary(24, 900, true));
    }
}
