//
//  IslandEclatMark.cs
//  PleyCompanion 0.13.1
//
//  The Éclat cursor's arrowhead in small, as the island's mark (it replaces the inherited red
//  triangle): the same rounded shape as PleyCursorView, filled light to deep violet, with a thin
//  graphite outline. While Pley thinks, two violet dots orbit it, the cursor's vocabulary; with
//  reduced motion they stay put. Under high contrast it is the system highlight colour, no glow.
//  Drawn only from Tick (the island calls it per frame while the mark is visible).
//

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using OpenClicky.Windows.Overlay;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Island;

internal sealed class IslandEclatMark : Canvas
{
    /// <summary>The arrow's own drawing is 19 DIPs across (PleyCursorView); the mark scales it.</summary>
    private const double ArrowSize = 19;
    private readonly double size;
    private readonly Func<bool> reducesMotion;
    private readonly Ellipse[] orbit = new Ellipse[2];
    private bool isThinking;

    public IslandEclatMark(double size = 12, Func<bool>? reducesMotion = null)
    {
        this.size = size;
        this.reducesMotion = reducesMotion ?? (() => false);
        Width = size;
        Height = size;
        IsHitTestVisible = false;
        var highContrast = PleyIslandPalette.HighContrast;
        var scale = size / ArrowSize;
        Brush fill;
        if (highContrast) fill = SystemColors.HighlightBrush;
        else
        {
            var gradient = new LinearGradientBrush(PleyCursorPalette.Light, PleyCursorPalette.Deep, new Point(0, 0), new Point(1, 1));
            gradient.Freeze();
            fill = gradient;
        }
        var arrow = new Path
        {
            Data = PleyCursorView.ArrowGeometry(),
            Fill = fill,
            Stroke = highContrast ? SystemColors.WindowTextBrush : DS.Brush(PleyIslandPalette.Surface),
            StrokeThickness = 1.2 / scale,
            RenderTransform = new ScaleTransform(scale, scale),
        };
        Children.Add(arrow);
        for (var index = 0; index < orbit.Length; index++)
        {
            orbit[index] = new Ellipse
            {
                Width = 3,
                Height = 3,
                Fill = highContrast ? SystemColors.HighlightBrush : DS.Brush(PleyIslandPalette.Accent),
                Visibility = Visibility.Collapsed,
            };
            Children.Add(orbit[index]);
        }
        System.Windows.Automation.AutomationProperties.SetName(this, "Pley");
    }

    /// <summary>Thinking: the two dots orbit the mark.</summary>
    public bool IsThinking
    {
        get => isThinking;
        set
        {
            isThinking = value;
            foreach (var dot in orbit) dot.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            Tick();
        }
    }

    /// <summary>Whether the mark draws something new each frame (only the orbit moves).</summary>
    public bool IsAnimating => isThinking && !reducesMotion();

    public void Tick()
    {
        if (!isThinking) return;
        var center = new Point(size * 0.42, size * 0.42);
        var radius = size * 0.62;
        // Reduced motion: the dots stay at fixed places.
        var turn = reducesMotion() ? 0.15 : MotionClock.Now / 1.2 % 1;
        for (var index = 0; index < orbit.Length; index++)
        {
            var angle = (turn + index * 0.5) * 2 * Math.PI;
            SetLeft(orbit[index], center.X + Math.Cos(angle) * radius - 1.5);
            SetTop(orbit[index], center.Y + Math.Sin(angle) * radius - 1.5);
        }
    }
}
