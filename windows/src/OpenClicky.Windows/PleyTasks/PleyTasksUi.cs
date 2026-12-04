// Small building blocks of the Pley Tasks manager (lot 2), on the shared Pley components (Theme/PleyComponents.xaml,
// windows/docs/pley-design-system.md): texts, glyphs, fields with their hint, buttons, choice chips, badges, and a
// graphite drop-down (a button that opens a Pley.Menu) in place of the system ComboBox, which has no dark look.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OpenClicky.Core.PleyTasks;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.PleyTasks;

internal static class PleyTasksUi
{
    public static TextBlock Text(string text, string styleKey = "Pley.Body", string? brush = null, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
        if (brush is not null) block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        if (weight is { } bold) block.FontWeight = bold;
        return block;
    }

    public static TextBlock Caption(string text, string brush = "Pley.Text.Secondary") => Text(text, "Pley.Caption", brush);

    public static TextBlock Section(string text)
    {
        var block = Text(text.ToUpperInvariant(), "Pley.Heading.Section");
        AutomationProperties.SetHeadingLevel(block, AutomationHeadingLevel.Level2);
        return block;
    }

    public static TextBlock Glyph(string glyph, double size = 14, string? brush = null)
    {
        var block = new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        block.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        if (brush is not null) block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    /// <summary>A glyph followed by a label, for buttons and menu items.</summary>
    public static StackPanel IconLabel(string glyph, string label, string? glyphBrush = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph.Length > 0)
        {
            var icon = Glyph(glyph, 13, glyphBrush);
            icon.Margin = new Thickness(0, 0, 8, 0);
            panel.Children.Add(icon);
        }
        panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    public static Button Button(string styleKey, string glyph, string label, string? tip = null)
    {
        var button = new Button { Content = IconLabel(glyph, label) };
        button.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
        AutomationProperties.SetName(button, label);
        if (tip is not null) button.ToolTip = tip;
        return button;
    }

    public static Button IconButton(string glyph, string name, string? tip = null)
    {
        var button = new Button { Content = Glyph(glyph, 13) };
        button.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Button.Icon");
        AutomationProperties.SetName(button, name);
        button.ToolTip = tip ?? name;
        return button;
    }

    public static TextBox Field(string hint, string name, string text = "", int maxLength = 500)
    {
        var box = new TextBox { Text = text, Tag = hint, MaxLength = maxLength };
        box.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Field");
        AutomationProperties.SetName(box, name);
        return box;
    }

    public static ToggleButton ChoiceChip(string label, string? glyph = null)
    {
        var chip = new ToggleButton { Content = glyph is null ? label : IconLabel(glyph, label) };
        chip.SetResourceReference(FrameworkElement.StyleProperty, "Pley.ChoiceChip");
        AutomationProperties.SetName(chip, label);
        return chip;
    }

    public static Border Badge(string text, string? foreground = null, string? background = null)
    {
        var label = new TextBlock { Text = text, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, foreground ?? "Pley.SelectedText");
        var badge = new Border { Child = label, Margin = new Thickness(0, 0, 6, 0) };
        badge.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Badge");
        if (background is not null) badge.SetResourceReference(Border.BackgroundProperty, background);
        return badge;
    }

    public static Border Card(UIElement child, Thickness? padding = null)
    {
        var card = new Border { Child = child };
        card.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Card");
        if (padding is { } value) card.Padding = value;
        return card;
    }

    public static Separator Divider(Thickness margin)
    {
        var line = new Separator { Margin = margin };
        line.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Separator");
        return line;
    }

    /// <summary>The colour of a priority: urgent and high in the danger and warning colours, the others quieter.</summary>
    public static string PriorityBrush(PleyTaskPriority priority) => priority switch
    {
        PleyTaskPriority.Highest => "Pley.Danger",
        PleyTaskPriority.High => "Pley.Warning",
        PleyTaskPriority.Medium => "Pley.Accent",
        _ => "Pley.Text.Tertiary",
    };

    /// <summary>A small flag for the priority, or null for « Normale ».</summary>
    public static FrameworkElement? PriorityMark(PleyTaskPriority priority)
    {
        if (priority == PleyTaskPriority.Normal) return null;
        var mark = Glyph(priority >= PleyTaskPriority.Medium ? "" : "", 12, PriorityBrush(priority));
        mark.ToolTip = $"Priorité : {PleyTaskWords.Priority(priority)}";
        return mark;
    }

    public static IReadOnlyList<PleyTaskPriority> Priorities { get; } =
        [PleyTaskPriority.Highest, PleyTaskPriority.High, PleyTaskPriority.Medium, PleyTaskPriority.Normal, PleyTaskPriority.Low, PleyTaskPriority.Lowest];

    public static IReadOnlyList<PleyTaskStatus> Statuses { get; } =
        [PleyTaskStatus.Todo, PleyTaskStatus.InProgress, PleyTaskStatus.Done, PleyTaskStatus.Cancelled];
}

/// <summary>
/// A graphite drop-down: a button showing the current choice and a chevron, opening a Pley.Menu of choices. Keyboard:
/// Entrée, Espace or Alt + Bas open it; the menu takes the arrows and Entrée. Its spoken name is « name : choice ».
/// </summary>
internal sealed class PleyPicker<T> : Button
{
    private readonly string name;
    private readonly TextBlock label;
    private IReadOnlyList<(T Value, string Label)> choices = [];

    public PleyPicker(string name, IReadOnlyList<(T Value, string Label)> choices, T selected)
    {
        this.name = name;
        SetResourceReference(StyleProperty, "Pley.Button.Secondary");
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var chevron = PleyTasksUi.Glyph("", 10);
        chevron.Margin = new Thickness(10, 1, 0, 0);
        var row = new DockPanel();
        DockPanel.SetDock(chevron, Dock.Right);
        row.Children.Add(chevron);
        row.Children.Add(label);
        Content = row;
        Click += (_, _) => Open();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Down && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Alt) { Open(); e.Handled = true; }
        };
        SetChoices(choices, selected);
    }

    public T Selected { get; private set; } = default!;

    public event Action<T>? Chosen;

    public void SetChoices(IReadOnlyList<(T Value, string Label)> values, T selected)
    {
        choices = values;
        Select(selected);
    }

    /// <summary>Shows a choice without raising <see cref="Chosen"/>.</summary>
    public void Select(T value)
    {
        Selected = value;
        var text = choices.FirstOrDefault(choice => EqualityComparer<T>.Default.Equals(choice.Value, value)).Label ?? "";
        label.Text = text;
        AutomationProperties.SetName(this, $"{name} : {text}");
        ToolTip = name;
    }

    private void Open()
    {
        var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.Bottom, MinWidth = ActualWidth };
        menu.SetResourceReference(StyleProperty, "Pley.Menu");
        foreach (var (value, text) in choices)
        {
            var item = new MenuItem { Header = text };
            item.SetResourceReference(StyleProperty, "Pley.MenuItem");
            if (EqualityComparer<T>.Default.Equals(value, Selected)) item.FontWeight = FontWeights.SemiBold;
            var chosen = value;
            item.Click += (_, _) =>
            {
                Select(chosen);
                Chosen?.Invoke(chosen);
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}
