//
//  TargetHighlight.cs
//  PleyCompanion 0.13.0-beta.2
//
//  What the cursor shows on its target, as TargetPresentation decides, never more precise than it
//  was told:
//    - an element whose rectangle is known: a frame traced round it, growing both ways from the
//      point nearest the tip and closing on the far side (0.45 s, eased), a thin line over a soft
//      wider one, then a faint fill;
//    - a bare point: a small ring that settles round the tip;
//    - an estimate: a dashed zone of the estimate's size, turning slowly, with a faint fill;
//    - a demonstrated click: two rings growing from the tip, one after the other.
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
    private const double ClickRadius = 17;
    private const double FadeSeconds = 0.3;
    private const double AppearSeconds = 0.3;

    private readonly Path frameFill;
    private readonly Path frameSoft;
    private readonly Path frameLine;
    private readonly Ellipse zoneFill;
    private readonly Ellipse zoneRing;
    private readonly RotateTransform zoneRotation = new();
    private readonly Ellipse pointRing;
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
        frameFill = new Path { IsHitTestVisible = false, Opacity = 0 };
        frameSoft = MakeLine(FrameSoftThickness);
        frameLine = MakeLine(FrameThickness);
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
        pointRing = new Ellipse { StrokeThickness = 1.5, IsHitTestVisible = false, Opacity = 0 };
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
    public IEnumerable<UIElement> UnderElements => new UIElement[] { frameFill, zoneFill, frameSoft, frameLine, zoneRing, pointRing };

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
        pointRing.Fill = highContrast ? null : DS.Brush(glowColor, 0.1);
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
        if (hiddenAt > shownAt)
        {
            fade = 1 - CursorChoreography.EaseInOut((now - hiddenAt) / FadeSeconds);
            if (fade <= 0.001)
            {
                ClearMarks();
                return;
            }
        }
        var elapsed = now - shownAt;
        switch (mark)
        {
            case TargetMark.Frame:
            {
                var traced = choreography.FrameProgress(elapsed);
                Trace(frameLine, FrameThickness, traced);
                Trace(frameSoft, FrameSoftThickness, traced);
                frameLine.Opacity = emphasis * fade;
                frameSoft.Opacity = emphasis * fade;
                // The fill comes once the line has closed.
                frameFill.Opacity = emphasis * fade * Math.Clamp((traced - 0.6) / 0.4, 0, 1);
                foreach (var element in new UIElement[] { frameLine, frameSoft, frameFill }) place(element, frameRect.X, frameRect.Y);
                break;
            }
            case TargetMark.Zone:
            {
                var appear = choreography.ZoneTurnSeconds <= 0 ? 1 : CursorChoreography.EaseOut(elapsed / AppearSeconds);
                zoneRotation.Angle = choreography.ZoneTurnSeconds > 0 ? now % choreography.ZoneTurnSeconds / choreography.ZoneTurnSeconds * 360 : 0;
                zoneRing.Opacity = 0.9 * appear * fade;
                zoneFill.Opacity = appear * fade;
                var radius = zoneRadius * (0.9 + 0.1 * appear);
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
                var settle = choreography.PointMarkSeconds <= 0 ? 1 : CursorChoreography.EaseOut(elapsed / choreography.PointMarkSeconds);
                var radius = PointRadius * (0.45 + 0.55 * settle);
                var diameter = Math.Round(2 * radius * 4) / 4;
                if (pointRing.Width != diameter) pointRing.Width = pointRing.Height = diameter;
                // Fades in quickly, brightest early, then rests at 60 %.
                pointRing.Opacity = emphasis * fade * (0.6 + 0.3 * (1 - settle)) * Math.Min(1, settle * 4);
                place(pointRing, center.X - diameter / 2, center.Y - diameter / 2);
                break;
            }
        }
    }

    /// <summary>Shows <paramref name="share"/> of the frame: a dash centred on its start (the point nearest the tip),
    /// growing both ways round the outline; the whole line once complete.</summary>
    private void Trace(Path line, double thickness, double share)
    {
        if (share >= 0.999 || framePerimeter <= 0)
        {
            if (line.StrokeDashArray is { Count: > 0 }) { line.StrokeDashArray = null; line.StrokeDashOffset = 0; }
            return;
        }
        var drawn = Math.Max(share, 0.0001) * framePerimeter / thickness;
        var gap = framePerimeter / thickness - drawn;
        line.StrokeDashArray = new DoubleCollection { drawn, gap };
        line.StrokeDashOffset = drawn / 2;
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
