// « Ranger les notes ouvertes » (night mission of 1 December 2026): the open notes go side by side along the right edge
// of the screen, in columns from right to left, each keeping its size, so none hides another. Pure geometry in WPF
// device-independent pixels, tested in Core.

namespace OpenClicky.Core.Notes;

public readonly record struct NoteArea(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

public static class NoteArrangement
{
    public const double Gap = 12;
    public const double Margin = 16;

    /// <summary>
    /// Where each window goes, in the order given (most recently used first, at the top right). A window taller than the
    /// screen keeps its size and starts its own column. When the columns run out of width, the next windows cascade
    /// from the top right, so they all stay reachable.
    /// </summary>
    public static IReadOnlyList<(string Id, double Left, double Top)> Arrange(IReadOnlyList<(string Id, double Width, double Height)> windows, NoteArea area)
    {
        var placed = new List<(string Id, double Left, double Top)>();
        var columnRight = area.Right - Margin;
        var columnWidth = 0.0;
        var y = area.Top + Margin;
        var cascade = 0;
        foreach (var (id, width, height) in windows)
        {
            if (y > area.Top + Margin && y + height > area.Bottom - Margin)
            {
                // A new column to the left.
                columnRight -= columnWidth + Gap;
                columnWidth = 0;
                y = area.Top + Margin;
            }
            if (columnRight - width < area.Left + Margin)
            {
                var step = 28 * (cascade++ % 8);
                placed.Add((id, Math.Max(area.Left, area.Right - Margin - width - step), area.Top + Margin + step));
                continue;
            }
            placed.Add((id, columnRight - width, y));
            columnWidth = Math.Max(columnWidth, width);
            y += height + Gap;
        }
        return placed;
    }
}
