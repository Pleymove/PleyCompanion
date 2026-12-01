//
//  DS.cs
//  OpenClicky (Windows port of DesignSystem.swift)
//
//  The shared tokens the companion UI draws with: the overlay pointer and agent card colours, the
//  island's always-dark palette and sizes, and the fonts (Segoe UI Variable for SF Pro, a
//  monospaced face for SF Mono, Segoe Fluent Icons for SF Symbols). The same tokens are in
//  OpenClickyTheme.xaml for XAML; this class is what code-built views use.
//

using System.Windows;
using System.Windows.Media;

namespace OpenClicky.Windows.Theme;

public static class DS
{
    public static Color Hex(string hex)
    {
        var sanitized = hex.Trim().TrimStart('#');
        var value = Convert.ToUInt32(sanitized, 16);
        return Color.FromRgb((byte)((value >> 16) & 0xFF), (byte)((value >> 8) & 0xFF), (byte)(value & 0xFF));
    }

    public static SolidColorBrush Brush(Color color, double opacity = 1)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(color.A * opacity), color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    public static class Colors
    {
        /// <summary>The agent result card's status dot once the agent has answered (Tailwind Blue 600).</summary>
        public static readonly Color Accent = Hex("#2563eb");
        /// <summary>The agent result card's status dot while the companion is still working (Radix Amber 9).</summary>
        public static readonly Color Warning = Hex("#FFB224");
        /// <summary>The pointer and its bubbles: red-orange like the current HeyClicky cursor.</summary>
        public static readonly Color OverlayCursor = Hex("#F0452B");

        public static readonly SolidColorBrush OverlayCursorBrush = Brush(OverlayCursor);
    }

    /// <summary>The island, always dark: it is part of the top of the screen, not the app's appearance. Since 0.13.1 these
    /// read Pley's graphite and violet (PleyIslandPalette, the Pley.Island.* keys) instead of the inherited black, grey and
    /// red; the names stay, since every island view and module draws with them. Each brush is a system colour under high
    /// contrast.</summary>
    public static class HUD
    {
        public static readonly Color Island = PleyIslandPalette.Surface;
        /// <summary>Pills and the gear in the band, a step lighter than the island.</summary>
        public static readonly Color BandControl = PleyIslandPalette.Raised;
        public static readonly Color SurfaceRaised = PleyIslandPalette.Raised;
        /// <summary>The (i) button and other secondary squares on a surface.</summary>
        public static readonly Color SurfaceRaisedSoft = PleyIslandPalette.Hover;
        public static readonly Color Text = PleyIslandPalette.Text;
        public static readonly Color Text2 = PleyIslandPalette.TextSecondary;
        public static readonly Color Text3 = PleyIslandPalette.TextTertiary;
        /// <summary>The accent (was the red pointer): Pley's violet.</summary>
        public static readonly Color Pointer = PleyIslandPalette.Accent;
        /// <summary>The disc behind a card's mark.</summary>
        public static readonly Color PointerTint = PleyIslandPalette.AccentTint;
        public static readonly Color Live = PleyIslandPalette.Good;
        /// <summary>The tour's "heard you" line.</summary>
        public static readonly Color Good = PleyIslandPalette.Good;
        /// <summary>The connect card's example chips.</summary>
        public static readonly Color ChipText = PleyIslandPalette.TextSecondary;
        /// <summary>Engine unavailable, a step that failed.</summary>
        public static readonly Color Warn = PleyIslandPalette.Warn;
        /// <summary>The hairline and the separators.</summary>
        public static readonly Color Edge = PleyIslandPalette.Edge;

        public static Brush IslandBrush => PleyIslandPalette.For(Island, SystemColors.WindowBrush);
        public static Brush BandControlBrush => PleyIslandPalette.For(BandControl, SystemColors.ControlBrush);
        public static Brush SurfaceRaisedBrush => PleyIslandPalette.For(SurfaceRaised, SystemColors.ControlBrush);
        public static Brush SurfaceRaisedSoftBrush => PleyIslandPalette.For(SurfaceRaisedSoft, SystemColors.ControlBrush);
        public static Brush TextBrush => PleyIslandPalette.For(Text, SystemColors.WindowTextBrush);
        public static Brush Text2Brush => PleyIslandPalette.For(Text2, SystemColors.WindowTextBrush);
        public static Brush Text3Brush => PleyIslandPalette.For(Text3, SystemColors.GrayTextBrush);
        public static Brush PointerBrush => PleyIslandPalette.For(Pointer, SystemColors.HighlightBrush);
        public static Brush PointerTintBrush => PleyIslandPalette.For(PointerTint, SystemColors.WindowBrush);
        public static Brush LiveBrush => PleyIslandPalette.For(Live, SystemColors.HighlightBrush);
        public static Brush GoodBrush => PleyIslandPalette.For(Good, SystemColors.WindowTextBrush);
        public static Brush ChipTextBrush => PleyIslandPalette.For(ChipText, SystemColors.WindowTextBrush);
        public static Brush WarnBrush => PleyIslandPalette.For(Warn, SystemColors.HighlightBrush);
        public static Brush EdgeBrush => PleyIslandPalette.For(Edge, SystemColors.WindowTextBrush);
        /// <summary>Text on the accent (a primary button): the surface's graphite.</summary>
        public static Brush OnAccentBrush => PleyIslandPalette.For(Island, SystemColors.HighlightTextBrush);

        public const double PillHeight = 24;
        public const double TileSize = 40;
        public const double MinimumHitSize = 22;
        public const double TileRadius = 10;
        public const double IslandRadius = PleyIslandPalette.RadiusOpen;
        public const double BodySidePadding = 16;
        public const double StripWidth = 380;
        public const double StripHeight = 37;
    }

    public static class Fonts
    {
        /// <summary>SF Pro → Segoe UI Variable (Text optical size for UI text), Segoe UI before Windows 11.</summary>
        public static readonly FontFamily Ui = new("Segoe UI Variable Text, Segoe UI");
        /// <summary>Headlines (15 pt semibold on the cards).</summary>
        public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
        /// <summary>SF Mono → Cascadia Mono, Consolas.</summary>
        public static readonly FontFamily Mono = new("Cascadia Mono, Consolas");
        /// <summary>SF Symbols → Segoe Fluent Icons (Windows 11), Segoe MDL2 Assets (Windows 10).</summary>
        public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
        /// <summary>The (i)'s serif italic.</summary>
        public static readonly FontFamily Serif = new("Georgia, Cambria, Times New Roman");

        public static readonly FontWeight Medium = FontWeights.Medium;
        public static readonly FontWeight Semibold = FontWeights.SemiBold;
    }

    /// <summary>The shared resource dictionary (OpenClickyTheme.xaml), for windows that use XAML resources.</summary>
    public static ResourceDictionary LoadResources() =>
        new() { Source = new Uri($"pack://application:,,,/{typeof(DS).Assembly.GetName().Name};component/Theme/OpenClickyTheme.xaml", UriKind.Absolute) };
}
