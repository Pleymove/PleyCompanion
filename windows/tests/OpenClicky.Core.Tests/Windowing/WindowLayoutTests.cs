using OpenClicky.Core.Platform;
using OpenClicky.Core.Windowing;

namespace OpenClicky.Core.Tests.Windowing;

public sealed class WindowLayoutTests
{
    // An odd-sized second screen to the left of the primary one: negative origin, odd width and height.
    private static readonly PixelRect SecondScreen = new(-1921, -7, 1921, 1033);
    private static readonly PixelRect Primary = new(0, 0, 2560, 1392);
    private static readonly PixelRect Window = new(100, 100, 800, 600);

    private static PixelRect Target(WindowPlacement placement, PixelRect area) =>
        WindowLayout.Target(placement, area, Window) ?? throw new InvalidOperationException("no target");

    [Theory]
    [MemberData(nameof(Areas))]
    public void HalvesShareTheirEdgeWithoutGapOrOverlap(PixelRect area)
    {
        var left = Target(WindowPlacement.LeftHalf, area);
        var right = Target(WindowPlacement.RightHalf, area);
        Assert.Equal(area.Left, left.Left);
        Assert.Equal(left.Right, right.Left);
        Assert.Equal(area.Right, right.Right);
        Assert.Equal(area.Width, left.Width + right.Width);
        Assert.True(Math.Abs(left.Width - right.Width) <= 1);
        Assert.Equal(area.Top, left.Top);
        Assert.Equal(area.Height, left.Height);

        var top = Target(WindowPlacement.TopHalf, area);
        var bottom = Target(WindowPlacement.BottomHalf, area);
        Assert.Equal(area.Top, top.Top);
        Assert.Equal(top.Bottom, bottom.Top);
        Assert.Equal(area.Bottom, bottom.Bottom);
        Assert.Equal(area.Width, top.Width);
    }

    [Theory]
    [MemberData(nameof(Areas))]
    public void QuartersTileTheWorkArea(PixelRect area)
    {
        var topLeft = Target(WindowPlacement.TopLeft, area);
        var topRight = Target(WindowPlacement.TopRight, area);
        var bottomLeft = Target(WindowPlacement.BottomLeft, area);
        var bottomRight = Target(WindowPlacement.BottomRight, area);
        Assert.Equal((area.Left, area.Top), (topLeft.Left, topLeft.Top));
        Assert.Equal(topLeft.Right, topRight.Left);
        Assert.Equal(topLeft.Bottom, bottomLeft.Top);
        Assert.Equal((topRight.Left, bottomLeft.Top), (bottomRight.Left, bottomRight.Top));
        Assert.Equal((area.Right, area.Bottom), (bottomRight.Right, bottomRight.Bottom));
        long covered = (long)topLeft.Width * topLeft.Height + (long)topRight.Width * topRight.Height
            + (long)bottomLeft.Width * bottomLeft.Height + (long)bottomRight.Width * bottomRight.Height;
        Assert.Equal((long)area.Width * area.Height, covered);
        Assert.False(topLeft.IntersectsWith(bottomRight));
        Assert.False(topRight.IntersectsWith(bottomLeft));
    }

    [Theory]
    [MemberData(nameof(Areas))]
    public void ThirdsTileTheWidth(PixelRect area)
    {
        var first = Target(WindowPlacement.LeftThird, area);
        var middle = Target(WindowPlacement.CenterThird, area);
        var last = Target(WindowPlacement.RightThird, area);
        Assert.Equal(area.Left, first.Left);
        Assert.Equal(first.Right, middle.Left);
        Assert.Equal(middle.Right, last.Left);
        Assert.Equal(area.Right, last.Right);
        Assert.Equal(area.Width, first.Width + middle.Width + last.Width);
        Assert.True(new[] { first.Width, middle.Width, last.Width }.Max() - new[] { first.Width, middle.Width, last.Width }.Min() <= 1);
    }

    public static TheoryData<PixelRect> Areas => new() { Primary, SecondScreen, new PixelRect(0, 0, 3, 3) };

    [Fact]
    public void CenterKeepsTheSizeAndStaysInside()
    {
        var centered = Target(WindowPlacement.Center, Primary);
        Assert.Equal((800, 600), (centered.Width, centered.Height));
        Assert.Equal(Primary.Left + (Primary.Width - 800) / 2, centered.Left);
        Assert.Equal(Primary.Top + (Primary.Height - 600) / 2, centered.Top);

        var huge = WindowLayout.Target(WindowPlacement.Center, SecondScreen, new PixelRect(0, 0, 5000, 4000))!.Value;
        Assert.Equal(SecondScreen, huge);
    }

    [Fact]
    public void AlmostMaximizeTakesNinetyPercentCentred()
    {
        var almost = Target(WindowPlacement.AlmostMaximize, Primary);
        Assert.Equal(2304, almost.Width);
        Assert.Equal(1253, almost.Height);
        Assert.Equal(128, almost.Left);
        Assert.True(almost.Top >= Primary.Top && almost.Bottom <= Primary.Bottom);
    }

    [Theory]
    [InlineData(WindowPlacement.Maximize)]
    [InlineData(WindowPlacement.Restore)]
    [InlineData(WindowPlacement.Minimize)]
    public void WindowStatesAreLeftToWindows(WindowPlacement placement) =>
        Assert.Null(WindowLayout.Target(placement, Primary, Window));

    [Fact]
    public void AnEmptyWorkAreaGivesNoTarget() =>
        Assert.Null(WindowLayout.Target(WindowPlacement.LeftHalf, new PixelRect(0, 0, 0, 0), Window));

    [Fact]
    public void MovingKeepsTheRelativePlaceAndSize()
    {
        var from = new PixelRect(0, 0, 2000, 1000);
        var to = new PixelRect(-1000, 100, 1000, 500);
        var moved = WindowLayout.MoveBetween(new PixelRect(1000, 500, 400, 200), from, to);
        Assert.Equal(new PixelRect(-500, 350, 200, 100), moved);
    }

    [Fact]
    public void MovingKeepsTheWindowWholeOnTheNewScreen()
    {
        var from = new PixelRect(0, 0, 1000, 1000);
        var to = new PixelRect(1000, 0, 800, 600);
        // Hanging past the old screen's edge: brought back inside the new one.
        var moved = WindowLayout.MoveBetween(new PixelRect(900, 950, 300, 300), from, to);
        Assert.True(moved.Left >= to.Left && moved.Right <= to.Right && moved.Top >= to.Top && moved.Bottom <= to.Bottom);

        // Larger than the new screen: shrunk to it.
        var big = WindowLayout.MoveBetween(new PixelRect(-50, -50, 2000, 2000), from, to);
        Assert.Equal(to, big);
    }

    [Theory]
    [InlineData(0, 3, 1, 1)]
    [InlineData(2, 3, 1, 0)]
    [InlineData(0, 3, -1, 2)]
    [InlineData(0, 1, 1, 0)]
    [InlineData(1, 2, 0, 0)]
    public void ScreensWrapAround(int index, int count, int direction, int expected) =>
        Assert.Equal(expected, WindowLayout.NextScreen(index, count, direction));

    [Fact]
    public void TheInvisibleBorderIsAddedBack()
    {
        var windowRect = new PixelRect(93, 100, 814, 607);
        var frame = new PixelRect(100, 100, 800, 600);
        var outer = WindowLayout.WithInvisibleBorder(new PixelRect(0, 0, 1280, 1392), windowRect, frame);
        Assert.Equal(PixelRect.FromEdges(-7, 0, 1287, 1399), outer);
    }
}
