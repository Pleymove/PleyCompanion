//
//  TargetHighlight.cs
//  PleyCompanion 0.13.0-beta.4
//
//  What the cursor shows on its target, as TargetPresentation decides, never more precise than it
//  was told:
//    - an element whose rectangle is known: a frame drawn round it like a pen stroke, growing both
//      ways from the point nearest the tip and closing on the far side (0.7 s, eased), two small
//      bright heads leading the line, the frame closing in on the element as it is drawn (from 5 %
//      larger), then its soft glow settling and a faint fill coming in;
//    - a bare point: a small ring drawn round the tip from the top, both ways, as it settles;
//    - an estimate: a dashed zone of the estimate's size, easing in and turning slowly;
//    - a demonstrated click: two rings growing from the tip, one after the other.
//  Leaving, each mark fades while widening slightly, rather than vanishing.
//  beta.4 after Pierre's review of beta.2 ("trop sèches") : longer, softer traces and transitions.
//  Reduced motion shows each at once, still. High contrast uses the system highlight, no fills.
//  The overlay calls Update each frame while one of them shows.
//

using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using OpenClicky.Core.Pointing;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Overlay;

internal sealed class TargetHighlight
{
    private const double FrameThickness = 1.75;
    private const double FrameSoftThickness = 5;
    private const double FrameMaxRadius = 8;
    private const double ZoneThickness = 1.5;
    private const double PointRadius = 9;
    private const double PointThickness = 1.5;
    private const double HeadRadius = 3;
    private const double FillSeconds = 0.35;
    private const double LeaveGrowth = 0.03;
    private const double ClickRadius = 17;
    private const double FadeSeconds = 0.3;
    private const double ZoneAppearSeconds = 0.5;

    private readonly Path frameFill;
    private readonly Path frameSoft;
    private readonly Path frameLine;
    private readonly Ellipse zoneFill;
    private readonly Ellipse zoneRing;
    private readonly RotateTransform zoneRotation = new();
    private readonly Path pointRing;
    private readonly ScaleTransform frameScale = new(1, 1);
    private readonly ScaleTransform pointScale = new(1, 1, PointRadius, PointRadius);
    private readonly Ellipse[] frameHeads = new Ellipse[2];
    private PathGeometry? frameFlat;
    private readonly Ellipse[] clickRings = new Ellipse[2];
    private readonly ScaleTransform[] clickScales = new ScaleTransform[2];

    private TargetMark? mark;
    private Rect frameRect;
    private double framePerimeter;
    private Point center;
    private double zoneRadius;
    private double emphasis = 1;
    private double shownAt = double.NegativeInfinity;
    private double hiddenAt = double.NegativeInfinity;
    private Point clickCenter;
    private double clickStartedAt = double.NegativeInfinity;
    private bool highContrast;

    public TargetHighlight()
    {
        frameFill = new Path { IsHitTestVisible = false, Opacity = 0, RenderTransform = frameScale };
        frameSoft = MakeLine(FrameSoftThickness);
        frameLine = MakeLine(FrameThickness);
        frameSoft.RenderTransform = frameScale;
        frameLine.RenderTransform = frameScale;
        for (var index = 0; index < frameHeads.Length; index++)
        {
            frameHeads[index] = new Ellipse { Width = 2 * HeadRadius, Height = 2 * HeadRadius, IsHitTestVisible = false, Opacity = 0 };
        }
        zoneFill = new Ellipse { IsHitTestVisible = false, Opacity = 0 };
        zoneRing = new Ellipse
        {
            StrokeThickness = ZoneThickness,
            StrokeDashArray = new DoubleCollection { 2.4, 2.4 },
            StrokeDashCap = PenLineCap.Round,
            IsHitTestVisible = false,
            Opacity = 0,
            RenderTransform = zoneRotation,
        };
        pointRing = MakeLine(PointThickness);
        pointRing.Data = Circle(PointRadius);
        pointRing.RenderTransform = pointScale;
        for (var index = 0; index < clickRings.Length; index++)
        {
            clickScales[index] = new ScaleTransform(1, 1, ClickRadius, ClickRadius);
            clickRings[index] = new Ellipse
            {
                Width = 2 * ClickRadius,
                Height = 2 * ClickRadius,
                StrokeThickness = 2,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransform = clickScales[index],
            };
        }
        ApplyColors(PleyCursorPalette.Glow, highContrast: false);
    }

    private static Path MakeLine(double thickness) => new()
    {
        StrokeThickness = thickness,
        StrokeLineJoin = PenLineJoin.Round,
        StrokeDashCap = PenLineCap.Round,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        IsHitTestVisible = false,
        Opacity = 0,
    };

    /// <summary>Under the pointer: the frame, the zone and the point ring.</summary>
    public IEnumerable<UIElement> UnderElements => new UIElement[] { frameFill, zoneFill, frameSoft, frameLine, frameHeads[0], frameHeads[1], zoneRing, pointRing };

    /// <summary>Over the pointer: the click rings.</summary>
    public IEnumerable<UIElement> OverElements => clickRings;

    public void ApplyColors(Color picked, bool highContrast)
    {
        this.highContrast = highContrast;
        var (_, _, glowColor) = PleyCursorPalette.GradientFor(picked);
        Brush line = highContrast ? SystemColors.HighlightBrush : DS.Brush(glowColor);
        frameLine.Stroke = line;
        frameSoft.Stroke = highContrast ? null : DS.Brush(glowColor, 0.2);
        frameFill.Fill = highContrast ? null : DS.Brush(glowColor, 0.07);
        zoneRing.Stroke = line;
        zoneFill.Fill = highContrast ? null : DS.Brush(glowColor, 0.08);
        pointRing.Stroke = line;
        pointRing.Fill = null;
        // The pen's heads: a bright core fading into the glow colour.
        var (light, _, _) = PleyCursorPalette.GradientFor(picked);
        Brush head = highContrast ? SystemColors.HighlightBrush : new RadialGradientBrush(new GradientStopCollection
        {
            new(PleyCursorPalette.SparkleFill, 0),
            new(light, 0.45),
            new(Color.FromArgb(0, glowColor.R, glowColor.G, glowColor.B), 1),
        });
        head.Freeze();
        foreach (var dot in frameHeads) dot.Fill = head;
        foreach (var ring in clickRings) ring.Stroke = line;
    }

    /// <summary>The frame round <paramref name="rect"/> (this overlay's DIPs), traced from the point nearest
    /// <paramref name="tip"/>.</summary>
    public void ShowFrame(Rect rect, Point tip, double emphasis, double now)
    {
        ClearMarks();
        mark = TargetMark.Frame;
        this.emphasis = emphasis;
        frameRect = rect;
        var (outline, perimeter) = RoundedFrame(new Rect(0, 0, Math.Max(rect.Width, 2), Math.Max(rect.Height, 2)), new Point(tip.X - rect.X, tip.Y - rect.Y));
        framePerimeter = perimeter;
        frameFlat = PathGeometry.CreateFromGeometry(outline).GetFlattenedPathGeometry();
        frameFlat.Freeze();
        frameScale.CenterX = rect.Width / 2;
        frameScale.CenterY = rect.Height / 2;
        frameLine.Data = outline;
        frameSoft.Data = outline;
        frameFill.Data = outline;
        shownAt = now;
        hiddenAt = double.NegativeInfinity;
    }

    /// <summary>The dashed zone of <paramref name="radius"/> round <paramref name="zoneCenter"/>.</summary>
    public void ShowZone(Point zoneCenter, double radius, double now)
    {
        ClearMarks();
        mark = TargetMark.Zone;
        emphasis = 1;
        center = zoneCenter;
        zoneRadius = Math.Max(radius, 8);
        var diameter = 2 * zoneRadius;
        foreach (var ellipse in new[] { zoneRing, zoneFill })
        {
            ellipse.Width = diameter;
            ellipse.Height = diameter;
        }
        zoneRotation.CenterX = zoneRadius;
        zoneRotation.CenterY = zoneRadius;
        shownAt = now;
        hiddenAt = double.NegativeInfinity;
    }

    /// <summary>The small ring round a bare point.</summary>
    public void ShowPoint(Point point, double emphasis, double now)
    {
        ClearMarks();
        mark = TargetMark.Point;
        this.emphasis = emphasis;
        center = point;
        shownAt = now;
        hiddenAt = double.NegativeInfinity;
    }

    /// <summary>A demonstrated click at <paramref name="point"/>.</summary>
    public void StartClick(Point point, double now)
    {
        clickCenter = point;
        clickStartedAt = now;
    }

    /// <summary>Fades the mark out.</summary>
    public void Hide(double now)
    {
        if (mark is null || hiddenAt > shownAt) return;
        hiddenAt = now;
    }

    /// <summary>Removes everything at once.</summary>
    public void Clear()
    {
        ClearMarks();
        clickStartedAt = double.NegativeInfinity;
        foreach (var ring in clickRings) ring.Opacity = 0;
    }

    private void ClearMarks()
    {
        mark = null;
        foreach (var element in UnderElements) element.Opacity = 0;
    }

    /// <summary>Whether anything still shows or moves.</summary>
    public bool IsActive(double now, CursorChoreography choreography) =>
        mark is not null || choreography.RippleIsActive(now - clickStartedAt) || clickRings.Any(ring => ring.Opacity > 0);

    public void Update(double now, CursorChoreography choreography, Action<UIElement, double, double> place)
    {
        UpdateMark(now, choreography, place);
        UpdateClick(now, choreography, place);
    }

    private void UpdateMark(double now, CursorChoreography choreography, Action<UIElement, double, double> place)
    {
        if (mark is null) return;
        var fade = 1.0;
        var leaving = 0.0;
        if (hiddenAt > shownAt)
        {
            leaving = CursorChoreography.EaseInOut((now - hiddenAt) / FadeSeconds);
            fade = 1 - leaving;
            if (fade <= 0.001)
            {
                ClearMarks();
                return;
            }
        }
        // Leaving, a mark widens a little as it fades (none under reduced motion).
        var widen = choreography.FrameFocusScale == 1 ? 1 : 1 + LeaveGrowth * leaving;
        var elapsed = now - shownAt;
        switch (mark)
        {
            case TargetMark.Frame:
            {
                var traced = choreography.FrameProgress(elapsed);
                Trace(frameLine, FrameThickness, traced, framePerimeter);
                Trace(frameSoft, FrameSoftThickness, traced, framePerimeter);
                var focus = choreography.FrameFocus(elapsed) * widen;
                if (frameScale.ScaleX != focus) frameScale.ScaleX = frameScale.ScaleY = focus;
                frameLine.Opacity = emphasis * fade;
                frameSoft.Opacity = emphasis * fade * choreography.FrameGlow(elapsed);
                // The fill comes in softly as the line closes.
                frameFill.Opacity = emphasis * fade * CursorChoreography.EaseInOut((elapsed - 0.8 * choreography.FrameDrawSeconds) / FillSeconds);
                foreach (var element in new UIElement[] { frameLine, frameSoft, frameFill }) place(element, frameRect.X, frameRect.Y);
                PlaceHeads(traced, focus, emphasis * fade, place);
                break;
            }
            case TargetMark.Zone:
            {
                var appear = choreography.ZoneTurnSeconds <= 0 ? 1 : CursorChoreography.EaseOut(elapsed / ZoneAppearSeconds);
                zoneRotation.Angle = choreography.ZoneTurnSeconds > 0 ? now % choreography.ZoneTurnSeconds / choreography.ZoneTurnSeconds * 360 : 0;
                zoneRing.Opacity = 0.9 * appear * fade;
                zoneFill.Opacity = appear * fade;
                var radius = zoneRadius * (0.88 + 0.12 * appear) * widen;
                var diameter = 2 * radius;
                if (zoneRing.Width != diameter)
                {
                    zoneRing.Width = zoneRing.Height = zoneFill.Width = zoneFill.Height = diameter;
                    zoneRotation.CenterX = zoneRotation.CenterY = radius;
                }
                place(zoneFill, center.X - radius, center.Y - radius);
                place(zoneRing, center.X - radius, center.Y - radius);
                break;
            }
            case TargetMark.Point:
            {
                // Drawn round the tip from the top, both ways, while it settles from 80 % of its size.
                var progress = choreography.PointMarkSeconds <= 0 ? 1 : Math.Clamp(elapsed / choreography.PointMarkSeconds, 0, 1);
                Trace(pointRing, PointThickness, CursorChoreography.EaseInOut(progress), 2 * Math.PI * PointRadius);
                var size = (0.8 + 0.2 * CursorChoreography.EaseOut(progress)) * widen;
                if (pointScale.ScaleX != size) pointScale.ScaleX = pointScale.ScaleY = size;
                // Brightest while drawn, then rests at 65 %.
                pointRing.Opacity = emphasis * fade * (0.65 + 0.25 * Math.Sin(Math.PI * progress));
                place(pointRing, center.X - PointRadius, center.Y - PointRadius);
                break;
            }
        }
    }

    /// <summary>Shows <paramref name="share"/> of a closed outline: a dash centred on its start, growing both ways round
    /// it; the whole line once complete.</summary>
    private static void Trace(Path line, double thickness, double share, double perimeter)
    {
        if (share >= 0.999 || perimeter <= 0)
        {
            if (line.StrokeDashArray is { Count: > 0 }) { line.StrokeDashArray = null; line.StrokeDashOffset = 0; }
            return;
        }
        var drawn = Math.Max(share, 0.0001) * perimeter / thickness;
        var gap = perimeter / thickness - drawn;
        // One dash collection per line, updated in place, rather than a new one every frame.
        if (line.StrokeDashArray is { Count: 2, IsFrozen: false } dashes)
        {
            dashes[0] = drawn;
            dashes[1] = gap;
        }
        else
        {
            line.StrokeDashArray = new DoubleCollection { drawn, gap };
        }
        line.StrokeDashOffset = drawn / 2;
    }

    /// <summary>The pen's two heads at the growing ends of the frame, brightest mid-trace, gone once it closes.</summary>
    private void PlaceHeads(double traced, double focus, double opacity, Action<UIElement, double, double> place)
    {
        var strength = highContrast || frameFlat is null || traced <= 0 || traced >= 0.999 ? 0 : opacity * Math.Sin(Math.PI * traced);
        for (var index = 0; index < frameHeads.Length; index++)
        {
            var head = frameHeads[index];
            if (strength <= 0.001)
            {
                if (head.Opacity != 0) head.Opacity = 0;
                continue;
            }
            var fraction = index == 0 ? traced / 2 : 1 - traced / 2;
            frameFlat!.GetPointAtFractionLength(fraction, out var point, out _);
            // The same focus scale as the line, round the frame's centre.
            var x = frameScale.CenterX + (point.X - frameScale.CenterX) * focus;
            var y = frameScale.CenterY + (point.Y - frameScale.CenterY) * focus;
            head.Opacity = strength;
            place(head, frameRect.X + x - HeadRadius, frameRect.Y + y - HeadRadius);
        }
    }

    /// <summary>A circle of <paramref name="radius"/> in a 2r square, starting at its top and running clockwise.</summary>
    private static Geometry Circle(double radius)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(radius, 0), isFilled: false, isClosed: true);
            context.ArcTo(new Point(radius, 2 * radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, true);
            context.ArcTo(new Point(radius, 0), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, true);
        }
        geometry.Freeze();
        return geometry;
    }

    private void UpdateClick(double now, CursorChoreography choreography, Action<UIElement, double, double> place)
    {
        var elapsed = now - clickStartedAt;
        for (var index = 0; index < clickRings.Length; index++)
        {
            var ring = clickRings[index];
            if (choreography.RippleRing(index, elapsed) is not { } state)
            {
                if (ring.Opacity != 0) ring.Opacity = 0;
                continue;
            }
            clickScales[index].ScaleX = state.Scale;
            clickScales[index].ScaleY = state.Scale;
            ring.Opacity = state.Opacity;
            place(ring, clickCenter.X - ClickRadius, clickCenter.Y - ClickRadius);
        }
    }

    /// <summary>A rounded rectangle (radius up to 8) as one closed figure that starts at the point of its outline nearest
    /// <paramref name="from"/> and runs clockwise, with its length.</summary>
    internal static (Geometry Outline, double Perimeter) RoundedFrame(Rect rect, Point from)
    {
        var radius = Math.Min(FrameMaxRadius, Math.Min(rect.Width, rect.Height) / 2);
        var (left, top, right, bottom) = (rect.Left, rect.Top, rect.Right, rect.Bottom);
        // The four straight edges, clockwise, each from its start to its end; a corner arc joins one to the next.
        var edges = new (Point Start, Point End)[]
        {
            (new Point(left + radius, top), new Point(right - radius, top)),
            (new Point(right, top + radius), new Point(right, bottom - radius)),
            (new Point(right - radius, bottom), new Point(left + radius, bottom)),
            (new Point(left, bottom - radius), new Point(left, top + radius)),
        };
        // The nearest point on the straight edges.
        var bestEdge = 0;
        var bestPoint = edges[0].Start;
        var bestDistance = double.MaxValue;
        for (var index = 0; index < edges.Length; index++)
        {
            var (start, end) = edges[index];
            var along = end - start;
            var lengthSquared = along.LengthSquared;
            var t = lengthSquared <= 0 ? 0 : Math.Clamp(Vector.Multiply(from - start, along) / lengthSquared, 0, 1);
            var candidate = start + along * t;
            var distance = (from - candidate).LengthSquared;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestEdge = index;
                bestPoint = candidate;
            }
        }

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(bestPoint, isFilled: true, isClosed: true);
            for (var step = 0; step < 4; step++)
            {
                var index = (bestEdge + step) % 4;
                var next = edges[(index + 1) % 4];
                context.LineTo(edges[index].End, true, true);
                if (radius > 0) context.ArcTo(next.Start, new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, true);
            }
            context.LineTo(bestPoint, true, true);
        }
        geometry.Freeze();
        var perimeter = 2 * Math.Max(rect.Width - 2 * radius, 0) + 2 * Math.Max(rect.Height - 2 * radius, 0) + 2 * Math.PI * radius;
        return (geometry, perimeter);
    }
}
