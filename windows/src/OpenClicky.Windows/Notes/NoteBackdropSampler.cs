// Reads the light just around a note without a background, so that its automatic text colour suits what is behind it.
// Only a thin band of screen pixels outside the note's edges is copied (never the note's own text), averaged by
// NoteBackdrop in Core and dropped at once: nothing is kept, logged or sent. Nothing is read while the person has
// asked Pley not to look at the screen.

using System.Windows;
using DrawingRectangle = System.Drawing.Rectangle;

namespace OpenClicky.Windows.Notes;

internal static class NoteBackdropSampler
{
    private const int Gap = 3;
    private const int Band = 6;

    /// <summary>The average luminance around <paramref name="window"/> (0 dark, 1 light), or null when nothing could be read.</summary>
    public static double? Luminance(Window window)
    {
        if (!window.IsVisible || window.ActualWidth <= 0 || PresentationSource.FromVisual(window) is null) return null;
        try
        {
            var topLeft = window.PointToScreen(new Point(0, 0));
            var bottomRight = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
            var left = (int)Math.Round(topLeft.X);
            var top = (int)Math.Round(topLeft.Y);
            var width = (int)Math.Round(bottomRight.X - topLeft.X);
            var height = (int)Math.Round(bottomRight.Y - topLeft.Y);
            const int outside = Gap + Band;
            DrawingRectangle[] strips =
            [
                new(left - outside, top - outside, width + 2 * outside, Band),
                new(left - outside, top + height + Gap, width + 2 * outside, Band),
                new(left - outside, top, Band, height),
                new(left + width + Gap, top, Band, height),
            ];
            var screen = System.Windows.Forms.SystemInformation.VirtualScreen;
            double sum = 0;
            var count = 0;
            foreach (var strip in strips)
            {
                var clipped = DrawingRectangle.Intersect(strip, screen);
                if (clipped.Width <= 0 || clipped.Height <= 0) continue;
                var (stripSum, stripCount) = Read(clipped);
                sum += stripSum;
                count += stripCount;
            }
            return count == 0 ? null : sum / count;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or OutOfMemoryException)
        {
            // A locked session or a secure desktop refuses screen copies: keep the current colour.
            return null;
        }
    }

    private static (double Sum, int Count) Read(DrawingRectangle area)
    {
        using var bitmap = new System.Drawing.Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(area.Location, System.Drawing.Point.Empty, area.Size, System.Drawing.CopyPixelOperation.SourceCopy);
        var data = bitmap.LockBits(new DrawingRectangle(0, 0, area.Width, area.Height),
            System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[Math.Abs(data.Stride) * area.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            var result = OpenClicky.Core.Notes.NoteBackdrop.Accumulate(bytes, step: 2);
            Array.Clear(bytes);
            return result;
        }
        finally { bitmap.UnlockBits(data); }
    }
}
