// Screen region selection (0.14), the geometry: the rectangle dragged over the frozen screenshot, kept inside it, never
// thinner than a few pixels, nudged with the arrow keys, and mapped back to the screen for the questions asked about it.
// Pure, so the window (OpenClicky.Windows/ScreenRegion/RegionSelectionWindow) only reports where the mouse went.

using OpenClicky.Core.Platform;

namespace OpenClicky.Core.ScreenRegion;

public static class RegionSelection
{
    /// <summary>A drag smaller than this (each way, in the screenshot's pixels) is a click, not a selection.</summary>
    public const int SmallestSide = 8;

    /// <summary>The rectangle between where the drag started and where it is now, either way round, clipped to the image.
    /// Null when it is too small to be a selection (a click).</summary>
    public static PixelRect? FromDrag(double startX, double startY, double endX, double endY, int imageWidth, int imageHeight)
    {
        var left = Clamp(Math.Min(startX, endX), 0, imageWidth);
        var right = Clamp(Math.Max(startX, endX), 0, imageWidth);
        var top = Clamp(Math.Min(startY, endY), 0, imageHeight);
        var bottom = Clamp(Math.Max(startY, endY), 0, imageHeight);
        var rect = PixelRect.FromEdges((int)Math.Floor(left), (int)Math.Floor(top), (int)Math.Ceiling(right), (int)Math.Ceiling(bottom));
        return rect.Width < SmallestSide || rect.Height < SmallestSide ? null : rect;
    }

    /// <summary>The selection moved (or, with <paramref name="resize"/>, grown) by the arrow keys, kept inside the image.</summary>
    /// <param name="dx">-1, 0 or 1 (left, right); <paramref name="step"/> pixels each.</param>
    public static PixelRect Nudge(PixelRect rect, int dx, int dy, bool resize, int imageWidth, int imageHeight, int step = 1)
    {
        if (resize)
        {
            var width = Math.Clamp(rect.Width + dx * step, SmallestSide, Math.Max(SmallestSide, imageWidth - rect.Left));
            var height = Math.Clamp(rect.Height + dy * step, SmallestSide, Math.Max(SmallestSide, imageHeight - rect.Top));
            return rect with { Width = width, Height = height };
        }
        var left = Math.Clamp(rect.Left + dx * step, 0, Math.Max(0, imageWidth - rect.Width));
        var top = Math.Clamp(rect.Top + dy * step, 0, Math.Max(0, imageHeight - rect.Height));
        return rect with { Left = left, Top = top };
    }

    /// <summary>The whole screenshot: Ctrl + A, or Enter before any drag.</summary>
    public static PixelRect Whole(int imageWidth, int imageHeight) => new(0, 0, Math.Max(1, imageWidth), Math.Max(1, imageHeight));

    /// <summary>A rectangle in the screenshot's pixels → global physical pixels on the screen it was taken of.</summary>
    public static PixelRect OnScreen(CompanionScreenCapture capture, PixelRect inImage)
    {
        var topLeft = capture.GlobalPoint(inImage.Left, inImage.Top);
        var bottomRight = capture.GlobalPoint(inImage.Right, inImage.Bottom);
        return PixelRect.FromEdges(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
    }

    /// <summary>« 640 × 360 », shown beside the selection while it is dragged.</summary>
    public static string SizeLabel(PixelRect rect) => $"{rect.Width} × {rect.Height}";

    /// <summary>Where the action menu goes (in the window's own units): right of the selection when it fits, else left of it,
    /// else inside its top-right corner; always fully on the screen.</summary>
    public static (double Left, double Top) MenuPlacement(double selectionLeft, double selectionTop, double selectionRight, double selectionBottom,
        double menuWidth, double menuHeight, double screenWidth, double screenHeight, double gap = 12)
    {
        double left;
        if (selectionRight + gap + menuWidth <= screenWidth) left = selectionRight + gap;
        else if (selectionLeft - gap - menuWidth >= 0) left = selectionLeft - gap - menuWidth;
        else left = selectionRight - gap - menuWidth;
        var top = selectionTop;
        left = Clamp(left, gap, Math.Max(gap, screenWidth - menuWidth - gap));
        top = Clamp(top, gap, Math.Max(gap, screenHeight - menuHeight - gap));
        return (left, top);
    }

    private static double Clamp(double value, double low, double high) => Math.Min(Math.Max(value, low), high);
}
