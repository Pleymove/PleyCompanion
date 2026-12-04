// Petits composants communs aux pages de l’accueil, tous sur les clés Pley.* (PleyTheme) : textes stylés, boutons,
// rangées d’actions, cartes, interrupteurs, touches, listes à puces et « étapes du défi ». Les pages des autres missions
// peuvent s’en servir pour rester cohérentes avec le cadre.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OpenClicky.Core.Onboarding;
using OpenClicky.Windows.Theme;

namespace OpenClicky.Windows.Onboarding;

internal static class OnboardingUi
{
    public static T Styled<T>(T element, string style) where T : FrameworkElement
    {
        element.SetResourceReference(FrameworkElement.StyleProperty, style);
        return element;
    }

    public static TextBlock Text(string text, string style = "Pley.Body", double bottom = 6) =>
        Styled(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, bottom) }, style);

    public static TextBlock Section(string text) =>
        Styled(new TextBlock { Text = text.ToUpperInvariant(), Margin = new Thickness(0, 10, 0, 8) }, "Pley.Heading.Section");

    public static Button MakeButton(string style, string text, Action action, string? spokenName = null)
    {
        var button = PleyTheme.MakeButton(style, text, spokenName);
        button.Margin = new Thickness(0, 0, 8, 0);
        button.Click += (_, _) => action();
        return button;
    }

    public static WrapPanel Actions(params UIElement[] elements)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
        foreach (var element in elements)
        {
            if (element is FrameworkElement framework) framework.Margin = new Thickness(0, 0, 8, 6);
            panel.Children.Add(element);
        }
        return panel;
    }

    public static Border Card(UIElement? child = null)
    {
        var card = new Border { Margin = new Thickness(0, 0, 0, 10), Child = child };
        card.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Card");
        return card;
    }

    public static FrameworkElement Spaced(FrameworkElement element, double bottom = 10)
    {
        element.Margin = new Thickness(0, 0, 0, bottom);
        return element;
    }

    public static ToggleButton Switch(string text, bool isOn, Action<bool> changed)
    {
        var toggle = new ToggleButton { Content = text, IsChecked = isOn, Margin = new Thickness(0, 4, 0, 12), HorizontalAlignment = HorizontalAlignment.Left };
        toggle.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Switch");
        AutomationProperties.SetName(toggle, text);
        toggle.Checked += (_, _) => changed(true);
        toggle.Unchecked += (_, _) => changed(false);
        return toggle;
    }

    public static TextBlock Glyph(string glyph, double size = 16, string brush = "Pley.Accent")
    {
        var icon = new TextBlock { Text = glyph, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        icon.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return icon;
    }

    /// <summary>Une liste de points, chacun précédé d’une petite pastille violette.</summary>
    public static StackPanel Points(IReadOnlyList<string> points)
    {
        var list = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
        foreach (var point in points)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(2, 8, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            dot.SetResourceReference(Border.BackgroundProperty, "Pley.Accent");
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            row.Children.Add(Styled(new TextBlock { Text = point, TextWrapping = TextWrapping.Wrap }, "Pley.Body"));
            AutomationProperties.SetName(row, point);
            list.Children.Add(row);
        }
        return list;
    }

    /// <summary>Les consignes numérotées d’un exercice (« 1 Appuyez sur Alt + Espace »).</summary>
    public static StackPanel Numbered(IReadOnlyList<string> steps)
    {
        var list = new StackPanel { Margin = new Thickness(0, 2, 0, 6) };
        for (var index = 0; index < steps.Count; index++)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var badge = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            badge.SetResourceReference(Border.BackgroundProperty, "Pley.Accent.Fill");
            var number = new TextBlock { Text = (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), FontWeight = FontWeights.SemiBold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            number.SetResourceReference(TextBlock.ForegroundProperty, "Pley.Accent.OnFill");
            badge.Child = number;
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            var text = Styled(new TextBlock { Text = steps[index], TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, "Pley.Body");
            row.Children.Add(text);
            AutomationProperties.SetName(row, $"{index + 1}. {steps[index]}");
            list.Children.Add(row);
        }
        return list;
    }

    public static WrapPanel Shortcuts(IReadOnlyList<OnboardingShortcut> shortcuts)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 6, 0, 10) };
        foreach (var shortcut in shortcuts)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 8) };
            var keycap = new Border();
            keycap.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Keycap");
            keycap.Child = Styled(new TextBlock { Text = shortcut.Keys, FontWeight = FontWeights.SemiBold }, "Pley.Body");
            item.Children.Add(keycap);
            item.Children.Add(Styled(new TextBlock { Text = shortcut.Action, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }, "Pley.Body.Secondary"));
            AutomationProperties.SetName(item, $"{shortcut.Keys} : {shortcut.Action}");
            panel.Children.Add(item);
        }
        return panel;
    }

    /// <summary>Une rangée de choix exclusifs (« Opaque », « Semi-transparent »…), le choix courant en surbrillance.</summary>
    public static WrapPanel Choices<T>(string name, IReadOnlyList<(T Value, string Label)> choices, T current, Action<T> chosen)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
        AutomationProperties.SetName(panel, name);
        var buttons = new List<(ToggleButton Button, T Value)>();
        foreach (var (value, label) in choices)
        {
            var chip = new ToggleButton { Content = label, IsChecked = EqualityComparer<T>.Default.Equals(value, current), Margin = new Thickness(0, 0, 6, 6) };
            chip.SetResourceReference(FrameworkElement.StyleProperty, "Pley.ChoiceChip");
            AutomationProperties.SetName(chip, $"{name} : {label}");
            var picked = value;
            chip.Click += (_, _) =>
            {
                foreach (var (other, otherValue) in buttons) other.IsChecked = EqualityComparer<T>.Default.Equals(otherValue, picked);
                chosen(picked);
            };
            buttons.Add((chip, value));
            panel.Children.Add(chip);
        }
        return panel;
    }

    /// <summary>Un message d’état (réussite, information) dans le style Pley.</summary>
    public static FrameworkElement Message(PleyMessageKind kind, string title, string? detail = null) =>
        Spaced(PleyTheme.Message(kind, title, detail));

    public static SolidColorBrush BrushOf(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
}
