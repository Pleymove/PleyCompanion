//
//  PleyCursorPalette.cs
//  PleyCompanion 0.13.0
//
//  The Éclat cursor's colours and the graphite bubbles, for the code-built overlay. The same values
//  are the Pley.Cursor.* and Pley.Bubble.* keys of PleyPremium.xaml (added in 0.13.0, nothing
//  existing changed); the cursor probe checks that both agree.
//

using System.Windows;
using System.Windows.Media;

namespace OpenClicky.Windows.Theme;

public static class PleyCursorPalette
{
    /// <summary>The tip of the gradient and the sparkle (Pley.Cursor.Light = Pley.Focus).</summary>
    public static readonly Color Light = DS.Hex("#D6C4FF");
    /// <summary>The heel of the gradient and the search ring (Pley.Cursor.Deep).</summary>
    public static readonly Color Deep = DS.Hex("#8E6BF2");
    /// <summary>The inner outline, readable on light backgrounds (Pley.Cursor.Outline = Pley.Surface).</summary>
    public static readonly Color Outline = DS.Hex("#17161E");
    /// <summary>The glow, the halo, the trail and the frame (Pley.Cursor.Glow = Pley.Accent).</summary>
    public static readonly Color Glow = DS.Hex("#C5ACFF");
    /// <summary>The sparkle's light (0.13.0-beta.2, from the mock-up; not a theme key).</summary>
    public static readonly Color SparkleFill = DS.Hex("#F3ECFF");
    /// <summary>"Not found" (Pley.Cursor.Warn).</summary>
    public static readonly Color Warn = DS.Hex("#F2B35B");
    /// <summary>The bubbles' background (Pley.Bubble.Surface = Pley.Surface.Raised).</summary>
    public static readonly Color BubbleSurface = DS.Hex("#211F2B");
    /// <summary>The bubbles' hairline (Pley.Bubble.Border = Pley.Border).</summary>
    public static readonly Color BubbleBorder = DS.Hex("#454050");
    /// <summary>The bubbles' text (Pley.Text).</summary>
    public static readonly Color BubbleText = DS.Hex("#F5F2FC");

    /// <summary>Every token with its PleyPremium.xaml key, for the probe's check.</summary>
    public static IReadOnlyList<(string Key, Color Color)> Tokens { get; } =
    [
        ("Pley.Cursor.Light", Light),
        ("Pley.Cursor.Deep", Deep),
        ("Pley.Cursor.Outline", Outline),
        ("Pley.Cursor.Glow", Glow),
        ("Pley.Cursor.Warn", Warn),
        ("Pley.Bubble.Surface", BubbleSurface),
        ("Pley.Bubble.Border", BubbleBorder),
    ];

    /// <summary>The cursor's gradient for the colour the person picked: the Pley tokens for violet, otherwise a lighter
    /// tint of the colour at the tip and a deeper shade at the heel.</summary>
    public static (Color Light, Color Deep, Color Glow) GradientFor(Color picked)
    {
        if (picked == Glow) return (Light, Deep, Glow);
        return (Mix(picked, Colors.White, 0.35), Mix(picked, Colors.Black, 0.18), picked);
    }

    public static Color Mix(Color from, Color to, double amount)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * Math.Clamp(amount, 0, 1));
        return Color.FromArgb(Channel(from.A, to.A), Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }

    /// <summary>Bubble colours: graphite, or the system's in high contrast.</summary>
    public static (Brush Background, Brush Border, Brush Text, Brush Dot) Bubble(bool highContrast, Color dot) => highContrast
        ? (SystemColors.WindowBrush, SystemColors.WindowTextBrush, SystemColors.WindowTextBrush, SystemColors.HighlightBrush)
        : (DS.Brush(BubbleSurface), DS.Brush(BubbleBorder), DS.Brush(BubbleText), DS.Brush(dot));
}
