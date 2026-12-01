// How the cursor shows what it points at (0.13.0-beta.2), from how precisely the target is known (PointingTarget): a
// frame traced round an element whose rectangle is known, a small ring under the tip for a bare point, a dashed zone for
// an estimate, and the "not found" state. It never claims more precision than it was given: no frame without a
// rectangle, no demonstrated click on an estimate. Pure, so each case is tested.

using OpenClicky.Core.Companion;

namespace OpenClicky.Core.Pointing;

public enum TargetMark
{
    /// <summary>Only a point is known: the tip touches it and a small ring settles round it.</summary>
    Point,
    /// <summary>A frame traced round the element's rectangle.</summary>
    Frame,
    /// <summary>A dashed zone round the point: an estimate, not a located element.</summary>
    Zone,
    /// <summary>Nothing was found: a short sway, an amber dot and the words.</summary>
    NotFound,
}

/// <param name="Mark">What is drawn at the target.</param>
/// <param name="Emphasis">1 for a sure target, 0.7 for a fairly sure one (the mark's opacity).</param>
/// <param name="BubbleText">What the bubble says.</param>
/// <param name="ShowsClickRipple">Whether a demonstrated click may ripple there (never on an estimate).</param>
/// <param name="FrameRect">The frame, in global pixels, grown by the padding and kept on the screen; null without one.</param>
/// <param name="ZoneRadius">The zone's radius in DIPs (Zone only, else 0).</param>
public sealed record TargetPresentation(TargetMark Mark, double Emphasis, string BubbleText, bool ShowsClickRipple, ScreenRect? FrameRect, double ZoneRadius = 0)
{
    /// <summary>Room between a target and its frame, in DIPs.</summary>
    public const double FramePaddingDips = 4;
    /// <summary>The zone drawn round an estimate when the finder gives no radius, and the smallest one, in DIPs.</summary>
    public const double DefaultZoneRadiusDips = 22;
    /// <summary>The largest zone, in DIPs: past that the estimate is not worth showing as a place.</summary>
    public const double MaxZoneRadiusDips = 90;

    /// <summary>Decides the presentation for <paramref name="target"/>. <paramref name="scale"/> turns DIPs into the
    /// target's pixels; <paramref name="phraseIndex"/> picks among the pointing phrases.</summary>
    public static TargetPresentation Decide(PointingTarget target, double scale = 1, int phraseIndex = 0, bool found = true) =>
        Decide(target.Label, target.Bounds, target.Confidence, target.DisplayFrame, scale, phraseIndex, found, target.ZoneRadius);

    /// <summary>Decides the presentation. <paramref name="label"/> is the finder's words for the target (null: a phrase
    /// of our own); <paramref name="screenFrame"/> keeps the frame on its display; <paramref name="zoneRadius"/> is an
    /// estimate's reach in physical pixels.</summary>
    public static TargetPresentation Decide(
        string? label,
        ScreenRect? bounds,
        PointingConfidence? confidence,
        ScreenRect screenFrame,
        double scale = 1,
        int phraseIndex = 0,
        bool found = true,
        double zoneRadius = 0)
    {
        var trimmedLabel = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        if (!found) return new TargetPresentation(TargetMark.NotFound, 1, OverlayTexts.NotFound, false, null);
        var safeScale = Math.Max(scale, 0.1);

        switch (PointingTarget.PrecisionOf(bounds, confidence, zoneRadius))
        {
            case PointingPrecision.Zone:
                var radius = zoneRadius > 0 ? Math.Clamp(zoneRadius / safeScale, DefaultZoneRadiusDips, MaxZoneRadiusDips) : DefaultZoneRadiusDips;
                return new TargetPresentation(TargetMark.Zone, 1, OverlayTexts.Searching, false, null, radius);
            case PointingPrecision.Element:
                var emphasis = confidence == PointingConfidence.Medium ? 0.7 : 1;
                var defaultWords = confidence == PointingConfidence.Medium
                    ? OverlayTexts.Text(OverlayTexts.PointJustThereKey)
                    : OverlayTexts.Text(OverlayTexts.PointHereKey);
                return new TargetPresentation(TargetMark.Frame, emphasis, trimmedLabel ?? defaultWords, true, FrameAround(bounds!.Value, screenFrame, scale));
            default:
                return new TargetPresentation(TargetMark.Point, confidence == PointingConfidence.Medium ? 0.7 : 1,
                    trimmedLabel ?? OverlayTexts.PointPhrase(phraseIndex), true, null);
        }
    }

    /// <summary><paramref name="target"/> grown by the padding and clamped to <paramref name="screenFrame"/> (when it has a size).</summary>
    public static ScreenRect FrameAround(ScreenRect target, ScreenRect screenFrame, double scale = 1)
    {
        var padding = FramePaddingDips * Math.Max(scale, 0.1);
        var left = target.X - padding;
        var top = target.Y - padding;
        var right = target.X + target.Width + padding;
        var bottom = target.Y + target.Height + padding;
        if (screenFrame.Width > 0 && screenFrame.Height > 0)
        {
            left = Math.Max(left, screenFrame.X);
            top = Math.Max(top, screenFrame.Y);
            right = Math.Min(right, screenFrame.X + screenFrame.Width);
            bottom = Math.Min(bottom, screenFrame.Y + screenFrame.Height);
        }
        return new ScreenRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }
}
