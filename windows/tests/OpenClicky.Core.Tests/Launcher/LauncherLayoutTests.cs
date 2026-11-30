using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Tests.Launcher;

public class LauncherLayoutTests
{
    [Theory]
    [InlineData(1, 680, 496)]
    [InlineData(1.25, 850, 620)]
    [InlineData(1.5, 1020, 744)]
    [InlineData(2, 1360, 992)]
    public void CentersAtEachDpiWithoutChangingPhysicalOrigin(double scale, int width, int height)
    {
        var work = new PixelRect(-2560, -300, 2560, 1400);
        var placed = LauncherLayout.Place(work, scale);
        Assert.Equal(width, placed.Width);
        Assert.Equal(height, placed.Height);
        Assert.Equal(work.Left + (work.Width - width) / 2, placed.Left);
        Assert.Equal(work.Top + (work.Height - height) / 2, placed.Top);
    }

    [Theory]
    [InlineData(800, 560, 2)]
    [InlineData(600, 400, 1.5)]
    [InlineData(640, 480, 1)]
    public void StaysInsideSmallWorkArea(int width, int height, double scale)
    {
        var work = new PixelRect(1920, 240, width, height);
        var placed = LauncherLayout.Place(work, scale);
        Assert.InRange(placed.Left, work.Left, work.Left + width - placed.Width);
        Assert.InRange(placed.Top, work.Top, work.Top + height - placed.Height);
        Assert.InRange(placed.Width, 1, width);
        Assert.InRange(placed.Height, 1, height);
    }
}
