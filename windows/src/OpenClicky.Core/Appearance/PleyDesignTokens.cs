// The colour tokens of the shared Pley components (Mission 8, refonte visuelle, 2 December 2026) and the text pairs
// they must keep readable. The same values are the brushes of Theme/PleyComponents.xaml in OpenClicky.Windows; the
// gallery probe (--pley-smoke-gallery) checks that both agree, and the tests check every pair's contrast (WCAG 2.1).
// The 0.12.6 tokens (Pley.Surface, Pley.Text…) are listed with their values too, never changed here.

namespace OpenClicky.Core.Appearance;

public static class PleyDesignTokens
{
    /// <summary>The 0.12.6 tokens of Theme/PleyPremium.xaml that the components draw on (values unchanged).</summary>
    public static IReadOnlyDictionary<string, string> Base { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Pley.Surface"] = "#17161E",
        ["Pley.Surface.Raised"] = "#211F2B",
        ["Pley.Surface.Hover"] = "#292635",
        ["Pley.Border"] = "#454050",
        ["Pley.Border.Selected"] = "#9888AB",
        ["Pley.Divider"] = "#302C3C",
        ["Pley.Text"] = "#F5F2FC",
        ["Pley.Text.Secondary"] = "#BBB4CD",
        ["Pley.Text.Tertiary"] = "#8F88A3",
        ["Pley.Accent"] = "#C5ACFF",
        ["Pley.Selection"] = "#39304F",
        ["Pley.Focus"] = "#D6C4FF",
    };

    /// <summary>The colour tokens added with the components (new keys only, in Theme/PleyComponents.xaml).</summary>
    public static IReadOnlyDictionary<string, string> Components { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Pley.Accent.Fill"] = "#C5ACFF",
        ["Pley.Accent.Fill.Hover"] = "#D6C4FF",
        ["Pley.Accent.OnFill"] = "#17161E",
        ["Pley.Danger"] = "#F07A7E",
        ["Pley.Danger.Fill"] = "#C93A45",
        ["Pley.Danger.Fill.Hover"] = "#B02C38",
        ["Pley.Danger.OnFill"] = "#FFFFFF",
        ["Pley.Danger.Surface"] = "#2C1A22",
        ["Pley.Warning"] = "#F2B35B",
        ["Pley.Warning.Surface"] = "#2B2419",
        ["Pley.Success"] = "#7FD8A6",
        ["Pley.Success.Surface"] = "#18291F",
        ["Pley.Info.Surface"] = "#262036",
        ["Pley.Overlay.Scrim"] = "#99000000",
    };

    /// <summary>A text colour on a background, and the contrast it needs (4.5 for body text, 3 for large text and icons).</summary>
    public sealed record TextPair(string Foreground, string Background, double Minimum);

    /// <summary>Every text and icon pairing the components draw (graphite theme).</summary>
    public static IReadOnlyList<TextPair> Pairs { get; } =
    [
        new("Pley.Text", "Pley.Surface", 4.5),
        new("Pley.Text", "Pley.Surface.Raised", 4.5),
        new("Pley.Text", "Pley.Surface.Hover", 4.5),
        new("Pley.Text", "Pley.Selection", 4.5),
        new("Pley.Text.Secondary", "Pley.Surface", 4.5),
        new("Pley.Text.Secondary", "Pley.Surface.Raised", 4.5),
        new("Pley.Text.Secondary", "Pley.Surface.Hover", 4.5),
        new("Pley.Text.Tertiary", "Pley.Surface", 4.5),
        new("Pley.Accent", "Pley.Surface", 4.5),
        new("Pley.Accent", "Pley.Surface.Raised", 4.5),
        new("Pley.Accent.OnFill", "Pley.Accent.Fill", 4.5),
        new("Pley.Accent.OnFill", "Pley.Accent.Fill.Hover", 4.5),
        new("Pley.Danger", "Pley.Surface", 4.5),
        new("Pley.Danger", "Pley.Danger.Surface", 4.5),
        new("Pley.Danger.OnFill", "Pley.Danger.Fill", 4.5),
        new("Pley.Danger.OnFill", "Pley.Danger.Fill.Hover", 4.5),
        new("Pley.Text", "Pley.Danger.Surface", 4.5),
        new("Pley.Warning", "Pley.Warning.Surface", 4.5),
        new("Pley.Text", "Pley.Warning.Surface", 4.5),
        new("Pley.Success", "Pley.Success.Surface", 4.5),
        new("Pley.Text", "Pley.Success.Surface", 4.5),
        new("Pley.Accent", "Pley.Info.Surface", 4.5),
        new("Pley.Text", "Pley.Info.Surface", 4.5),
        new("Pley.Focus", "Pley.Surface", 3),
        new("Pley.Border.Selected", "Pley.Surface", 3),
    ];

    /// <summary>A token's value, from the components first, then the 0.12.6 tokens.</summary>
    public static string Value(string key) =>
        Components.TryGetValue(key, out var value) ? value
        : Base.TryGetValue(key, out value) ? value
        : throw new KeyNotFoundException($"Unknown Pley token: {key}");
}
