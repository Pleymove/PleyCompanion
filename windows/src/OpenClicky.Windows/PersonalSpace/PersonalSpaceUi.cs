// Building blocks of the Espace personnel's interfaces (step 6, the Obsidian tour, the Espace personnel page): Pley.*
// components only, French texts, spoken names for screen readers. The hosts install PleyTheme; these elements only
// reference its resources.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.PersonalSpace;

internal static class PersonalSpaceUi
{
    public static TextBlock Text(string text, string style = "Pley.Body", double top = 0)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
        block.SetResourceReference(FrameworkElement.StyleProperty, style);
        return block;
    }

    public static TextBlock Heading(string text, double top = 16) => Text(text, "Pley.Heading.Section", top);

    public static TextBlock Caption(string text, double top = 4) => Text(text, "Pley.Body.Secondary", top);

    public static TextBlock Glyph(string glyph, double size = 18, string brush = "Pley.Accent")
    {
        var block = new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Top };
        block.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    public static Button Button(string style, string text, Action action, string? tip = null)
    {
        var button = PleyTheme.MakeButton(style, text, text);
        button.Margin = new Thickness(0, 0, 8, 6);
        if (tip is not null) button.ToolTip = tip;
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception error)
            {
                OpenClicky.Core.Configuration.AppLog.Write($"personal space: action failed ({error.GetType().Name})");
            }
        };
        return button;
    }

    public static WrapPanel Actions(params UIElement[] elements)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var element in elements) panel.Children.Add(element);
        return panel;
    }

    public static Border Card(UIElement content, double top = 10)
    {
        var card = new Border { Child = content, Margin = new Thickness(0, top, 0, 0) };
        card.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Card");
        return card;
    }

    /// <summary>A glyph, a title and a sentence, side by side.</summary>
    public static Grid Feature(string glyph, string title, string text)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(Glyph(glyph, 20));
        var stack = new StackPanel();
        stack.Children.Add(Text(title, "Pley.Label"));
        stack.Children.Add(Caption(text, 2));
        Grid.SetColumn(stack, 1);
        grid.Children.Add(stack);
        return grid;
    }

    /// <summary>Features two by two (one column when narrow is not needed: the hosts are wide enough).</summary>
    public static UniformGrid Features(IEnumerable<(string Glyph, string Title, string Text)> features)
    {
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var (glyph, title, text) in features)
        {
            var card = Card(Feature(glyph, title, text), 0);
            card.Margin = new Thickness(0, 0, 10, 10);
            grid.Children.Add(card);
        }
        return grid;
    }

    public static ToggleButton Switch(string label, bool isOn, Action<bool> changed, string? help = null)
    {
        var toggle = new ToggleButton { Content = label, IsChecked = isOn, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        toggle.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Switch");
        AutomationProperties.SetName(toggle, label);
        if (help is not null)
        {
            AutomationProperties.SetHelpText(toggle, help);
            toggle.ToolTip = help;
        }
        toggle.Checked += (_, _) => changed(true);
        toggle.Unchecked += (_, _) => changed(false);
        return toggle;
    }

    /// <summary>A switch with its explanation under it.</summary>
    public static StackPanel Permission(string label, string help, bool isOn, Action<bool> changed)
    {
        var stack = new StackPanel();
        stack.Children.Add(Switch(label, isOn, changed, help));
        var caption = Caption(help, 2);
        caption.Margin = new Thickness(52, 2, 0, 0);
        stack.Children.Add(caption);
        return stack;
    }

    /// <summary>One line of a check: ✓ or ✗, the label, the detail.</summary>
    public static Grid CheckLine(bool succeeded, string label, string detail, bool optional = false)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(Glyph(succeeded ? "" : optional ? "" : "", 15, succeeded ? "Pley.Success" : optional ? "Pley.Text.Secondary" : "Pley.Danger"));
        var stack = new StackPanel();
        stack.Children.Add(Text(label, "Pley.Label"));
        stack.Children.Add(Caption(detail, 0));
        Grid.SetColumn(stack, 1);
        grid.Children.Add(stack);
        AutomationProperties.SetName(grid, $"{(succeeded ? "Réussi" : optional ? "Facultatif" : "Échec")} : {label}. {detail}");
        return grid;
    }

    public static TextBox Field(string text, string spokenName, double width = 320)
    {
        var box = new TextBox { Text = text, Width = width, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 8, 0), MaxLength = 200 };
        box.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Field");
        AutomationProperties.SetName(box, spokenName);
        return box;
    }

    public static TextBlock Status()
    {
        var status = Caption("", 8);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        return status;
    }

    public static ProgressBar Busy()
    {
        var bar = new ProgressBar { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        bar.SetResourceReference(FrameworkElement.StyleProperty, "Pley.ProgressBar");
        AutomationProperties.SetName(bar, "Opération en cours");
        return bar;
    }

    /// <summary>A small illustration: a vault (folder) with Markdown pages around it, in the identity's violets.</summary>
    public static FrameworkElement VaultIllustration(double size = 120)
    {
        var canvas = new Canvas { Width = size * 1.6, Height = size, Margin = new Thickness(0, 6, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
        var violet = new SolidColorBrush(Color.FromRgb(0x9B, 0x7B, 0xFF));
        var soft = new SolidColorBrush(Color.FromArgb(0x40, 0x9B, 0x7B, 0xFF));
        var folder = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse($"M 0,{size * 0.25} L {size * 0.35},{size * 0.25} L {size * 0.45},{size * 0.15} L {size},{size * 0.15} L {size},{size * 0.9} L 0,{size * 0.9} Z"),
            Fill = soft, Stroke = violet, StrokeThickness = 2,
        };
        Canvas.SetLeft(folder, size * 0.3);
        canvas.Children.Add(folder);
        for (var index = 0; index < 3; index++)
        {
            var page = new Border
            {
                Width = size * 0.34, Height = size * 0.42, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1.5), BorderBrush = violet,
                Child = new TextBlock { Text = "M↓", FontSize = size * 0.11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = violet },
            };
            page.SetResourceReference(Border.BackgroundProperty, "Pley.Surface.Raised");
            Canvas.SetLeft(page, size * (0.05 + index * 0.55));
            Canvas.SetTop(page, size * (index == 1 ? 0.0 : 0.5));
            canvas.Children.Add(page);
        }
        return canvas;
    }
}
