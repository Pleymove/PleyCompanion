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

    internal static void Apply(FrameworkElement target, bool reduceMotion = false)
    {
        SetMotionEnabled(target, !reduceMotion && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast);
        string[] keys = ["Pley.Surface", "Pley.Surface.Raised", "Pley.Surface.Hover", "Pley.Border", "Pley.Divider",
            "Pley.Text", "Pley.Text.Secondary", "Pley.Accent", "Pley.Selection", "Pley.Focus", "Pley.Border.Selected"];
        Brush[] contrast = [SystemColors.WindowBrush, SystemColors.WindowBrush, SystemColors.ControlBrush,
            SystemColors.WindowTextBrush, SystemColors.WindowTextBrush, SystemColors.WindowTextBrush,
            SystemColors.WindowTextBrush, SystemColors.WindowTextBrush, SystemColors.HighlightBrush, SystemColors.HighlightBrush, SystemColors.HighlightTextBrush];
        for (int i = 0; i < keys.Length; i++)
            if (SystemParameters.HighContrast) target.Resources[keys[i]] = contrast[i];
            else target.Resources.Remove(keys[i]);
        if (SystemParameters.HighContrast) target.Resources["Pley.SelectedText"] = SystemColors.HighlightTextBrush;
        else target.Resources["Pley.SelectedText"] = target.FindResource("Pley.Text");
    }
}
