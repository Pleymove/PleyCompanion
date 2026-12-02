using System.Windows;
using System.Windows.Media;

namespace OpenClicky.Windows.Theme;

/// <summary>Inherited motion preference; consumers can opt into the same premium resources.</summary>
public static class PleyAppearance
{
    public static readonly DependencyProperty MotionEnabledProperty = DependencyProperty.RegisterAttached(
        "MotionEnabled", typeof(bool), typeof(PleyAppearance), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetMotionEnabled(DependencyObject target) => (bool)target.GetValue(MotionEnabledProperty);
    public static void SetMotionEnabled(DependencyObject target, bool value) => target.SetValue(MotionEnabledProperty, value);

    internal static void Apply(FrameworkElement target, bool reduceMotion = false) =>
        Apply(target, reduceMotion, SystemParameters.HighContrast);

    /// <summary>
    /// The same with high contrast given: the gallery probe draws the components as a high-contrast theme would, on a
    /// runner that has none. The 0.12.6 keys keep their system colours; the component keys of PleyComponents.xaml
    /// (Mission 8) and Pley.Text.Tertiary get theirs too, so that nothing stays graphite or violet in high contrast.
    /// </summary>
    internal static void Apply(FrameworkElement target, bool reduceMotion, bool highContrast)
    {
        SetMotionEnabled(target, !reduceMotion && SystemParameters.ClientAreaAnimation && !highContrast);
        string[] keys = ["Pley.Surface", "Pley.Surface.Raised", "Pley.Surface.Hover", "Pley.Border", "Pley.Divider",
            "Pley.Text", "Pley.Text.Secondary", "Pley.Accent", "Pley.Selection", "Pley.Focus", "Pley.Border.Selected"];
        Brush[] contrast = [SystemColors.WindowBrush, SystemColors.WindowBrush, SystemColors.ControlBrush,
            SystemColors.WindowTextBrush, SystemColors.WindowTextBrush, SystemColors.WindowTextBrush,
            SystemColors.WindowTextBrush, SystemColors.WindowTextBrush, SystemColors.HighlightBrush, SystemColors.HighlightBrush, SystemColors.HighlightTextBrush];
        for (int i = 0; i < keys.Length; i++)
            if (highContrast) target.Resources[keys[i]] = contrast[i];
            else target.Resources.Remove(keys[i]);
        foreach (var (key, brush) in ComponentContrast())
            if (highContrast) target.Resources[key] = brush;
            else target.Resources.Remove(key);
        if (highContrast) target.Resources["Pley.SelectedText"] = SystemColors.HighlightTextBrush;
        else target.Resources["Pley.SelectedText"] = target.FindResource("Pley.Text");
    }

    /// <summary>The system colour of each component key in high contrast: fills are the highlight, text is the window text.</summary>
    internal static IEnumerable<(string Key, Brush Brush)> ComponentContrast() =>
    [
        ("Pley.Text.Tertiary", SystemColors.WindowTextBrush),
        ("Pley.Accent.Fill", SystemColors.HighlightBrush),
        ("Pley.Accent.Fill.Hover", SystemColors.HighlightBrush),
        ("Pley.Accent.OnFill", SystemColors.HighlightTextBrush),
        ("Pley.Danger", SystemColors.WindowTextBrush),
        ("Pley.Danger.Fill", SystemColors.HighlightBrush),
        ("Pley.Danger.Fill.Hover", SystemColors.HighlightBrush),
        ("Pley.Danger.OnFill", SystemColors.HighlightTextBrush),
        ("Pley.Danger.Surface", SystemColors.WindowBrush),
        ("Pley.Warning", SystemColors.WindowTextBrush),
        ("Pley.Warning.Surface", SystemColors.WindowBrush),
        ("Pley.Success", SystemColors.WindowTextBrush),
        ("Pley.Success.Surface", SystemColors.WindowBrush),
        ("Pley.Info.Surface", SystemColors.WindowBrush),
    ];
}
