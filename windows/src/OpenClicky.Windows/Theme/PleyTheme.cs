// The way into the shared Pley components (Mission 8, refonte visuelle, 2 December 2026): load
// Theme/PleyComponents.xaml (which merges PleyPremium.xaml) on a window built in code, and build the two composite
// components that a style alone cannot give, a message (icon, title, explanation, action) and a notification's content.
// A XAML window merges "../Theme/PleyComponents.xaml" itself. Reference: windows/docs/pley-design-system.md.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace OpenClicky.Windows.Theme;

/// <summary>What a message or a notification says: its glyph, its colours and its name for screen readers.</summary>
public enum PleyMessageKind
{
    Info,
    Success,
    Warning,
    Error,
}

public static class PleyTheme
{
    /// <summary>The components dictionary, as a pack URI of this assembly.</summary>
    public static Uri ComponentsUri { get; } =
        new($"pack://application:,,,/{typeof(PleyTheme).Assembly.GetName().Name};component/Theme/PleyComponents.xaml", UriKind.Absolute);

    /// <summary>A new copy of the components (and of the 0.12.6 Pley.* keys they merge).</summary>
    public static ResourceDictionary LoadComponents() => new() { Source = ComponentsUri };

    /// <summary>
    /// Gives a window or a panel built in code the components, then the high-contrast and motion preferences
    /// (PleyAppearance). Call PleyAppearance.Apply again when the system colours or the preference change.
    /// </summary>
    public static void Install(FrameworkElement target, bool reduceMotion = false)
    {
        target.Resources.MergedDictionaries.Add(LoadComponents());
        PleyAppearance.Apply(target, reduceMotion);
    }

    /// <summary>A style of the components, found from an element that has them.</summary>
    public static Style Style(FrameworkElement scope, string key) => (Style)scope.FindResource(key);

    public static string Glyph(PleyMessageKind kind) => kind switch
    {
        PleyMessageKind.Success => "",
        PleyMessageKind.Warning => "",
        PleyMessageKind.Error => "",
        _ => "",
    };

    /// <summary>The French word a screen reader says before the title.</summary>
    public static string SpokenKind(PleyMessageKind kind) => kind switch
    {
        PleyMessageKind.Success => "Réussi",
        PleyMessageKind.Warning => "Attention",
        PleyMessageKind.Error => "Erreur",
        _ => "Information",
    };

    private static string AccentKey(PleyMessageKind kind) => kind switch
    {
        PleyMessageKind.Success => "Pley.Success",
        PleyMessageKind.Warning => "Pley.Warning",
        PleyMessageKind.Error => "Pley.Danger",
        _ => "Pley.Accent",
    };

    private static string StyleKey(PleyMessageKind kind) => kind switch
    {
        PleyMessageKind.Success => "Pley.Message.Success",
        PleyMessageKind.Warning => "Pley.Message.Warning",
        PleyMessageKind.Error => "Pley.Message.Error",
        _ => "Pley.Message",
    };

    /// <summary>
    /// A message inside a window: what happened (title), why and what to do (detail), and an optional action. Write
    /// both in plain French, without codes or exception text: « Le modèle n’a pas pu être téléchargé » then « Vérifiez
    /// votre connexion, puis réessayez. Vos réglages n’ont pas changé. »
    /// </summary>
    public static Border Message(PleyMessageKind kind, string title, string? detail = null, UIElement? action = null)
    {
        var border = new Border();
        border.SetResourceReference(FrameworkElement.StyleProperty, StyleKey(kind));
        border.Child = Body(kind, title, detail, action, closeButton: null);
        System.Windows.Automation.AutomationProperties.SetName(border, $"{SpokenKind(kind)} : {title}");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(border,
            kind == PleyMessageKind.Error ? System.Windows.Automation.AutomationLiveSetting.Assertive : System.Windows.Automation.AutomationLiveSetting.Polite);
        return border;
    }

    /// <summary>The body of a notification (PleyToast shows it in its own window; the gallery draws it in place).</summary>
    public static Border ToastContent(PleyMessageKind kind, string title, string? detail, UIElement? action, ButtonBase? closeButton)
    {
        var border = new Border();
        border.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Toast");
        border.Child = Body(kind, title, detail, action, closeButton);
        System.Windows.Automation.AutomationProperties.SetName(border, $"{SpokenKind(kind)} : {title}");
        return border;
    }

    /// <summary>A button of the components, with its text (or glyph for Pley.Button.Icon) and its spoken name.</summary>
    public static Button MakeButton(string styleKey, string content, string? spokenName = null)
    {
        var button = new Button { Content = content };
        button.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
        if (spokenName is not null) System.Windows.Automation.AutomationProperties.SetName(button, spokenName);
        return button;
    }

    private static Grid Body(PleyMessageKind kind, string title, string? detail, UIElement? action, ButtonBase? closeButton)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new TextBlock { Text = Glyph(kind), FontSize = 16, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 1, 0, 0) };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "Pley.Icons");
        icon.SetResourceReference(TextBlock.ForegroundProperty, AccentKey(kind));
        grid.Children.Add(icon);

        var text = new StackPanel();
        var heading = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        heading.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Body");
        heading.FontWeight = FontWeights.SemiBold;
        text.Children.Add(heading);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            var explanation = new TextBlock { Text = detail, Margin = new Thickness(0, 3, 0, 0) };
            explanation.SetResourceReference(FrameworkElement.StyleProperty, "Pley.Body.Secondary");
            text.Children.Add(explanation);
        }
        if (action is not null)
        {
            if (action is FrameworkElement element) element.HorizontalAlignment = HorizontalAlignment.Left;
            var holder = new ContentControl { Content = action, Margin = new Thickness(0, 10, 0, 0), Focusable = false, HorizontalAlignment = HorizontalAlignment.Left };
            text.Children.Add(holder);
        }
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        if (closeButton is not null)
        {
            closeButton.Margin = new Thickness(6, -4, 0, 0);
            closeButton.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(closeButton, 2);
            grid.Children.Add(closeButton);
        }
        return grid;
    }
}
