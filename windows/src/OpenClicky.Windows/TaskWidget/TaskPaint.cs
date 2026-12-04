// The colours the task lines are drawn with, and the small pieces both the notch's Tasks module and the floating widget
// share: the Pley menu (themed even when opened from code, the lesson of Pley Notes' beta 3), the readability halo of the
// transparent mode (the same two halos as a Pley note without a background), and the round icon buttons.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.TaskWidget;

/// <summary>The brushes of one surface: the graphite of the notch and the widget, or dark text over a light backdrop
/// (the transparent widget above a white page).</summary>
internal sealed record TaskPaint(Brush Text, Brush Secondary, Brush Tertiary, Brush Accent, Brush Overdue, Brush Hover, Brush Check,
                                 Brush OnCheck, Brush Divider, Color HaloColor)
{
    /// <summary>Which surface this is (« dark » or « light », « -hc » under high contrast): two paints with the same key
    /// draw the same, so a view is not rebuilt for a fresh copy of the same brushes.</summary>
    public string Key { get; init; } = "dark";

    /// <summary>Dark text for a light backdrop.</summary>
    public bool IsLight => Key.StartsWith("light", StringComparison.Ordinal);

    private static string Suffix => SystemParameters.HighContrast ? "-hc" : "";

    /// <summary>Light text on graphite (system colours under high contrast).</summary>
    public static TaskPaint Dark => new(DS.HUD.TextBrush, DS.HUD.Text2Brush, DS.HUD.Text3Brush, DS.HUD.PointerBrush, DS.HUD.WarnBrush,
        PleyIslandPalette.For(PleyIslandPalette.Hover, SystemColors.HighlightBrush), DS.HUD.PointerBrush, DS.HUD.OnAccentBrush,
        DS.HUD.EdgeBrush, Color.FromRgb(0x0B, 0x0A, 0x10)) { Key = "dark" + Suffix };

    /// <summary>Dark text for a transparent widget over a light backdrop (contrast 4.5:1 on white). Under high contrast
    /// the widget has the system's background, so it keeps the system's colours (Dark).</summary>
    public static TaskPaint Light => SystemParameters.HighContrast ? Dark : new(DS.Brush(DS.Hex("#17161E")), DS.Brush(DS.Hex("#3E3A4D")), DS.Brush(DS.Hex("#5C566E")),
        DS.Brush(DS.Hex("#5B3FC4")), DS.Brush(DS.Hex("#9A4B00")), DS.Brush(Colors.Black, 0.06), DS.Brush(DS.Hex("#5B3FC4")),
        DS.Brush(Colors.White), DS.Brush(Colors.Black, 0.15), Colors.White) { Key = "light" + Suffix };

    /// <summary>The two halos of a Pley note without a background: a tight one that outlines each letter and a wide one
    /// that calms a busy wallpaper. Null when the surface has a background.</summary>
    public static (Effect Tight, Effect Wide) Halos(Color color) => (Halo(color, 2.5, 1.0), Halo(color, 9, 0.85));

    private static DropShadowEffect Halo(Color color, double blur, double opacity)
    {
        var effect = new DropShadowEffect { Color = color, BlurRadius = blur, ShadowDepth = 0, Opacity = opacity, RenderingBias = RenderingBias.Quality };
        effect.Freeze();
        return effect;
    }
}

internal static class TaskUi
{
    public static TextBlock Text(string text, double size, Brush brush, FontWeight? weight = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = brush,
        FontWeight = weight ?? FontWeights.Normal,
        FontFamily = DS.Fonts.Ui,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false,
    };

    public static TextBlock Glyph(string glyph, double size, Brush brush) => new()
    {
        Text = glyph,
        FontFamily = DS.Fonts.Icons,
        FontSize = size,
        Foreground = brush,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false,
    };

    /// <summary>A round 24-DIP icon button with a hover disc. It never takes the keyboard focus (the widget and the notch
    /// are non-activating windows).</summary>
    public static Border IconButton(string glyph, string label, Action onClick, TaskPaint paint, double size = 24)
    {
        var icon = Glyph(glyph, 11, paint.Secondary);
        var button = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = Brushes.Transparent,
            Child = icon,
            Cursor = Cursors.Hand,
            ToolTip = label,
            Focusable = false,
        };
        AutomationProperties.SetName(button, label);
        var pressed = false;
        button.MouseEnter += (_, _) => { button.Background = paint.Hover; icon.Foreground = paint.Text; };
        button.MouseLeave += (_, _) => { button.Background = Brushes.Transparent; icon.Foreground = paint.Secondary; pressed = false; };
        button.MouseLeftButtonDown += (_, eventArgs) => { pressed = true; eventArgs.Handled = true; };
        button.MouseLeftButtonUp += (_, eventArgs) =>
        {
            if (!pressed) return;
            pressed = false;
            eventArgs.Handled = true;
            onClick();
        };
        return button;
    }

    /// <summary>A text button: the accent fill for the main action, a quiet outline for the other.</summary>
    public static Border TextButton(string label, Action onClick, TaskPaint paint, bool isPrimary)
    {
        var text = Text(label, 12, isPrimary ? paint.OnCheck : paint.Text, FontWeights.SemiBold);
        text.TextTrimming = TextTrimming.None;
        var button = new Border
        {
            Child = text,
            Padding = new Thickness(12, 5, 12, 6),
            CornerRadius = new CornerRadius(8),
            Background = isPrimary ? paint.Accent : Brushes.Transparent,
            BorderBrush = isPrimary ? Brushes.Transparent : paint.Divider,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Focusable = false,
        };
        AutomationProperties.SetName(button, label);
        var pressed = false;
        button.MouseEnter += (_, _) => button.Opacity = 0.85;
        button.MouseLeave += (_, _) => { button.Opacity = 1; pressed = false; };
        button.MouseLeftButtonDown += (_, eventArgs) => { pressed = true; eventArgs.Handled = true; };
        button.MouseLeftButtonUp += (_, eventArgs) =>
        {
            if (!pressed) return;
            pressed = false;
            eventArgs.Handled = true;
            onClick();
        };
        return button;
    }

    /// <summary>A Pley menu: the components' resources are merged into the menu itself, since a menu opened from code does
    /// not see its window's (the cause of the invisible Pley Notes menus in 0.13.0-beta.3).</summary>
    private static ResourceDictionary? components;

    /// <summary>Pley's components, read once and shared by the menus and lists (the notch rebuilds its views often).</summary>
    public static ResourceDictionary Components => components ??= PleyTheme.LoadComponents();

    /// <summary>Pley's thin scroll bar for a list, instead of the system's grey one; hidden if the style is missing.</summary>
    public static void UsePleyScrollBar(ScrollViewer scroller)
    {
        scroller.Resources.MergedDictionaries.Add(Components);
        if (scroller.TryFindResource("Pley.Scrollbar") is Style style)
            scroller.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), new Style(typeof(System.Windows.Controls.Primitives.ScrollBar), style));
        else
            scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
    }

    public static ContextMenu Menu()
    {
        var menu = new ContextMenu { StaysOpen = false, Placement = PlacementMode.MousePoint };
        menu.Resources.MergedDictionaries.Add(Components);
        if (menu.TryFindResource("Pley.Menu") is Style style) menu.Style = style;
        if (menu.TryFindResource("Pley.MenuItem") is Style itemStyle) menu.ItemContainerStyle = itemStyle;
        return menu;
    }

    public static MenuItem Item(string header, Action run, bool? isChecked = null, bool isEnabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = isEnabled };
        if (isChecked is { } on)
        {
            item.IsCheckable = true;
            item.IsChecked = on;
        }
        AutomationProperties.SetName(item, header);
        item.Click += (_, _) => run();
        return item;
    }

    public static MenuItem Submenu(string header, IEnumerable<MenuItem> items)
    {
        var parent = new MenuItem { Header = header };
        foreach (var item in items) parent.Items.Add(item);
        return parent;
    }

    /// <summary>A line between groups, with a style of its own (a separator given the menu items' style throws when the
    /// menu opens).</summary>
    public static Separator Divider()
    {
        var style = new Style(typeof(Separator));
        style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(6, 3, 6, 3)));
        style.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("Pley.Border")));
        return new Separator { Style = style };
    }

    public static void Open(ContextMenu menu, UIElement anchor)
    {
        menu.PlacementTarget = anchor;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}
