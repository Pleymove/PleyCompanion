//
//  TargetHighlight.cs
//  PleyCompanion 0.13.0
//
//  What the cursor shows on its target (TargetPresentation): a glowing frame drawn round a known
//  rectangle (traced in 250 ms, held, faded), a dashed "I think it is here" ring turning round a
//  guess, and the violet ripple at a point (two rings, or one that does not grow with reduced
//  motion). The overlay calls Update each frame while one of them shows.
//

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using OpenClicky.Core.Pointing;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Overlay;

internal sealed class TargetHighlight
{
    private const double FrameThickness = 2;
    private const double FrameRadius = 6;
    private const double RingDiameter = 44;
    private const double RippleDiameter = 34;
    private const double RippleSeconds = 0.45;
    private const double RippleRingDelaySeconds = 0.12;
    private const double FadeSeconds = 0.3;

    private readonly Rectangle frame;
    private readonly DropShadowEffect frameGlow;
    private readonly Ellipse ring;
    private readonly RotateTransform ringRotation = new(0, RingDiameter / 2, RingDiameter / 2);
    private readonly Ellipse[] ripples = new Ellipse[2];
    private readonly ScaleTransform[] rippleScales = new ScaleTransform[2];

    private Rect frameRect;
    private double framePerimeterUnits;
    private Point ringCenter;
    private Point rippleCenter;
    private double emphasis = 1;
    private double shownAt = double.NegativeInfinity;
    private double hiddenAt = double.NegativeInfinity;
    private double rippleStartedAt = double.NegativeInfinity;
    private int rippleRings = 2;
    private bool rippleGrows = true;
    private TargetMark? mark;

    public TargetHighlight()
    {
        frameGlow = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 10, Opacity = 0.6, RenderingBias = RenderingBias.Performance };
        frame = new Rectangle { StrokeThickness = FrameThickness, RadiusX = FrameRadius, RadiusY = FrameRadius, Opacity = 0, IsHitTestVisible = false, Effect = frameGlow };
        ring = new Ellipse
        {
            Width = RingDiameter,
            Height = RingDiameter,
            StrokeThickness = 2,
            StrokeDashArray = new DoubleCollection { 3, 2.5 },
            StrokeDashCap = PenLineCap.Round,
            Opacity = 0,
            IsHitTestVisible = false,
            RenderTransform = ringRotation,
        };
        for (var index = 0; index < ripples.Length; index++)
        {
            rippleScales[index] = new ScaleTransform(0.3, 0.3);
            ripples[index] = new Ellipse
            {
                Width = RippleDiameter,
                Height = RippleDiameter,
                StrokeThickness = 2.5,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = rippleScales[index],
            };
        }
        ApplyColors(PleyCursorPalette.Glow, highContrast: false);
    }

    public IEnumerable<UIElement> Elements => new UIElement[] { frame, ring, ripples[0], ripples[1] };

    public void ApplyColors(Color glow, bool highContrast)
    {
        var (_, deep, glowColor) = PleyCursorPalette.GradientFor(glow);
        frame.Stroke = highContrast ? SystemColors.HighlightBrush : DS.Brush(glowColor);
        frameGlow.Color = glowColor;
        frame.Effect = highContrast ? null : frameGlow;
        ring.Stroke = highContrast ? SystemColors.HighlightBrush : DS.Brush(deep);
        var rippleBrush = highContrast ? SystemColors.HighlightBrush : DS.Brush(glowColor);
        foreach (var ripple in ripples) ripple.Stroke = rippleBrush;
    }

    /// <summary>The frame round <paramref name="rect"/> (this overlay's DIPs).</summary>
    public void ShowFrame(Rect rect, double emphasis, double now)
    {
        mark = TargetMark.Frame;
        this.emphasis = emphasis;
        frameRect = rect;
        frame.Width = Math.Max(rect.Width, 1);
        frame.Height = Math.Max(rect.Height, 1);
        var straight = 2 * (Math.Max(rect.Width - 2 * FrameRadius, 0) + Math.Max(rect.Height - 2 * FrameRadius, 0));
        framePerimeterUnits = (straight + 2 * Math.PI * FrameRadius) / FrameThickness + 1;
        shownAt = now;
        hiddenAt = double.NegativeInfinity;
        ring.Opacity = 0;
    }

    /// <summary>The dashed ring round <paramref name="center"/>.</summary>
    public void ShowSearchRing(Point center, double emphasis, double now)
    {
        mark = TargetMark.SearchRing;
        this.emphasis = emphasis;
        ringCenter = center;
        shownAt = now;
        hiddenAt = double.NegativeInfinity;
        frame.Opacity = 0;
    }

    /// <summary>The ripple at <paramref name="center"/>: two rings 120 ms apart that grow, or one still ring that fades.</summary>
    public void StartRipple(Point center, double now, CursorChoreography choreography)
    {
        rippleCenter = center;
        rippleStartedAt = now;
        rippleRings = Math.Clamp(choreography.RippleRings, 1, ripples.Length);
        rippleGrows = choreography.RippleGrows;
    }

    /// <summary>Fades the frame or the ring out.</summary>
    public void Hide(double now)
    {
        if (mark is null || hiddenAt > shownAt) return;
        hiddenAt = now;
    }

    /// <summary>Removes everything at once.</summary>
    public void Clear()
    {
        mark = null;
        rippleStartedAt = double.NegativeInfinity;
        frame.Opacity = 0;
        ring.Opacity = 0;
        foreach (var ripple in ripples) ripple.Opacity = 0;
    }

    /// <summary>Whether anything still shows or moves.</summary>
    public bool IsActive(double now) =>
        // A little past the last ring, so the frame after it hides it.
        mark is not null || now - rippleStartedAt < RippleSeconds + RippleRingDelaySeconds * (ripples.Length - 1) + 0.1;

    public void Update(double now, CursorChoreography choreography, Action<UIElement, double, double> place)
    {
        UpdateMark(now, choreography, place);
        UpdateRipples(now, place);
    }

    private void UpdateMark(double now, CursorChoreography choreography, Action<UIElement, double, double> place)
    {
        if (mark is null) return;
        var fade = 1.0;
        if (hiddenAt > shownAt)
        {
            fade = Math.Clamp(1 - (now - hiddenAt) / FadeSeconds, 0, 1);
            if (fade <= 0)
            {
                mark = null;
                frame.Opacity = 0;
                ring.Opacity = 0;
                return;
            }
        }
        if (mark == TargetMark.Frame)
        {
            var drawn = choreography.FrameDrawSeconds <= 0 ? 1 : Math.Clamp((now - shownAt) / choreography.FrameDrawSeconds, 0, 1);
            if (drawn < 1)
            {
                frame.StrokeDashArray = new DoubleCollection { framePerimeterUnits, framePerimeterUnits };
                frame.StrokeDashOffset = framePerimeterUnits * (1 - Tween.Ease(drawn, Easing.EaseOut));
            }
            else if (frame.StrokeDashArray is { Count: > 0 })
            {
                frame.StrokeDashArray = null;
                frame.StrokeDashOffset = 0;
            }
            frame.Opacity = emphasis * fade;
            place(frame, frameRect.X, frameRect.Y);
        }
        else if (mark == TargetMark.SearchRing)
        {
            ringRotation.Angle = choreography.SearchRingTurnSeconds > 0 ? now % choreography.SearchRingTurnSeconds / choreography.SearchRingTurnSeconds * 360 : 0;
            ring.Opacity = emphasis * fade * Math.Clamp((now - shownAt) / 0.2, 0, 1);
            place(ring, ringCenter.X - RingDiameter / 2, ringCenter.Y - RingDiameter / 2);
        }
    }

    private void UpdateRipples(double now, Action<UIElement, double, double> place)
    {
        for (var index = 0; index < ripples.Length; index++)
        {
            var ripple = ripples[index];
            var elapsed = now - rippleStartedAt - index * RippleRingDelaySeconds;
            if (index >= rippleRings || elapsed < 0 || elapsed >= RippleSeconds)
            {
                if (ripple.Opacity != 0) ripple.Opacity = 0;
                continue;
            }
            var progress = Tween.Ease(elapsed / RippleSeconds, Easing.EaseOut);
            var size = rippleGrows ? 0.3 + (1.4 - 0.3) * progress : 1.0;
            rippleScales[index].ScaleX = size;
            rippleScales[index].ScaleY = size;
            ripple.Opacity = 0.9 * (1 - progress);
            place(ripple, rippleCenter.X - RippleDiameter / 2, rippleCenter.Y - RippleDiameter / 2);
        }
    }
}
