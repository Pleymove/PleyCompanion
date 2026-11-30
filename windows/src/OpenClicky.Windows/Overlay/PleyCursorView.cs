//
//  PleyCursorView.cs
//  PleyCompanion 0.13.0
//
//  The Éclat: an original Pley pointer. A notched dart (tip up, so the overlay's -35° rest turn
//  makes it lean like a Windows cursor) in a 22-DIP box, filled with a light-to-deep violet
//  gradient, with a 1.5 px graphite outline for light backgrounds, a white hairline at 35 % for dark
//  ones, a soft glow, and a four-pointed sparkle in the notch. Around it, drawn only when asked: the
//  listening halo, the thinking orbit and the amber "not found" dot. High contrast draws it in the
//  system colours without glow. Nothing here runs a clock: the overlay sets each value per frame,
//  only while something moves.
//

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Overlay;

public sealed class PleyCursorView : Canvas, ICursorRenderer
{
    /// <summary>The view's square: room for the halo (radius 22) and the orbit around the 22-DIP arrow.</summary>
    public const double HostSize = 64;
    public const double ArrowSize = 22;
    private const double Center = HostSize / 2;
    private const double GlowBaseOpacity = 0.35;
    private const double GlowBlurRadius = 12;

    private readonly Canvas arrow = new() { Width = ArrowSize, Height = ArrowSize };
    private readonly Path hairline;
    private readonly Path body;
    private readonly Path sparkle;
    private readonly ScaleTransform sparkleScale = new(1, 1);
    private readonly Ellipse halo;
    private readonly Ellipse[] orbitDots = new Ellipse[3];
    private readonly Ellipse warningDot;
    private readonly DropShadowEffect glow;
    private readonly ScaleTransform scale = new(1, 1);
    private readonly ScaleTransform stretch = new(1, 1);
    private readonly RotateTransform rotation = new(-35);
    private bool highContrast;
    private double flightScale = 1;
    private double glowLevel;

    public PleyCursorView()
    {
        Width = HostSize;
        Height = HostSize;
        IsHitTestVisible = false;

        halo = new Ellipse { Opacity = 0 };
        Children.Add(halo);

        for (var index = 0; index < orbitDots.Length; index++)
        {
            orbitDots[index] = new Ellipse { Width = 4, Height = 4, Opacity = 0 };
            Children.Add(orbitDots[index]);
        }

        var geometry = DartGeometry();
        hairline = new Path { Data = geometry, StrokeThickness = 3.5, StrokeLineJoin = PenLineJoin.Round };
        body = new Path { Data = geometry, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
        glow = new DropShadowEffect { ShadowDepth = 0, BlurRadius = GlowBlurRadius, Opacity = GlowBaseOpacity, RenderingBias = RenderingBias.Performance };
        sparkle = new Path
        {
            Data = SparkleGeometry(new Point(ArrowSize / 2, 18.4), 2.6),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = sparkleScale,
            Opacity = 0.55,
        };
        arrow.Children.Add(hairline);
        arrow.Children.Add(body);
        arrow.Children.Add(sparkle);
        arrow.RenderTransformOrigin = new Point(0.5, 0.5);
        var transforms = new TransformGroup();
        // Stretch along the tip's axis first, then the uniform scale, then the turn.
        transforms.Children.Add(stretch);
        transforms.Children.Add(scale);
        transforms.Children.Add(rotation);
        arrow.RenderTransform = transforms;
        SetLeft(arrow, Center - ArrowSize / 2);
        SetTop(arrow, Center - ArrowSize / 2);
        Children.Add(arrow);

        warningDot = new Ellipse { Width = 7, Height = 7, Opacity = 0, Fill = DS.Brush(PleyCursorPalette.Warn), Stroke = DS.Brush(PleyCursorPalette.Outline), StrokeThickness = 1 };
        SetLeft(warningDot, Center + 7);
        SetTop(warningDot, Center - 15);
        Children.Add(warningDot);

        ApplyColors(PleyCursorPalette.Glow, highContrast: false);
    }

    public FrameworkElement Visual => this;

    public double RotationDegrees
    {
        get => rotation.Angle;
        set => rotation.Angle = value;
    }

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

    /// <summary>Stretch along the direction of travel (1 = none): longer along the tip, a little narrower across.</summary>
    public double Stretch
    {
        set
        {
            var along = Math.Max(value, 0.5);
            var across = 1 - (along - 1) * 0.5;
            if (stretch.ScaleY == along && stretch.ScaleX == across) return;
            stretch.ScaleY = along;
            stretch.ScaleX = across;
        }
    }

    /// <summary>The arrow alone (80 % while thinking).</summary>
    public double ArrowOpacity
    {
        set { if (arrow.Opacity != value) arrow.Opacity = value; }
    }

    /// <summary>0…1 extra glow (the speaking pulse); 0 is the resting glow.</summary>
    public double GlowLevel
    {
        set
        {
            if (glowLevel == value) return;
            glowLevel = value;
            if (highContrast) return;
            glow.Opacity = Math.Clamp(GlowBaseOpacity + 0.45 * value, 0, 1);
            glow.BlurRadius = GlowBlurRadius + 8 * value;
        }
    }

    /// <summary>The listening halo, centred on the arrow; opacity 0 hides it.</summary>
    public void SetHalo(double radius, double opacity)
    {
        if (opacity <= 0.001)
        {
            if (halo.Opacity != 0) halo.Opacity = 0;
            return;
        }
        var diameter = Math.Round(radius * 2 * 2) / 2;
        if (halo.Width != diameter)
        {
            halo.Width = diameter;
            halo.Height = diameter;
            SetLeft(halo, Center - diameter / 2);
            SetTop(halo, Center - diameter / 2);
        }
        halo.Opacity = opacity;
    }

    /// <summary>The thinking orbit: two dots turning at <paramref name="angleRadians"/>, or, when <paramref name="litIndex"/>
    /// is 0…2 (reduced motion), three still dots lit in turn. Opacity 0 hides it.</summary>
    public void SetOrbit(double opacity, double angleRadians, double radius, int litIndex = -1)
    {
        if (opacity <= 0.001)
        {
            foreach (var dot in orbitDots) if (dot.Opacity != 0) dot.Opacity = 0;
            return;
        }
        if (litIndex < 0)
        {
            for (var index = 0; index < orbitDots.Length; index++)
            {
                if (index >= 2) { orbitDots[index].Opacity = 0; continue; }
                var angle = angleRadians + index * Math.PI;
                SetLeft(orbitDots[index], Center + radius * Math.Cos(angle) - 2);
                SetTop(orbitDots[index], Center + radius * Math.Sin(angle) - 2);
                orbitDots[index].Opacity = opacity;
            }
            return;
        }
        for (var index = 0; index < orbitDots.Length; index++)
        {
            // Three dots under the arrow, the lit one full, the others faint.
            SetLeft(orbitDots[index], Center - 8 + index * 6);
            SetTop(orbitDots[index], Center + radius - 2);
            orbitDots[index].Opacity = opacity * (index == litIndex ? 1 : 0.3);
        }
    }

    /// <summary>The sparkle in the notch: 0 at rest (faint), 1 at the height of a twinkle.</summary>
    public double SparkleLevel
    {
        set
        {
            var level = Math.Clamp(value, 0, 1);
            var opacity = 0.55 + 0.45 * level;
            if (sparkle.Opacity == opacity) return;
            sparkle.Opacity = opacity;
            sparkleScale.ScaleX = 1 + 0.4 * level;
            sparkleScale.ScaleY = 1 + 0.4 * level;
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
            hairline.Stroke = SystemColors.WindowBrush;
            sparkle.Fill = SystemColors.HighlightTextBrush;
            body.Effect = null;
            halo.Fill = null;
            halo.Stroke = SystemColors.HighlightBrush;
            halo.StrokeThickness = 2;
            foreach (var dot in orbitDots) dot.Fill = SystemColors.HighlightBrush;
            return;
        }
        var (light, deep, glowColor) = PleyCursorPalette.GradientFor(picked);
        var gradient = new LinearGradientBrush(light, deep, new Point(0.5, 0), new Point(0.5, 1));
        gradient.Freeze();
        body.Fill = gradient;
        body.Stroke = DS.Brush(PleyCursorPalette.Outline);
        hairline.Stroke = DS.Brush(Colors.White, 0.35);
        sparkle.Fill = DS.Brush(light);
        glow.Color = glowColor;
        glow.Opacity = GlowBaseOpacity;
        glow.BlurRadius = GlowBlurRadius;
        glowLevel = 0;
        body.Effect = glow;
        var haloBrush = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, glowColor.R, glowColor.G, glowColor.B), 0.45),
                new GradientStop(Color.FromArgb(150, glowColor.R, glowColor.G, glowColor.B), 0.8),
                new GradientStop(Color.FromArgb(0, glowColor.R, glowColor.G, glowColor.B), 1.0),
            },
        };
        haloBrush.Freeze();
        halo.Fill = haloBrush;
        halo.Stroke = null;
        var dotBrush = DS.Brush(glowColor);
        foreach (var dot in orbitDots) dot.Fill = dotBrush;
    }

    /// <summary>The notched dart in its 22-DIP box: tip (11, 1.5), wings (3, 20) and (19, 20), notch (11, 15.5).</summary>
    public static Geometry DartGeometry()
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(11, 1.5), isFilled: true, isClosed: true);
            context.LineTo(new Point(19, 20), true, true);
            context.LineTo(new Point(11, 15.5), true, true);
            context.LineTo(new Point(3, 20), true, true);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>A four-pointed sparkle of <paramref name="radius"/> round <paramref name="center"/>.</summary>
    public static Geometry SparkleGeometry(Point center, double radius)
    {
        var inner = radius * 0.3;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(center.X, center.Y - radius), true, true);
            context.LineTo(new Point(center.X + inner, center.Y - inner), true, true);
            context.LineTo(new Point(center.X + radius, center.Y), true, true);
            context.LineTo(new Point(center.X + inner, center.Y + inner), true, true);
            context.LineTo(new Point(center.X, center.Y + radius), true, true);
            context.LineTo(new Point(center.X - inner, center.Y + inner), true, true);
            context.LineTo(new Point(center.X - radius, center.Y), true, true);
            context.LineTo(new Point(center.X - inner, center.Y - inner), true, true);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>The arrow alone (no glow, no sparkle) as a frozen bitmap at <paramref name="scale"/>, for the trail's
    /// echoes: drawn once, so the trail costs no effect per frame.</summary>
    public static BitmapSource RenderEcho(Color picked, double scale)
    {
        var (_, deep, glowColor) = PleyCursorPalette.GradientFor(picked);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var fill = new LinearGradientBrush(Color.FromArgb(255, glowColor.R, glowColor.G, glowColor.B), deep, new Point(0.5, 0), new Point(0.5, 1));
            fill.Freeze();
            context.DrawGeometry(fill, null, DartGeometry());
        }
        var pixels = (int)Math.Ceiling(ArrowSize * scale);
        var bitmap = new RenderTargetBitmap(pixels, pixels, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
