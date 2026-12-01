//
//  PleyVoiceBars.cs
//  PleyCompanion 0.13.0-beta.4
//
//  The Éclat listening (Pierre, 1 December: "je préférais l'ancienne animation vocale d'OpenClicky,
//  avec les petites barres qui réagissent à la voix"): OpenClicky's five bars, taller in the middle,
//  rising with the microphone, rippling gently in silence, now in the Éclat's violet gradient with
//  its graphite outline and a soft glow. The arrow gives way to them while listening and comes back
//  after. Heights come from CursorChoreography.VoiceBarHeight (tested in Core); reduced motion keeps
//  only the microphone's level; high contrast draws them in the system highlight colour.
//
//  0.13.0-beta.6: while the bars and the arrow swap, the bars rise out of a row of dots and flatten
//  back into it (the presence passed to SetHeights), so the swap reads as one shape changing.
//

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using OpenClicky.Core.Pointing;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Overlay;

public sealed class PleyVoiceBars : Canvas
{
    private const double Margin = 1;
    private readonly Rectangle[] bars = new Rectangle[CursorChoreography.VoiceBarCount];
    private readonly DropShadowEffect glow = new() { ShadowDepth = 0, BlurRadius = 7, Opacity = 0.35, RenderingBias = RenderingBias.Performance };
    private readonly double[] heights = new double[CursorChoreography.VoiceBarCount];

    public PleyVoiceBars()
    {
        Width = CursorChoreography.VoiceBarCount * CursorChoreography.VoiceBarWidth + (CursorChoreography.VoiceBarCount - 1) * CursorChoreography.VoiceBarGap + 2 * Margin;
        Height = CursorChoreography.VoiceBarMinHeight + CursorChoreography.VoiceBarMaxRise + 4 + 2 * Margin;
        IsHitTestVisible = false;
        Opacity = 0;
        for (var index = 0; index < bars.Length; index++)
        {
            bars[index] = new Rectangle
            {
                Width = CursorChoreography.VoiceBarWidth,
                RadiusX = CursorChoreography.VoiceBarWidth / 2,
                RadiusY = CursorChoreography.VoiceBarWidth / 2,
                StrokeThickness = 0.75,
            };
            SetLeft(bars[index], Margin + index * (CursorChoreography.VoiceBarWidth + CursorChoreography.VoiceBarGap));
            Children.Add(bars[index]);
        }
        ApplyColors(PleyCursorPalette.Glow, highContrast: false);
        SetHeights(CursorChoreography.Reduced, 0, 0);
    }

    /// <summary>The bars for a 0…1 microphone level (already eased), <paramref name="seconds"/> into listening.
    /// <paramref name="presence"/> (0.13.0-beta.6, CursorLayers.Bars) flattens them into a row of dots while they give
    /// way to the arrow, and raises them out of it while they take its place.</summary>
    public void SetHeights(CursorChoreography choreography, double level, double seconds, double presence = 1)
    {
        for (var index = 0; index < bars.Length; index++)
        {
            // Quarter-DIP steps: a level that hardly moves redraws nothing.
            var height = Math.Round(choreography.VoiceBarHeight(index, level, seconds, presence) * 4) / 4;
            if (heights[index] == height) continue;
            heights[index] = height;
            bars[index].Height = height;
            SetTop(bars[index], (Height - height) / 2);
        }
    }

    public void ApplyColors(Color picked, bool highContrast)
    {
        if (highContrast)
        {
            foreach (var bar in bars)
            {
                bar.Fill = SystemColors.HighlightBrush;
                bar.Stroke = SystemColors.WindowTextBrush;
            }
            Effect = null;
            return;
        }
        var (light, deep, glowColor) = PleyCursorPalette.GradientFor(picked);
        // Light at the top of each bar, deep at its foot, as the arrow runs light at the tip to deep at the heel.
        var gradient = new LinearGradientBrush(light, deep, 90);
        gradient.Freeze();
        var outline = DS.Brush(PleyCursorPalette.Outline, 0.7);
        foreach (var bar in bars)
        {
            bar.Fill = gradient;
            bar.Stroke = outline;
        }
        glow.Color = glowColor;
        Effect = glow;
    }
}
