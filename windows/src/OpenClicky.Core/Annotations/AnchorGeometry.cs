// Annotation contextuelle : passage entre les pixels de la capture (le canevas de la scène de dessin, ce que Claude et
// l'OCR voient) et les pixels écran globaux (ce que le curseur et UI Automation utilisent). Pur et testé.

using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.Annotations;

public static class AnchorGeometry
{
    /// <summary>Le rayon d'une zone estimée quand rien n'a été retrouvé, en DIP (celui du curseur, TargetPresentation).</summary>
    public const double ZoneRadiusDips = TargetPresentation.DefaultZoneRadiusDips;

    public static double ScaleX(CompanionScreenCapture capture) => capture.DisplayFrame.Width / (double)Math.Max(capture.ScreenshotWidthInPixels, 1);
    public static double ScaleY(CompanionScreenCapture capture) => capture.DisplayFrame.Height / (double)Math.Max(capture.ScreenshotHeightInPixels, 1);

    /// <summary>Un point de la capture en pixels écran globaux.</summary>
    public static ScreenPoint ToGlobal(CompanionScreenCapture capture, ScreenPoint inScreenshot) =>
        new(capture.DisplayFrame.Left + inScreenshot.X * ScaleX(capture), capture.DisplayFrame.Top + inScreenshot.Y * ScaleY(capture));

    /// <summary>Un rectangle de la capture en pixels écran globaux.</summary>
    public static ScreenRect ToGlobal(CompanionScreenCapture capture, ScreenRect inScreenshot)
    {
        var topLeft = ToGlobal(capture, new ScreenPoint(inScreenshot.X, inScreenshot.Y));
        return new ScreenRect(topLeft.X, topLeft.Y, inScreenshot.Width * ScaleX(capture), inScreenshot.Height * ScaleY(capture));
    }

    /// <summary>Un rectangle en pixels écran globaux (UI Automation) ramené dans la capture.</summary>
    public static ScreenRect ToScreenshot(CompanionScreenCapture capture, ScreenRect global) => new(
        (global.X - capture.DisplayFrame.Left) / ScaleX(capture), (global.Y - capture.DisplayFrame.Top) / ScaleY(capture),
        global.Width / ScaleX(capture), global.Height / ScaleY(capture));

    /// <summary>Le cadre du moniteur capturé, en pixels écran globaux.</summary>
    public static ScreenRect DisplayFrame(CompanionScreenCapture capture) =>
        new(capture.DisplayFrame.Left, capture.DisplayFrame.Top, capture.DisplayFrame.Width, capture.DisplayFrame.Height);

    /// <summary>Le rayon d'une zone estimée en unités du canevas : <see cref="ZoneRadiusDips"/> à l'échelle du moniteur.</summary>
    public static double ZoneRadiusInScreenshot(CompanionScreenCapture capture) =>
        ZoneRadiusDips * Math.Max(capture.DisplayScale, 0.5) / Math.Max(ScaleX(capture), 0.01);

    /// <summary>L'élément retrouvé en cible du curseur, en pixels écran globaux, avec la précision donnée.</summary>
    public static PointingTarget TargetFor(CompanionScreenCapture capture, ScreenRect boundsInScreenshot, PointingConfidence confidence, string? label = null)
    {
        var global = ToGlobal(capture, boundsInScreenshot);
        return new PointingTarget(new ScreenPoint(global.X + global.Width / 2, global.Y + global.Height / 2), DisplayFrame(capture), label, global, confidence);
    }
}
