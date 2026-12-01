//
//  CursorTrail.cs
//  PleyCompanion 0.13.0-beta.2
//
//  The Éclat's streak in flight: a thin violet line along the last 0.14 s of the path, coming out of
//  the arrow's notch and fading to nothing at its tail, with a wider, fainter line under it for
//  softness. beta.1 drew five separate copies of the arrow, which read as ghosts rather than motion;
//  one continuous line follows the curve and, after landing, shrinks into the arrow. Two paths and a
//  gradient, no effect; off with reduced motion and high contrast.
//

using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Windows.Overlay;

internal sealed class CursorTrail
{
    private const int SampleCapacity = 64;
    private const double CoreThickness = 2.2;
    private const double SoftThickness = 6;
    private const double SoftShare = 0.32;

    private readonly Path core;
    private readonly Path soft;
    private readonly LinearGradientBrush coreBrush;
    private readonly LinearGradientBrush softBrush;
    private readonly GradientStop coreHead;
    private readonly GradientStop softHead;
    private readonly (double Time, Point Position)[] samples = new (double, Point)[SampleCapacity];
    private int sampleCount;
    private int newestSample = -1;
    private bool isVisible;
    private Color color = Theme.PleyCursorPalette.Glow;

    public CursorTrail()
    {
        (coreBrush, coreHead) = MakeBrush();
        (softBrush, softHead) = MakeBrush();
        core = MakePath(coreBrush, CoreThickness);
        soft = MakePath(softBrush, SoftThickness);
    }

    private (LinearGradientBrush Brush, GradientStop Head) MakeBrush()
    {
        var head = new GradientStop(color, 1);
        var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 0));
        brush.GradientStops.Add(head);
        return (brush, head);
    }

    private static Path MakePath(Brush brush, double thickness) => new()
    {
        Stroke = brush,
        StrokeThickness = thickness,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
        IsHitTestVisible = false,
        Opacity = 0,
    };

    /// <summary>The soft line under the core line.</summary>
    public IReadOnlyList<UIElement> Elements => [soft, core];

    /// <summary>Whether the streak is on screen (the overlay keeps drawing until it has shrunk into the arrow).</summary>
    public bool IsVisible => isVisible;

    public void SetColor(Color value)
    {
        color = value;
        foreach (var brush in new[] { coreBrush, softBrush })
        {
            brush.GradientStops[0].Color = Color.FromArgb(0, value.R, value.G, value.B);
            brush.GradientStops[1].Color = value;
        }
    }

    /// <summary>Where the arrow's notch was at <paramref name="time"/> (monitor DIPs).</summary>
    public void Record(double time, Point notch)
    {
        newestSample = (newestSample + 1) % SampleCapacity;
        samples[newestSample] = (time, notch);
        sampleCount = Math.Min(sampleCount + 1, SampleCapacity);
    }

    public void Clear()
    {
        if (sampleCount == 0 && !isVisible) return;
        sampleCount = 0;
        newestSample = -1;
        Hide();
    }

    public void Hide()
    {
        if (!isVisible) return;
        isVisible = false;
        core.Opacity = 0;
        soft.Opacity = 0;
    }

    /// <summary>Draws the line through the samples of the last StreakSeconds, from <paramref name="head"/> (the notch
    /// now) back; it fades toward its tail. Hidden once it is shorter than a couple of DIPs.</summary>
    public void Update(double now, Point head, CursorChoreography choreography, double opacity, Action<UIElement, double, double> place)
    {
        if (choreography.StreakSeconds <= 0 || sampleCount == 0 || opacity <= 0.001)
        {
            Hide();
            return;
        }
        var oldest = now - choreography.StreakSeconds;
        var points = new List<Point>(sampleCount + 1) { head };
        var length = 0.0;
        for (var offset = 0; offset < sampleCount; offset++)
        {
            var sample = samples[(newestSample - offset + SampleCapacity) % SampleCapacity];
            if (sample.Time < oldest) break;
            var last = points[^1];
            var step = (sample.Position - last).Length;
            if (step < 0.5) continue;
            length += step;
            points.Add(sample.Position);
        }
        if (points.Count < 2 || length < 3)
        {
            Hide();
            return;
        }

        // Geometry relative to the head, placed at the head: following the viewport costs a placement, not a rebuild.
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(0, 0), false, false);
            for (var index = 1; index < points.Count; index++) context.LineTo((Point)(points[index] - head), true, true);
        }
        geometry.Freeze();
        var tail = (Point)(points[^1] - head);
        foreach (var brush in new[] { coreBrush, softBrush })
        {
            brush.StartPoint = tail;
            brush.EndPoint = new Point(0, 0);
        }
        core.Data = geometry;
        soft.Data = geometry;
        // Shorter streaks (landing, slow hops) are fainter, so the line never ends abruptly.
        var strength = choreography.StreakOpacity * opacity * Math.Clamp(length / 40, 0, 1);
        core.Opacity = strength;
        soft.Opacity = strength * SoftShare;
        place(core, head.X, head.Y);
        place(soft, head.X, head.Y);
        isVisible = true;
    }
}
