using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Launcher;

public static class LauncherLayout
{
    public const double Width = 680;
    public const double Height = 496;

    // Work area and origin remain physical pixels, including on screens left of the primary.
    public static PixelRect Place(PixelRect work, double scale)
    {
        int width = Math.Min(work.Width, (int)Math.Round(Width * scale));
        int height = Math.Min(work.Height, (int)Math.Round(Height * scale));
        return new(work.Left + (work.Width - width) / 2, work.Top + (work.Height - height) / 2, width, height);
    }
}
