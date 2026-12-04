// Where the floating tasks widget goes, in physical pixels: on the chosen screen (the primary one when it is gone), in
// one of the four corners of that screen's work area (so never over the taskbar or a docked bar), or where the person
// dropped it, kept as a fraction of the work area so a resolution or scale change keeps it in the same place. Sizes are
// DIPs, multiplied by that screen's own scale, so a widget looks the same on a 100 % and a 200 % screen. Pure: the
// window (OpenClicky.Windows/TaskWidget) gives the screens and applies the rectangle.

using OpenClicky.Core.Platform;

namespace OpenClicky.Core.TaskWidget;

/// <summary>Where the widget should be.</summary>
public sealed record TaskWidgetPlacement(ScreenInfo Screen, PixelRect Rect);

/// <summary>Where a dragged widget landed: its screen, and the corner it snapped to or its free fractions.</summary>
public sealed record TaskWidgetDrop(string ScreenDeviceName, TaskWidgetAnchor Anchor, double FreeX, double FreeY);

public static class TaskWidgetLayout
{
    /// <summary>The gap between a corner widget and the work area's edges, in DIPs.</summary>
    public const double CornerMargin = 16;

    /// <summary>A widget dropped this close (DIPs) to a corner's place snaps to that corner.</summary>
    public const double SnapDistance = 28;

    /// <summary>The screen the widget belongs on: the stored one when still connected, else the primary, else the first.</summary>
    public static ScreenInfo? ScreenFor(IReadOnlyList<ScreenInfo> screens, string? deviceName)
    {
        if (screens.Count == 0) return null;
        if (deviceName is { Length: > 0 }
            && screens.FirstOrDefault(screen => string.Equals(screen.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase)) is { } stored)
        {
            return stored;
        }
        return screens.FirstOrDefault(screen => screen.IsPrimary) ?? screens[0];
    }

    /// <summary>The widget's rectangle for a size in DIPs. Always inside the work area (shrunk when the screen is smaller).</summary>
    public static TaskWidgetPlacement? Place(IReadOnlyList<ScreenInfo> screens, string? deviceName, TaskWidgetAnchor anchor,
                                             double freeX, double freeY, double widthInDips, double heightInDips)
    {
        if (ScreenFor(screens, deviceName) is not { } screen) return null;
        var work = screen.WorkArea.IsEmpty ? screen.Bounds : screen.WorkArea;
        var scale = screen.Scale > 0 ? screen.Scale : 1;
        var margin = (int)Math.Round(CornerMargin * scale);
        var width = Math.Min((int)Math.Round(Math.Max(1, widthInDips) * scale), Math.Max(1, work.Width - 2 * margin));
        var height = Math.Min((int)Math.Round(Math.Max(1, heightInDips) * scale), Math.Max(1, work.Height - 2 * margin));
        int left, top;
        switch (anchor)
        {
            case TaskWidgetAnchor.TopLeft:
                (left, top) = (work.Left + margin, work.Top + margin);
                break;
            case TaskWidgetAnchor.BottomRight:
                (left, top) = (work.Right - margin - width, work.Bottom - margin - height);
                break;
            case TaskWidgetAnchor.BottomLeft:
                (left, top) = (work.Left + margin, work.Bottom - margin - height);
                break;
            case TaskWidgetAnchor.Free:
                left = work.Left + (int)Math.Round(Fraction(freeX) * Math.Max(0, work.Width - width));
                top = work.Top + (int)Math.Round(Fraction(freeY) * Math.Max(0, work.Height - height));
                break;
            default:
                (left, top) = (work.Right - margin - width, work.Top + margin);
                break;
        }
        left = Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - width));
        top = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - height));
        return new TaskWidgetPlacement(screen, new PixelRect(left, top, width, height));
    }

    /// <summary>
    /// The widget was dragged to <paramref name="rect"/>: the screen under its centre becomes its screen, and it snaps to a
    /// corner when its edges are within <see cref="SnapDistance"/> of that corner's place; otherwise it stays free there.
    /// </summary>
    public static TaskWidgetDrop? Drop(IReadOnlyList<ScreenInfo> screens, PixelRect rect)
    {
        if (screens.Count == 0) return null;
        var center = rect.Center;
        var screen = screens.FirstOrDefault(candidate => candidate.Bounds.Contains(center))
            ?? screens.OrderBy(candidate => Distance(candidate.Bounds, center)).First();
        var work = screen.WorkArea.IsEmpty ? screen.Bounds : screen.WorkArea;
        var scale = screen.Scale > 0 ? screen.Scale : 1;
        var margin = CornerMargin * scale;
        var snap = SnapDistance * scale;
        var nearLeft = Math.Abs(rect.Left - (work.Left + margin)) <= snap;
        var nearRight = Math.Abs(rect.Right - (work.Right - margin)) <= snap;
        var nearTop = Math.Abs(rect.Top - (work.Top + margin)) <= snap;
        var nearBottom = Math.Abs(rect.Bottom - (work.Bottom - margin)) <= snap;
        var anchor = (nearTop, nearBottom, nearLeft, nearRight) switch
        {
            (true, _, _, true) => TaskWidgetAnchor.TopRight,
            (true, _, true, _) => TaskWidgetAnchor.TopLeft,
            (_, true, _, true) => TaskWidgetAnchor.BottomRight,
            (_, true, true, _) => TaskWidgetAnchor.BottomLeft,
            _ => TaskWidgetAnchor.Free,
        };
        var roomX = Math.Max(0, work.Width - rect.Width);
        var roomY = Math.Max(0, work.Height - rect.Height);
        var freeX = roomX == 0 ? 0 : Fraction((rect.Left - work.Left) / (double)roomX);
        var freeY = roomY == 0 ? 0 : Fraction((rect.Top - work.Top) / (double)roomY);
        return new TaskWidgetDrop(screen.DeviceName, anchor, freeX, freeY);
    }

    /// <summary>Which way the list grows from the pill: down from a top corner, up from a bottom one (a free widget in the
    /// lower half of its screen grows up too), so the pill never jumps under the pointer.</summary>
    public static bool GrowsUpward(TaskWidgetAnchor anchor, double freeY) => anchor switch
    {
        TaskWidgetAnchor.BottomLeft or TaskWidgetAnchor.BottomRight => true,
        TaskWidgetAnchor.Free => freeY > 0.5,
        _ => false,
    };

    /// <summary>Whether the content lines up on the right (right corners, or a free widget in the right half).</summary>
    public static bool AlignsRight(TaskWidgetAnchor anchor, double freeX) => anchor switch
    {
        TaskWidgetAnchor.TopRight or TaskWidgetAnchor.BottomRight => true,
        TaskWidgetAnchor.Free => freeX > 0.5,
        _ => false,
    };

    /// <summary>
    /// The rectangle the expanded list takes when it opens from a pill at <paramref name="pill"/>: the same corner of the
    /// pill stays put (top-right pill → the list hangs down and to the left), then the result is kept inside the work area.
    /// </summary>
    public static PixelRect ExpandFrom(PixelRect pill, PixelRect work, int width, int height, bool growsUpward, bool alignsRight)
    {
        var left = alignsRight ? pill.Right - width : pill.Left;
        var top = growsUpward ? pill.Bottom - height : pill.Top;
        width = Math.Min(width, Math.Max(1, work.Width));
        height = Math.Min(height, Math.Max(1, work.Height));
        left = Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - width));
        top = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - height));
        return new PixelRect(left, top, width, height);
    }

    private static double Fraction(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;

    private static double Distance(PixelRect rect, PixelPoint point)
    {
        var dx = Math.Max(Math.Max(rect.Left - point.X, 0), point.X - rect.Right);
        var dy = Math.Max(Math.Max(rect.Top - point.Y, 0), point.Y - rect.Bottom);
        return Math.Sqrt((double)dx * dx + (double)dy * dy);
    }
}
