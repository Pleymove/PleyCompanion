// What the pointer is told about its target (0.13.0-beta.2): the one contract between whoever finds a target (the
// answer's [POINT] tag, the screen understanding of 0.13.2, Draw & Explain, the tours) and the cursor that shows it.
// The cursor never claims more than it is told: a rectangle it was given is framed, a bare point is touched by the tip,
// and an estimate is shown as a zone round the point, never as a precise target.

using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Pointing;

/// <summary>How precisely the target is known, which decides how the cursor marks it.</summary>
public enum PointingPrecision
{
    /// <summary>Only a point (every [POINT] tag until 0.13.2): the tip touches it, a small ring marks it, no frame.</summary>
    Point,
    /// <summary>The element's rectangle is known (UI Automation, a window control, an exact OCR match): the cursor
    /// traces a frame round it.</summary>
    Element,
    /// <summary>An estimate: a dashed zone round the point, "Je pense que c'est ici", never a demonstrated click.</summary>
    Zone,
}

/// <param name="Location">Where to point, in global physical pixels (the tip lands exactly there).</param>
/// <param name="DisplayFrame">The monitor holding <paramref name="Location"/>, in global physical pixels.</param>
/// <param name="Label">The bubble's words (null: one of the cursor's own phrases).</param>
/// <param name="Bounds">The element's rectangle in global physical pixels, when it is known.</param>
/// <param name="Confidence">How sure the finder is; null when it does not say (a plain point).</param>
/// <param name="ZoneRadius">For an estimate: how far the target may be from <paramref name="Location"/>, in physical
/// pixels (0: the cursor's default zone).</param>
/// <param name="Accompany">Following speech (an annotated explanation, 0.13.0-beta.4): the cursor goes there and pauses
/// briefly, without a bubble, frame, zone or ring, then returns unless it is sent on. False: the usual pointing.</param>
public sealed record PointingTarget(
    ScreenPoint Location,
    ScreenRect DisplayFrame,
    string? Label = null,
    ScreenRect? Bounds = null,
    PointingConfidence? Confidence = null,
    double ZoneRadius = 0,
    bool Accompany = false)
{
    /// <summary>Element when a rectangle came with at least medium confidence; Zone for a low confidence or a given zone
    /// radius; Point otherwise.</summary>
    public PointingPrecision Precision => PrecisionOf(Bounds, Confidence, ZoneRadius);

    public static PointingPrecision PrecisionOf(ScreenRect? bounds, PointingConfidence? confidence, double zoneRadius = 0)
    {
        if (confidence == PointingConfidence.Low || zoneRadius > 0) return PointingPrecision.Zone;
        if (bounds is { } rect && rect.Width > 0 && rect.Height > 0) return PointingPrecision.Element;
        return PointingPrecision.Point;
    }
}
