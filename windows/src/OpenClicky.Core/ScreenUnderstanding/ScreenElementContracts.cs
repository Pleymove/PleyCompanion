// Screen understanding (0.13.2): the one contract for finding a named element on a capture. The ask lane's [POINT]
// tags, the realtime lane's point_at / click and the voice-synced annotations (Core/Annotations) all ask the same
// question: "where is the element called X on this screenshot, and how sure are we?". The answer carries only the
// precision that was really measured: a rectangle read from UI Automation or from the OCR is an Element, Claude's
// point without a box is a Point, a bare estimate is a Zone. Nothing here ever turns a guess into a frame.

using OpenClicky.Core.Platform;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Core.ScreenUnderstanding;

/// <summary>Where a found element's position came from, best first in the locator chain.</summary>
public enum ElementSource
{
    /// <summary>Nothing confirmed it: the caller's own estimate (always <see cref="PointingConfidence.Low"/>).</summary>
    ModelGuess,
    /// <summary>A window's close / minimize / maximize button, from the window's own frame.</summary>
    WindowControl,
    /// <summary>A browser tab, from the browser's tab strip.</summary>
    BrowserTab,
    /// <summary>The element's visible text, read by the OCR of the same screenshot.</summary>
    Ocr,
    /// <summary>A control of the foreground window's UI Automation tree.</summary>
    Accessibility,
    /// <summary>Claude on the same screenshot (a paid call, only where the caller allows it).</summary>
    Grounding,
    /// <summary>Claude's point, snapped to the OCR box of the text it named.</summary>
    GroundingSnappedToOcr,
}

/// <summary>What to look for on the capture.</summary>
/// <param name="Text">The element's visible text, or its accessible name ("Joindre un fichier"); empty for an icon.</param>
/// <param name="Role">Optional kind of element: button, link, text, header, cell, tab, menu, field, image (or a UI
/// Automation control type such as "Button"). Used to rank UI Automation controls; never required.</param>
/// <param name="Near">Approximate position in the capture's pixels (the model's estimate); null when unknown.</param>
/// <param name="Within">Optional name of the container (list row, group, dialog) the element sits in.</param>
/// <param name="Nth">1-based occurrence in reading order (top to bottom, then left to right) when the text repeats; 0:
/// no preference, the nearest unambiguous occurrence.</param>
/// <param name="Label">The short description the model gave ("joindre", "close button"), used when
/// <paramref name="Text"/> is empty and by the window-control and browser-tab steps.</param>
/// <param name="UserRequest">The person's words, which tell two identical captions apart ("the Edit of the second row").</param>
/// <param name="AllowGrounding">Ask Claude when nothing local found it (2 to 4 s, a paid call). Off by default: the
/// annotations never do it.</param>
/// <param name="TargetsPicture">The element is an image or a video, not its caption: OCR and UI Automation captions are
/// skipped so the caption under a thumbnail is never taken for the picture.</param>
public sealed record ElementQuery(
    string Text,
    string? Role = null,
    ScreenPoint? Near = null,
    string? Within = null,
    int Nth = 0,
    string? Label = null,
    string? UserRequest = null,
    bool AllowGrounding = false,
    bool TargetsPicture = false)
{
    /// <summary>The caption to match: the visible text, else the label.</summary>
    public string Caption => Text.Trim().Length > 0 ? Text.Trim() : (Label ?? "").Trim();
}

/// <summary>An element found on a capture.</summary>
/// <param name="Target">For the cursor: global physical pixels, with exactly the precision that was measured (Element
/// with a rectangle, Point, or Zone for an estimate).</param>
/// <param name="PointInScreenshot">Where to point, in the capture's pixels.</param>
/// <param name="BoundsInScreenshot">The element's rectangle in the capture's pixels, for drawing on the canvas; null
/// when no rectangle was measured (Claude's point, a browser tab's centre, an estimate).</param>
/// <param name="Source">Which step found it.</param>
/// <param name="Confidence">How sure the step is (same value as <c>Target.Confidence</c>).</param>
/// <param name="Resolution">The log sentence ("snapped to \"Nouveau\" (412, 88, 23 px away)"). No screen content beyond
/// the caption that was asked for.</param>
/// <param name="MatchedText">The text or accessible name that matched, as read; null for a guess or a window control.</param>
public sealed record FoundElement(
    PointingTarget Target,
    ScreenPoint PointInScreenshot,
    ScreenRect? BoundsInScreenshot,
    ElementSource Source,
    PointingConfidence Confidence,
    string Resolution,
    string? MatchedText = null)
{
    /// <summary>Something other than the caller's estimate confirmed the position.</summary>
    public bool IsLocated => Source != ElementSource.ModelGuess;

    /// <summary>A found element, converted for the cursor. The confidence decides the precision the cursor shows; the
    /// rectangle is only kept when one was measured.</summary>
    public static FoundElement Make(CompanionScreenCapture capture, ScreenPoint point, ScreenRect? bounds, ElementSource source,
                                    PointingConfidence confidence, string resolution, string? matchedText = null, string? label = null)
    {
        var target = new PointingTarget(
            ScreenshotGeometry.ToGlobal(capture, point),
            ScreenshotGeometry.DisplayFrameOf(capture),
            label,
            bounds is { IsEmpty: false } rect ? ScreenshotGeometry.ToGlobal(capture, rect) : null,
            confidence);
        return new FoundElement(target, point, bounds is { IsEmpty: false } ? bounds : null, source, confidence, resolution, matchedText);
    }

    /// <summary>The caller's own estimate, unconfirmed: a Zone round the point, never a frame, never a click.</summary>
    public static FoundElement Estimate(CompanionScreenCapture capture, ScreenPoint guess, string resolution = "using the guess", string? label = null) =>
        Make(capture, guess, null, ElementSource.ModelGuess, PointingConfidence.Low, resolution, null, label);
}

/// <summary>Finds elements on one capture. <see cref="Begin"/> starts reading the screen (OCR, UI Automation) once,
/// right after the capture, so that it is ready while the model is still writing; every query of the answer (up to 40
/// annotation anchors) then reuses that reading.</summary>
public interface IScreenElementFinder
{
    IScreenElementSession Begin(CompanionScreenCapture capture, CancellationToken cancellationToken = default);
}

/// <summary>One capture's reading. Dispose it when the answer is over: pending OCR and UI Automation work is cancelled.</summary>
public interface IScreenElementSession : IDisposable
{
    CompanionScreenCapture Capture { get; }

    /// <summary>The element, or null when nothing on the screen confirms it and the query gave no estimate. With an
    /// estimate (<see cref="ElementQuery.Near"/>) and nothing found, the answer is <see cref="FoundElement.Estimate"/>
    /// (a Zone, Low): the caller decides whether to show it.</summary>
    Task<FoundElement?> FindAsync(ElementQuery query, CancellationToken cancellationToken = default);
}

/// <summary>Screenshot pixels ↔ global physical pixels for a capture.</summary>
public static class ScreenshotGeometry
{
    public static ScreenPoint ToGlobal(CompanionScreenCapture capture, ScreenPoint point)
    {
        var global = capture.GlobalPoint(point.X, point.Y);
        return new ScreenPoint(global.X, global.Y);
    }

    public static ScreenRect ToGlobal(CompanionScreenCapture capture, ScreenRect rect)
    {
        var topLeft = capture.GlobalPoint(rect.Left, rect.Top);
        var bottomRight = capture.GlobalPoint(rect.Right, rect.Bottom);
        return new ScreenRect(topLeft.X, topLeft.Y, Math.Max(0, bottomRight.X - topLeft.X), Math.Max(0, bottomRight.Y - topLeft.Y));
    }

    public static ScreenRect ToScreenshot(CompanionScreenCapture capture, PixelRect global)
    {
        var (left, top) = capture.ScreenshotPoint(new PixelPoint(global.Left, global.Top));
        var (right, bottom) = capture.ScreenshotPoint(new PixelPoint(global.Left + global.Width, global.Top + global.Height));
        return new ScreenRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public static ScreenRect DisplayFrameOf(CompanionScreenCapture capture) =>
        new(capture.DisplayFrame.Left, capture.DisplayFrame.Top, capture.DisplayFrame.Width, capture.DisplayFrame.Height);
}
