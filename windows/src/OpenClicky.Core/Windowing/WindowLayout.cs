// Where a window goes when the launcher lays it out: halves, quarters, thirds, centred, almost maximised, and the
// move to another screen. Pure geometry in physical pixels, so it is tested without Windows; the adapter
// (OpenClicky.Windows/Platform/WindowManager.cs) turns the visible frame it gets here into SetWindowPos coordinates.

using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Windowing;

public static class WindowLayout
{
    /// <summary>Share of the work area an « almost maximised » window takes on each axis.</summary>
    public const double AlmostMaximizeShare = 0.9;

    /// <summary>
    /// The visible frame for a geometric placement inside <paramref name="workArea"/>, or null for Maximize, Restore and
    /// Minimize (left to Windows). Neighbouring slots share their edge exactly: no gap, no overlap, whatever the parity.
    /// </summary>
    public static PixelRect? Target(WindowPlacement placement, PixelRect workArea, PixelRect current)
    {
        if (workArea.IsEmpty) return null;
        var midX = Split(workArea.Left, workArea.Width, 1, 2);
        var midY = Split(workArea.Top, workArea.Height, 1, 2);
        int third1 = Split(workArea.Left, workArea.Width, 1, 3), third2 = Split(workArea.Left, workArea.Width, 2, 3);
        int left = workArea.Left, top = workArea.Top, right = workArea.Right, bottom = workArea.Bottom;
        return placement switch
        {
            WindowPlacement.LeftHalf => PixelRect.FromEdges(left, top, midX, bottom),
            WindowPlacement.RightHalf => PixelRect.FromEdges(midX, top, right, bottom),
            WindowPlacement.TopHalf => PixelRect.FromEdges(left, top, right, midY),
            WindowPlacement.BottomHalf => PixelRect.FromEdges(left, midY, right, bottom),
            WindowPlacement.TopLeft => PixelRect.FromEdges(left, top, midX, midY),
            WindowPlacement.TopRight => PixelRect.FromEdges(midX, top, right, midY),
            WindowPlacement.BottomLeft => PixelRect.FromEdges(left, midY, midX, bottom),
            WindowPlacement.BottomRight => PixelRect.FromEdges(midX, midY, right, bottom),
            WindowPlacement.LeftThird => PixelRect.FromEdges(left, top, third1, bottom),
            WindowPlacement.CenterThird => PixelRect.FromEdges(third1, top, third2, bottom),
            WindowPlacement.RightThird => PixelRect.FromEdges(third2, top, right, bottom),
            WindowPlacement.Center => Centered(workArea, current.Width, current.Height),
            WindowPlacement.AlmostMaximize => Centered(workArea,
                (int)Math.Round(workArea.Width * AlmostMaximizeShare), (int)Math.Round(workArea.Height * AlmostMaximizeShare)),
            _ => null,
        };
    }

    /// <summary>
    /// The same window on another screen: its place and size relative to the old work area, applied to the new one,
    /// then kept whole inside it.
    /// </summary>
    public static PixelRect MoveBetween(PixelRect current, PixelRect fromWorkArea, PixelRect toWorkArea)
    {
        if (fromWorkArea.IsEmpty || toWorkArea.IsEmpty) return current;
        double scaleX = (double)toWorkArea.Width / fromWorkArea.Width, scaleY = (double)toWorkArea.Height / fromWorkArea.Height;
        var width = Math.Clamp((int)Math.Round(current.Width * scaleX), 1, toWorkArea.Width);
        var height = Math.Clamp((int)Math.Round(current.Height * scaleY), 1, toWorkArea.Height);
        var left = toWorkArea.Left + (int)Math.Round((current.Left - fromWorkArea.Left) * scaleX);
        var top = toWorkArea.Top + (int)Math.Round((current.Top - fromWorkArea.Top) * scaleY);
        left = Math.Clamp(left, toWorkArea.Left, toWorkArea.Right - width);
        top = Math.Clamp(top, toWorkArea.Top, toWorkArea.Bottom - height);
        return new PixelRect(left, top, width, height);
    }

    /// <summary>
    /// The screen <paramref name="direction"/> steps away from <paramref name="index"/> among <paramref name="count"/>
    /// screens, wrapping around (the next screen after the last is the first).
    /// </summary>
    public static int NextScreen(int index, int count, int direction)
    {
        if (count <= 0) return 0;
        var step = Math.Sign(direction) == 0 ? 1 : Math.Sign(direction);
        return ((index + step) % count + count) % count;
    }

    /// <summary>
    /// The window rectangle to give SetWindowPos so that its visible frame lands on <paramref name="visibleTarget"/>:
    /// Windows 10 and 11 windows have an invisible resize border around the frame DWM draws.
    /// </summary>
    public static PixelRect WithInvisibleBorder(PixelRect visibleTarget, PixelRect windowRect, PixelRect visibleFrame)
    {
        int leftBorder = Math.Max(0, visibleFrame.Left - windowRect.Left);
        int topBorder = Math.Max(0, visibleFrame.Top - windowRect.Top);
        int rightBorder = Math.Max(0, windowRect.Right - visibleFrame.Right);
        int bottomBorder = Math.Max(0, windowRect.Bottom - visibleFrame.Bottom);
        return PixelRect.FromEdges(visibleTarget.Left - leftBorder, visibleTarget.Top - topBorder,
            visibleTarget.Right + rightBorder, visibleTarget.Bottom + bottomBorder);
    }

    private static int Split(int start, int length, int part, int parts) =>
        start + (int)Math.Round((double)length * part / parts, MidpointRounding.AwayFromZero);

    private static PixelRect Centered(PixelRect workArea, int width, int height)
    {
        width = Math.Clamp(width, 1, workArea.Width);
        height = Math.Clamp(height, 1, workArea.Height);
        return new PixelRect(workArea.Left + (workArea.Width - width) / 2, workArea.Top + (workArea.Height - height) / 2, width, height);
    }
}
