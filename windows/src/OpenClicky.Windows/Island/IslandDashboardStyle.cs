//
//  IslandDashboardStyle.cs
//  OpenClicky (Windows port of IslandDashboardStyle.swift)
//
//  The open island's dashboard look, shared by every column and tile on it: since 0.13.1 Pley's
//  graphite tiles and hairlines (PleyIslandPalette), soft corners, small semibold type. The sizes are Core's
//  (OpenClicky.Core.Companion.IslandDash); the brushes and the controls are here: a tile's chrome,
//  a round icon button that lights up under the pointer, and a small pill button.
//

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OpenClicky.Core.Companion;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Island;

internal static class IslandDashUi
{
    public static Brush DividerBrush => PleyIslandPalette.For(PleyIslandPalette.Edge, SystemColors.WindowTextBrush);
    public static Brush TileFillBrush => PleyIslandPalette.For(PleyIslandPalette.Raised, SystemColors.WindowBrush);
    public static Brush TileBorderBrush => PleyIslandPalette.For(PleyIslandPalette.Edge, SystemColors.WindowTextBrush);
    /// <summary>Round icon buttons (the band's tools, transport) light up under the pointer (Pley.Island.Hover).</summary>
    public static Brush HoverFillBrush => PleyIslandPalette.For(PleyIslandPalette.Hover, SystemColors.HighlightBrush);
    public static Brush PillFillBrush => PleyIslandPalette.For(PleyIslandPalette.Hover, SystemColors.ControlBrush);
    public static Brush PillPressedBrush => PleyIslandPalette.For(PleyIslandPalette.Pressed, SystemColors.HighlightBrush);
    public static Brush TrackBrush => PleyIslandPalette.ProgressTrack;
    public static Brush SecondaryTextBrush => PleyIslandPalette.For(PleyIslandPalette.TextSecondary, SystemColors.WindowTextBrush);
    /// <summary>Today's number in the calendar's week strip: the accent (was the system red).</summary>
    public static Brush TodayBrush => PleyIslandPalette.For(PleyIslandPalette.Accent, SystemColors.HighlightBrush);
    /// <summary>Symbols that are pictures rather than icons (the weather's sky).</summary>
    public static readonly FontFamily SymbolFont = new("Segoe UI Symbol");

    /// <summary>A 1-wide hairline between home's columns, inset 6 top and bottom.</summary>
    public static Border Divider() => new() { Width = 1, Background = DividerBrush, Margin = new Thickness(0, 6, 0, 6) };

    /// <summary>The chrome every widget tile shares: the faint fill (or a background of its own, the weather's sky), the
    /// hairline border, the soft corners.</summary>
    public static Border Tile(UIElement content, Brush? background = null, double padding = 10) => new()
    {
        Width = IslandDash.TileSize,
        Height = IslandDash.TileSize,
        CornerRadius = new CornerRadius(IslandDash.TileRadius),
        Background = background ?? TileFillBrush,
        BorderBrush = TileBorderBrush,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(padding),
        Child = content,
        ClipToBounds = true,
        VerticalAlignment = VerticalAlignment.Top,
    };

    /// <summary>A small pill button on the island ("Clear", "Allow calendar access").</summary>
    public static Border PillButton(string title, Action onClick, string? toolTip = null)
    {
        var label = IslandUi.Text(title, 11, DS.HUD.TextBrush, FontWeights.SemiBold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var pill = IslandUi.Clickable(label, onClick, toolTip ?? title, PillFillBrush, new CornerRadius(11));
        pill.BorderBrush = DividerBrush;
        pill.BorderThickness = new Thickness(1);
        pill.Padding = new Thickness(12, 4, 12, 5);
        pill.HorizontalAlignment = HorizontalAlignment.Center;
        pill.VerticalAlignment = VerticalAlignment.Center;
        pill.PreviewMouseLeftButtonDown += (_, _) => pill.Background = PillPressedBrush;
        pill.PreviewMouseLeftButtonUp += (_, _) => pill.Background = PillFillBrush;
        pill.MouseLeave += (_, _) => pill.Background = PillFillBrush;
        return pill;
    }
}

/// <summary>A round icon button on the island: the glyph in a circle that lights up under the pointer (or while it is the
/// active one) and shrinks a touch while pressed.</summary>
internal sealed class IslandIconButton : Border
{
    private readonly TextBlock glyph;
    private readonly ScaleTransform pressScale = new(1, 1);
    private bool isActive;
    private bool isHovered;
    private bool isPressed;
    private readonly Action onClick;

    /// <param name="size">The glyph's size; the circle is <paramref name="size"/> × <paramref name="frameScale"/>.</param>
    public IslandIconButton(string glyph, double size, string toolTip, Action onClick, double frameScale = 2, bool isActive = false,
                            FontFamily? font = null)
    {
        this.onClick = onClick;
        this.glyph = IslandUi.Glyph(glyph, size, DS.HUD.TextBrush);
        if (font is not null) this.glyph.FontFamily = font;
        Child = this.glyph;
        Width = Math.Round(size * frameScale);
        Height = Math.Round(size * frameScale);
        CornerRadius = new CornerRadius(Width / 2);
        Cursor = Cursors.Hand;
        ToolTip = toolTip;
        Focusable = false;
        SnapsToDevicePixels = true;
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = pressScale;
        AutomationProperties.SetName(this, toolTip);
        IsActive = isActive;
        MouseEnter += (_, _) => { isHovered = true; Restyle(); };
        MouseLeave += (_, _) => { isHovered = false; isPressed = false; Restyle(); };
        MouseLeftButtonDown += (_, eventArgs) => { isPressed = true; eventArgs.Handled = true; Restyle(); };
        MouseLeftButtonUp += (_, eventArgs) =>
        {
            if (!isPressed) return;
            isPressed = false;
            eventArgs.Handled = true;
            Restyle();
            if (IsEnabled) this.onClick();
        };
        IsEnabledChanged += (_, _) => Restyle();
    }

    public bool IsActive
    {
        get => isActive;
        set
        {
            isActive = value;
            AutomationProperties.SetItemStatus(this, value ? "selected" : "");
            Restyle();
        }
    }

    public string Glyph
    {
        get => glyph.Text;
        set => glyph.Text = value;
    }

    public void SetToolTip(string toolTip)
    {
        ToolTip = toolTip;
        AutomationProperties.SetName(this, toolTip);
    }

    private void Restyle()
    {
        var lit = IsEnabled && (isActive || isHovered || isPressed);
        Background = lit ? IslandDashUi.HoverFillBrush : Brushes.Transparent;
        glyph.Opacity = !IsEnabled ? 0.4 : lit ? 1 : 0.85;
        var scale = isPressed ? 0.88 : 1;
        pressScale.ScaleX = scale;
        pressScale.ScaleY = scale;
    }
}
