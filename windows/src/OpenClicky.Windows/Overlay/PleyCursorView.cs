//
//  PleyCursorView.cs
//  PleyCompanion 0.13.0-beta.2
//
//  The Éclat, drawn as in the 30 November mock-up (docs/etudes/curseur-anime.md, the page Pierre
//  approved): a rounded arrowhead whose tip points up and to the left like a Windows pointer, 19
//  DIPs across, corners rounded 2.4 (1.2 in the notch), filled with a light-to-deep violet gradient,
//  a 1.5 graphite outline for light backgrounds, a thin white hairline at 35 % just outside it for
//  dark ones, and a soft violet glow. A four-pointed sparkle sits behind the notch and only shows
//  when it twinkles. Around it, drawn only when asked: the listening rings, the thinking orbit and
//  the amber "not found" dot. High contrast draws it in the system colours without glow.
//
//  The tip is the view's anchor: it sits at the centre of the host square, and the turn and the
//  scale happen round it, so the tip stays exactly on what it points at. Nothing here runs a clock:
//  the overlay sets each value per frame, only while something moves.
//

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using OpenClicky.Core.Pointing;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Overlay;

public sealed class PleyCursorView : Canvas, ICursorRenderer
{
    /// <summary>The host square, the tip at its centre: room for the listening rings (radius up to 27 round the arrow's
    /// middle), the orbit and the glow.</summary>
    public const double HostSize = 88;
    /// <summary>Where the tip sits in the host square.</summary>
    public const double Tip = HostSize / 2;
    /// <summary>The arrow's middle, from the tip (the rings and the orbit turn round it).</summary>
    public static readonly Vector BodyCenter = new(8, 8);
    /// <summary>The arrow's notch, from the tip, at rest: where the flight's streak comes out.</summary>
    public static readonly Vector Notch = new(9.8, 9.8);
    /// <summary>The rest turn: the shape already leans like a pointer, so it is drawn as it is.</summary>
    public const double RestRotation = 0;

    private const double GlowRestOpacity = 0.42;
    private const double GlowRestBlur = 9;
    private const double SparkleRadius = 5;

    private static readonly Point[] Corners = [new(0, 0), new(19, 8.5), new(9.8, 9.8), new(8.5, 19)];
    private static readonly double[] CornerRadii = [2.4, 2.4, 1.2, 2.4];
    private static readonly Point SparkleCenter = new(15.5, 15.5);

    private readonly Canvas arrow = new() { Width = 0, Height = 0 };
    private readonly Path hairline;
    private readonly Path body;
    private readonly Path sparkle;
    private readonly ScaleTransform sparkleScale = new(1, 1, SparkleCenter.X, SparkleCenter.Y);
    private readonly Ellipse haloInner;
    private readonly Ellipse haloOuter;
    private readonly Ellipse[] orbitDots = new Ellipse[3];
    private readonly Ellipse warningDot;
    private readonly DropShadowEffect glow;
    private readonly ScaleTransform scale = new(1, 1, 0, 0);
    private readonly RotateTransform rotation = new(RestRotation, 0, 0);
    private bool highContrast;
    private double flightScale = 1;
    private double glowLevel;

    public PleyCursorView()
    {
        Width = HostSize;
        Height = HostSize;
        IsHitTestVisible = false;

        haloOuter = new Ellipse { Opacity = 0, StrokeThickness = 2 };
        haloInner = new Ellipse { Opacity = 0, StrokeThickness = 2 };
        Children.Add(haloOuter);
        Children.Add(haloInner);

        for (var index = 0; index < orbitDots.Length; index++)
        {
            orbitDots[index] = new Ellipse { Width = 5.2, Height = 5.2, Opacity = 0 };
            Children.Add(orbitDots[index]);
        }

        var shape = ArrowGeometry();
        var outline = shape.Clone();
        var outward = new TransformGroup();
        outward.Children.Add(new TranslateTransform(-1.1, -1.1));
        outward.Children.Add(new ScaleTransform(1.12, 1.12));
        outline.Transform = outward;
        outline.Freeze();
        glow = new DropShadowEffect { ShadowDepth = 0, BlurRadius = GlowRestBlur, Opacity = GlowRestOpacity, RenderingBias = RenderingBias.Performance };
        body = new Path { Data = shape, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
        hairline = new Path { Data = outline, StrokeThickness = 0.9, StrokeLineJoin = PenLineJoin.Round };
        sparkle = new Path { Data = SparkleGeometry(SparkleCenter, SparkleRadius), RenderTransform = sparkleScale, Opacity = 0 };
        arrow.Children.Add(body);
        arrow.Children.Add(hairline);
        arrow.Children.Add(sparkle);
        var transforms = new TransformGroup();
        transforms.Children.Add(scale);
        transforms.Children.Add(rotation);
        arrow.RenderTransform = transforms;
        SetLeft(arrow, Tip);
        SetTop(arrow, Tip);
        Children.Add(arrow);

        warningDot = new Ellipse { Width = 8, Height = 8, Opacity = 0, Fill = DS.Brush(PleyCursorPalette.Warn) };
        SetLeft(warningDot, Tip + 20 - 4);
        SetTop(warningDot, Tip + 3 - 4);
        Children.Add(warningDot);

        ApplyColors(PleyCursorPalette.Glow, highContrast: false);
    }

    public FrameworkElement Visual => this;

    /// <summary>The turn round the tip: 0 at rest, the direction of travel + 135° in flight.</summary>
    public double RotationDegrees
    {
        get => rotation.Angle;
        set { if (rotation.Angle != value) rotation.Angle = value; }
    }

    /// <summary>Uniform scale round the tip (the flight's slight swell, the arrival, the breath).</summary>
    public double FlightScale
    {
        get => flightScale;
        set
        {
            if (flightScale == value) return;
            flightScale = value;
            scale.ScaleX = value;
            scale.ScaleY = value;
        }
    }

    /// <summary>The arrow alone (80 % while thinking).</summary>
    public double ArrowOpacity
    {
        set { if (arrow.Opacity != value) arrow.Opacity = value; }
    }

    /// <summary>0…1 extra glow (speaking); 0 is the resting glow.</summary>
    public double GlowLevel
    {
        set
        {
            var level = Math.Clamp(value, 0, 1);
            if (glowLevel == level) return;
            glowLevel = level;
            if (highContrast) return;
            glow.Opacity = GlowRestOpacity + 0.25 * level;
            glow.BlurRadius = GlowRestBlur + 5 * level;
        }
    }

    /// <summary>The listening rings round the arrow's middle: the inner one at <paramref name="radius"/>, a fainter one
    /// 5 DIPs further out. Opacity 0 hides them.</summary>
    public void SetHalo(double radius, double opacity)
    {
        if (opacity <= 0.001)
        {
            if (haloInner.Opacity != 0) haloInner.Opacity = 0;
            if (haloOuter.Opacity != 0) haloOuter.Opacity = 0;
            return;
        }
        PlaceRing(haloInner, radius);
        PlaceRing(haloOuter, radius + 5);
        haloInner.Opacity = opacity;
        haloOuter.Opacity = opacity * 0.4;
    }

    private static void PlaceRing(Ellipse ring, double radius)
    {
        var diameter = Math.Round(radius * 2 * 4) / 4;
        if (ring.Width == diameter) return;
        ring.Width = diameter;
        ring.Height = diameter;
        SetLeft(ring, Tip + BodyCenter.X - diameter / 2);
        SetTop(ring, Tip + BodyCenter.Y - diameter / 2);
    }

    /// <summary>The thinking orbit: two dots turning at <paramref name="angleRadians"/> round the arrow's middle, or,
    /// when <paramref name="litIndex"/> is 0…2 (reduced motion), three still dots under the arrow lit in turn. While they
    /// appear or go (<paramref name="opacity"/> below 1), the turning dots come out of the arrow's middle and go back
    /// into it (CursorChoreography.OrbitReach, 0.13.0-beta.6) instead of only fading in place.</summary>
    public void SetOrbit(double opacity, double angleRadians, double radius, int litIndex = -1)
    {
        if (opacity <= 0.001)
        {
            foreach (var dot in orbitDots) if (dot.Opacity != 0) dot.Opacity = 0;
            return;
        }
        const double half = 2.6;
        if (litIndex < 0)
        {
            var reach = radius * CursorChoreography.OrbitReach(opacity);
            for (var index = 0; index < orbitDots.Length; index++)
            {
                if (index >= 2) { orbitDots[index].Opacity = 0; continue; }
                var angle = angleRadians + index * Math.PI;
                SetLeft(orbitDots[index], Tip + BodyCenter.X + reach * Math.Cos(angle) - half);
                SetTop(orbitDots[index], Tip + BodyCenter.Y + reach * Math.Sin(angle) - half);
                orbitDots[index].Opacity = opacity;
            }
            return;
        }
        for (var index = 0; index < orbitDots.Length; index++)
        {
            SetLeft(orbitDots[index], Tip + 2 + index * 7 - half);
            SetTop(orbitDots[index], Tip + 28 - half);
            orbitDots[index].Opacity = opacity * (index == litIndex ? 1 : 0.3);
        }
    }

    /// <summary>The sparkle behind the notch: hidden at 0, full at the height of a twinkle.</summary>
    public double SparkleLevel
    {
        set
        {
            var level = Math.Clamp(value, 0, 1);
            var opacity = level <= 0.001 ? 0 : 0.5 + 0.5 * level;
            if (sparkle.Opacity == opacity) return;
            sparkle.Opacity = opacity;
            var size = 0.6 + 0.6 * level;
            sparkleScale.ScaleX = size;
            sparkleScale.ScaleY = size;
        }
    }

    /// <summary>The amber dot of "not found".</summary>
    public bool ShowsWarning
    {
        set
        {
            var opacity = value ? 1.0 : 0.0;
            if (warningDot.Opacity != opacity) warningDot.Opacity = opacity;
        }
    }

    /// <summary>Colours from the picked colour (the Pley tokens for violet), or the system's in high contrast.</summary>
    public void ApplyColors(Color picked, bool highContrast)
    {
        this.highContrast = highContrast;
        if (highContrast)
        {
            body.Fill = SystemColors.HighlightBrush;
            body.Stroke = SystemColors.WindowTextBrush;
            body.StrokeThickness = 2;
            hairline.Stroke = null;
            sparkle.Fill = SystemColors.HighlightTextBrush;
            body.Effect = null;
            haloInner.Stroke = SystemColors.HighlightBrush;
            haloOuter.Stroke = SystemColors.HighlightBrush;
            foreach (var dot in orbitDots) dot.Fill = SystemColors.HighlightBrush;
            warningDot.Fill = SystemColors.HighlightBrush;
            return;
        }
        var (light, deep, glowColor) = PleyCursorPalette.GradientFor(picked);
        // The mock-up's gradient runs from the tip (0, 0) to (14, 16): light at the tip, deep at the heel.
        var gradient = new LinearGradientBrush(light, deep, new Point(0, 0), new Point(14.0 / 19, 16.0 / 19));
        gradient.Freeze();
        body.Fill = gradient;
        body.Stroke = DS.Brush(PleyCursorPalette.Outline);
        body.StrokeThickness = 1.5;
        hairline.Stroke = DS.Brush(Colors.White, 0.35);
        sparkle.Fill = DS.Brush(PleyCursorPalette.SparkleFill);
        glow.Color = glowColor;
        glow.Opacity = GlowRestOpacity;
        glow.BlurRadius = GlowRestBlur;
        glowLevel = 0;
        body.Effect = glow;
        var ringBrush = DS.Brush(glowColor);
        haloInner.Stroke = ringBrush;
        haloOuter.Stroke = ringBrush;
        foreach (var dot in orbitDots) dot.Fill = ringBrush;
        warningDot.Fill = DS.Brush(PleyCursorPalette.Warn);
    }

    /// <summary>The rounded arrowhead, tip at (0, 0): corners (0, 0), (19, 8.5), the notch (9.8, 9.8) and (8.5, 19),
    /// rounded like the mock-up's canvas arcTo (2.4, the notch 1.2).</summary>
    public static Geometry ArrowGeometry()
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            var count = Corners.Length;
            var first = true;
            for (var index = 0; index < count; index++)
            {
                var previous = Corners[(index + count - 1) % count];
                var corner = Corners[index];
                var next = Corners[(index + 1) % count];
                var toPrevious = previous - corner;
                var toNext = next - corner;
                var inLength = toPrevious.Length;
                var outLength = toNext.Length;
                toPrevious.Normalize();
                toNext.Normalize();
                var angle = Math.Acos(Math.Clamp(toPrevious * toNext, -1, 1));
                var reach = Math.Min(CornerRadii[index] / Math.Tan(angle / 2), Math.Min(inLength, outLength) / 2);
                var radius = reach * Math.Tan(angle / 2);
                var start = corner + toPrevious * reach;
                var end = corner + toNext * reach;
                if (first)
                {
                    context.BeginFigure(start, isFilled: true, isClosed: true);
                    first = false;
                }
                else
                {
                    context.LineTo(start, true, true);
                }
                // Screen coordinates (y down): a positive cross product turns clockwise.
                var incoming = corner - previous;
                var outgoing = next - corner;
                var clockwise = incoming.X * outgoing.Y - incoming.Y * outgoing.X > 0;
                context.ArcTo(end, new Size(radius, radius), 0, false, clockwise ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, true);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>A four-pointed sparkle of <paramref name="radius"/> round <paramref name="center"/>, its waist at 28 %.</summary>
    public static Geometry SparkleGeometry(Point center, double radius)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (var index = 0; index < 4; index++)
            {
                var outer = index * Math.PI / 2;
                var inner = outer + Math.PI / 4;
                var tip = new Point(center.X + Math.Cos(outer) * radius, center.Y + Math.Sin(outer) * radius);
                var waist = new Point(center.X + Math.Cos(inner) * radius * 0.28, center.Y + Math.Sin(inner) * radius * 0.28);
                if (index == 0) context.BeginFigure(tip, true, true);
                else context.LineTo(tip, true, true);
                context.LineTo(waist, true, true);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Where a point of the arrow (from the tip, at rest) is, once turned by <paramref name="degrees"/> and
    /// scaled by <paramref name="scaleFactor"/> round the tip.</summary>
    public static Vector Turned(Vector fromTip, double degrees, double scaleFactor = 1)
    {
        var radians = degrees * Math.PI / 180;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        return new Vector((fromTip.X * cos - fromTip.Y * sin) * scaleFactor, (fromTip.X * sin + fromTip.Y * cos) * scaleFactor);
    }
}
