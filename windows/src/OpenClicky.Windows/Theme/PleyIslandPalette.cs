//
//  PleyIslandPalette.cs
//  PleyCompanion 0.13.1
//
//  The island's colours, for the code-built island views: Pley's graphite and violet instead of
//  the inherited black, grey and red (mission 0.13.1, §4). The same values are the Pley.Island.*,
//  Pley.Text.Tertiary keys added to PleyPremium.xaml (nothing existing changed); the island probe
//  checks that both agree. DS.HUD and IslandDashUi read these, so the island has one source of
//  colours. Under Windows' high contrast every brush is a system colour instead (as
//  PleyAppearance.Apply does for the windows): surface WindowBrush, text WindowTextBrush, accent
//  HighlightBrush.
//

using System.Windows;
using System.Windows.Media;

namespace OpenClicky.Windows.Theme;

public static class PleyIslandPalette
{
    /// <summary>The island's surface (Pley.Island.Surface = Pley.Surface).</summary>
    public static readonly Color Surface = DS.Hex("#17161E");
    /// <summary>Pills, tiles, keys (Pley.Island.Raised = Pley.Surface.Raised).</summary>
    public static readonly Color Raised = DS.Hex("#211F2B");
    /// <summary>A button under the pointer (Pley.Island.Hover = Pley.Surface.Hover).</summary>
    public static readonly Color Hover = DS.Hex("#292635");
    /// <summary>The hairline and the separators (Pley.Island.Edge = Pley.Divider).</summary>
    public static readonly Color Edge = DS.Hex("#302C3C");
    /// <summary>A pressed pill (Pley.Selection).</summary>
    public static readonly Color Pressed = DS.Hex("#39304F");
    /// <summary>Text (Pley.Text).</summary>
    public static readonly Color Text = DS.Hex("#F5F2FC");
    /// <summary>Secondary text (Pley.Text.Secondary).</summary>
    public static readonly Color TextSecondary = DS.Hex("#BBB4CD");
    /// <summary>Quiet text (Pley.Text.Tertiary, 5.2:1 on the surface).</summary>
    public static readonly Color TextTertiary = DS.Hex("#8F88A3");
    /// <summary>The accent: the handle's line, the primary buttons, the current step (Pley.Accent).</summary>
    public static readonly Color Accent = DS.Hex("#C5ACFF");
    /// <summary>The gauge's light end (Pley.Cursor.Light).</summary>
    public static readonly Color ProgressLight = DS.Hex("#D6C4FF");
    /// <summary>The gauge's deep end and the agent's sweep (Pley.Cursor.Deep).</summary>
    public static readonly Color ProgressDeep = DS.Hex("#8E6BF2");
    /// <summary>The glow under the busy strip and the gauge's flash (Pley.Island.Glow = Pley.Accent).</summary>
    public static readonly Color Glow = DS.Hex("#C5ACFF");
    /// <summary>Engine unavailable, an error, an action needed (Pley.Island.Warn = Pley.Cursor.Warn).</summary>
    public static readonly Color Warn = DS.Hex("#F2B35B");
    /// <summary>"Heard you", granted, live (Pley.Island.Good).</summary>
    public static readonly Color Good = DS.Hex("#7FD8A6");
    /// <summary>The disc behind a card's symbol: the accent, faint on the surface.</summary>
    public static readonly Color AccentTint = DS.Hex("#2B2540");
    /// <summary>The open island's shadow (black at 35 %, blur 18, 4 down; only open, never under high contrast).</summary>
    public static readonly Color Shadow = Colors.Black;
    public const double ShadowOpacity = 0.35;
    public const double ShadowBlur = 18;
    public const double ShadowDepth = 4;

    /// <summary>Corner radii (Pley.Island.Radius.Open, .Strip) and the handle's.</summary>
    public const double RadiusOpen = 18;
    public const double RadiusStrip = 12;
    public const double RadiusHandle = 3;

    /// <summary>Motion (Pley.Motion.Island.*): the spring for every change of size, the close, the content's fade.</summary>
    public const double OpenResponse = 0.34;
    public const double OpenDamping = 0.86;
    public const double CloseSeconds = 0.22;
    public const double ContentFadeSeconds = 0.16;
    public const double ContentDelaySeconds = 0.07;
    public const double ContentOutSeconds = 0.1;
    /// <summary>Reduce motion: a plain fade, no spring, no loop.</summary>
    public const double ReducedFadeSeconds = 0.12;

    /// <summary>Every colour token with its PleyPremium.xaml key, for the probe's check.</summary>
    public static IReadOnlyList<(string Key, Color Color)> Tokens { get; } =
    [
        ("Pley.Island.Surface", Surface),
        ("Pley.Island.Raised", Raised),
        ("Pley.Island.Hover", Hover),
        ("Pley.Island.Edge", Edge),
        ("Pley.Text.Tertiary", TextTertiary),
        ("Pley.Island.Glow", Glow),
        ("Pley.Island.Warn", Warn),
        ("Pley.Island.Good", Good),
    ];

    /// <summary>True while Windows' high contrast is on (read each time: the island's views are rebuilt per state).</summary>
    public static bool HighContrast => SystemParameters.HighContrast;

    /// <summary>A brush for an island token, or the system colour that stands in for it under high contrast.</summary>
    public static Brush For(Color color, Brush highContrast, double opacity = 1) =>
        HighContrast ? highContrast : Cached(color, opacity);

    private static readonly Dictionary<(Color, double), SolidColorBrush> cache = [];

    private static SolidColorBrush Cached(Color color, double opacity)
    {
        lock (cache)
        {
            if (!cache.TryGetValue((color, opacity), out var brush)) cache[(color, opacity)] = brush = DS.Brush(color, opacity);
            return brush;
        }
    }

    /// <summary>The gauge's fill: light to deep violet from the centre out (horizontal), or along a drawer's handle.</summary>
    public static Brush ProgressFill(bool isVertical)
    {
        if (HighContrast) return SystemColors.HighlightBrush;
        var brush = new LinearGradientBrush(ProgressLight, ProgressDeep, isVertical ? 90 : 0);
        brush.Freeze();
        return brush;
    }

    /// <summary>The gauge's track: white at 22 %.</summary>
    public static Brush ProgressTrack => For(Colors.White, SystemColors.GrayTextBrush, 0.22);
}
