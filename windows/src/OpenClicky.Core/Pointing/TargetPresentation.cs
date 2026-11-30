// How the cursor shows what it points at (0.13.0), from what the pointing knows: a frame round a sure target, a softer one
// round a fairly sure one, a dashed "I think it is here" ring round a guess, the classic ripple when only a point is known
// (every point before 0.13.2), and the "not found" state. Pure, so each case is tested.

using OpenClicky.Core.Companion;

namespace OpenClicky.Core.Pointing;

public enum TargetMark
{
    /// <summary>Only a point is known: the arrival ripple, as pointing has always looked.</summary>
    Ripple,
    /// <summary>A glowing frame round the target's rectangle.</summary>
    Frame,
    /// <summary>A dashed ring round the point: the cursor is not sure.</summary>
    SearchRing,
    /// <summary>Nothing was found: a little shake, an amber dot and the words.</summary>
    NotFound,
}

/// <param name="Mark">What is drawn at the target.</param>
/// <param name="Emphasis">1 for a sure target, 0.7 for a fairly sure one (the frame's opacity).</param>
/// <param name="BubbleText">What the bubble says.</param>
/// <param name="ShowsClickRipple">Whether a demonstrated click may ripple there (never on a guess).</param>
/// <param name="FrameRect">The frame, in global pixels, grown by the padding and kept on the screen; null without one.</param>
public sealed record TargetPresentation(TargetMark Mark, double Emphasis, string BubbleText, bool ShowsClickRipple, ScreenRect? FrameRect)
{
    /// <summary>Room between a target and its frame, in DIPs.</summary>
    public const double FramePaddingDips = 5;

    /// <summary>Decides the presentation. <paramref name="label"/> is the model's words for the target (null: a phrase
    /// of our own); <paramref name="screenFrame"/> keeps the frame on its display; <paramref name="scale"/> turns the
    /// padding into pixels; <paramref name="phraseIndex"/> picks among the pointing phrases.</summary>
    public static TargetPresentation Decide(
        string? label,
        ScreenRect? bounds,
        PointingConfidence? confidence,
        ScreenRect screenFrame,
        double scale = 1,
        int phraseIndex = 0,
        bool found = true)
    {
        var trimmedLabel = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        if (!found) return new TargetPresentation(TargetMark.NotFound, 1, OverlayTexts.NotFound, false, null);

        var frame = bounds is { } rect && rect.Width > 0 && rect.Height > 0 ? FrameAround(rect, screenFrame, scale) : (ScreenRect?)null;
        switch (confidence)
        {
            case PointingConfidence.Low:
                return new TargetPresentation(TargetMark.SearchRing, 1, OverlayTexts.Searching, false, null);
            case PointingConfidence.Medium:
                return new TargetPresentation(frame is null ? TargetMark.Ripple : TargetMark.Frame, 0.7,
                    trimmedLabel ?? OverlayTexts.Text(OverlayTexts.PointJustThereKey), true, frame);
            case PointingConfidence.High:
                return new TargetPresentation(frame is null ? TargetMark.Ripple : TargetMark.Frame, 1,
                    trimmedLabel ?? OverlayTexts.Text(OverlayTexts.PointHereKey), true, frame);
            default:
                // Only a point (all pointing until 0.13.2): exactly as before, with our own words when none came.
                return new TargetPresentation(frame is null ? TargetMark.Ripple : TargetMark.Frame, 1,
                    trimmedLabel ?? OverlayTexts.PointPhrase(phraseIndex), true, frame);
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
