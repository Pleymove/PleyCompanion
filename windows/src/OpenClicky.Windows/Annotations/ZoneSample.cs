// Annotation contextuelle, option B du suivi de secours (docs/etudes/suivi-de-secours.md), désactivée par défaut.
//
// La relecture ponctuelle de la petite zone d'une ancre aveugle : une copie GDI de la zone (au plus 128 pixels de côté),
// réduite aussitôt en empreinte (ContentFingerprint, dans Core) ; les pixels sont libérés avant de rendre la main. Elle
// n'a lieu qu'à l'attache et une fois après une série d'entrées dans la fenêtre (BlindContentCheck), jamais en continu.
//
// Confidentialité : l'appelant ne relit qu'une fenêtre que la capture accepterait (Core saute les fenêtres d'applications
// exclues et de navigation privée, s'arrête en pause et quand une telle fenêtre est au premier plan), et la zone n'est
// relue que si aucune autre fenêtre ne la touche : ni une autre application, ni une fenêtre de PleyCompanion qui ne serait
// pas déjà exclue des captures (la scène de dessin et le curseur le sont). Rien n'est écrit ni envoyé.

using System.Runtime.InteropServices;
using OpenClicky.Core.Annotations;
using OpenClicky.Core.Pointing;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Annotations;

internal static class ZoneSample
{
    /// <summary>La zone relue déborde de l'ancre de ce nombre de pixels, et mesure au moins <see cref="SmallestSide"/> :
    /// un peu de contexte autour d'un petit tracé rend un défilement visible.</summary>
    private const int Border = 24, SmallestSide = 64, LargestSide = 128;

    /// <summary>La zone à relire autour de <paramref name="anchor"/> (pixels écran), dans la fenêtre <paramref name="root"/>.</summary>
    public static ScreenRect? Around(ScreenRect anchor, IntPtr root)
    {
        if (!GetWindowRect(root, out var window)) return null;
        var width = Math.Max(anchor.Width + 2 * Border, SmallestSide);
        var height = Math.Max(anchor.Height + 2 * Border, SmallestSide);
        var left = Math.Max(anchor.X + anchor.Width / 2 - width / 2, window.Left);
        var top = Math.Max(anchor.Y + anchor.Height / 2 - height / 2, window.Top);
        var right = Math.Min(anchor.X + anchor.Width / 2 + width / 2, window.Right);
        var bottom = Math.Min(anchor.Y + anchor.Height / 2 + height / 2, window.Bottom);
        return right - left < 8 || bottom - top < 8 ? null : new ScreenRect(Math.Round(left), Math.Round(top), Math.Round(right - left), Math.Round(bottom - top));
    }

    /// <summary>Si aucune fenêtre au-dessus de <paramref name="root"/> ne touche la zone : seule la fenêtre de l'ancre serait lue.</summary>
    public static bool IsClear(IntPtr root, ScreenRect zone)
    {
        var own = (uint)Environment.ProcessId;
        for (var above = GetWindow(root, GW_HWNDPREV); above != IntPtr.Zero; above = GetWindow(above, GW_HWNDPREV))
        {
            if (!IsWindowVisible(above) || IsIconic(above) || IsCloaked(above)) continue;
            if (!GetWindowRect(above, out var r)) continue;
            if (r.Right <= zone.X || r.Left >= zone.X + zone.Width || r.Bottom <= zone.Y || r.Top >= zone.Y + zone.Height) continue;
            GetWindowThreadProcessId(above, out var processId);
            if (processId == own && WindowCaptureExclusion.IsExcluded(above)) continue; // absente de toute capture
            return false;
        }
        return true;
    }

    /// <summary>L'empreinte de la zone, ou null si l'écran n'a pas pu être lu.</summary>
    public static ContentFingerprint? Take(ScreenRect zone)
    {
        int x = (int)zone.X, y = (int)zone.Y, width = (int)zone.Width, height = (int)zone.Height;
        if (width <= 0 || height <= 0) return null;
        var shrink = Math.Min(1.0, (double)LargestSide / Math.Max(width, height));
        var outWidth = Math.Max(1, (int)Math.Round(width * shrink));
        var outHeight = Math.Max(1, (int)Math.Round(height * shrink));
        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return null;
        var memory = CreateCompatibleDC(screen);
        var info = new BITMAPINFO { biSize = 40 /* BITMAPINFOHEADER */, biWidth = outWidth, biHeight = -outHeight, biPlanes = 1, biBitCount = 32 };
        var bitmap = CreateDIBSection(screen, ref info, 0, out var bits, IntPtr.Zero, 0);
        try
        {
            if (memory == IntPtr.Zero || bitmap == IntPtr.Zero || bits == IntPtr.Zero) return null;
            var previous = SelectObject(memory, bitmap);
            SetStretchBltMode(memory, HALFTONE);
            SetBrushOrgEx(memory, 0, 0, IntPtr.Zero);
            var copied = StretchBlt(memory, 0, 0, outWidth, outHeight, screen, x, y, width, height, SRCCOPY | CAPTUREBLT);
            SelectObject(memory, previous);
            if (!copied) return null;
            GdiFlush();
            var pixels = new byte[outWidth * outHeight * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            var fingerprint = ContentFingerprint.Of(pixels, outWidth, outHeight);
            Array.Clear(pixels);
            return fingerprint;
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private static bool IsCloaked(IntPtr window) =>
        DwmGetWindowAttribute(window, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private const uint GW_HWNDPREV = 3, SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;
    private const int HALFTONE = 4, DWMWA_CLOAKED = 14;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        public int bmiColors;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr gdiObject);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr gdiObject);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr previous);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StretchBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, uint operation);
}
