// How the pointer looks (2026-11-01): its colour and its shape, chosen in Settings → Clicky → Pointer. The pointer
// keeps its glow and its flights whatever it looks like; only the drawing of the mark changes. PleyCompanion 0.13.0 adds
// its own look, the Éclat (a notched violet dart with a sparkle), and the Pley violet; new profiles start with both
// (PointerLookDefaults) while existing profiles keep what they had.

namespace OpenClicky.Core.Pointing;

public enum PointerStyle
{
    /// <summary>The rounded triangle OpenClicky has always had.</summary>
    Triangle,
    /// <summary>A classic mouse-pointer arrow.</summary>
    Arrow,
    /// <summary>A filled dot, like a laser pointer.</summary>
    Dot,
    /// <summary>A hollow ring around what it points at.</summary>
    Ring,
    /// <summary>PleyCompanion's own pointer (0.13.0): a notched dart in the Pley violet gradient, outlined in graphite,
    /// with a four-point sparkle. Kept last so the stored and default values of the other shapes do not move.</summary>
    Eclat,
}

public static class PointerLook
{
    public const string ColorPreferenceKey = "pointer.color";
    public const string StylePreferenceKey = "pointer.style";
    /// <summary>What a missing or unknown colour reads as: the red OpenClicky has always used. New profiles get the Pley
    /// violet written explicitly instead (PointerLookDefaults), so this fallback never changes an existing pointer.</summary>
    public const string DefaultColor = "red";
    public const string DefaultColorHex = "#F0452B";
    /// <summary>The Pley violet (Pley.Accent).</summary>
    public const string PleyVioletColor = "violet";

    /// <summary>The colours on offer, by name, the Pley violet first.</summary>
    public static IReadOnlyList<(string Name, string Hex, string Title)> Colors { get; } =
    [
        (PleyVioletColor, "#C5ACFF", "Violet Pley"),
        ("red", DefaultColorHex, "Rouge"), ("blue", "#2F6BFF", "Bleu"), ("green", "#25A55F", "Vert"), ("purple", "#7C5CD6", "Pourpre"),
        ("orange", "#F28C28", "Orange"), ("pink", "#E85D9C", "Rose"), ("teal", "#14A3A3", "Turquoise"), ("yellow", "#E8B400", "Jaune"),
        ("black", "#1E2230", "Noir"), ("white", "#F4F5F7", "Blanc"),
    ];

    /// <summary>The shapes on offer, the Éclat first. An unknown stored value reads as the triangle (default(PointerStyle)).</summary>
    public static IReadOnlyList<PointerStyle> Styles { get; } =
        [PointerStyle.Eclat, PointerStyle.Triangle, PointerStyle.Arrow, PointerStyle.Dot, PointerStyle.Ring];

    /// <summary>The colour's hex for a stored name (or a stored "#RRGGBB"); the default red for anything else.</summary>
    public static string HexFor(string? stored)
    {
        if (stored is { Length: 7 } hex && hex[0] == '#' && hex[1..].All(Uri.IsHexDigit)) return hex.ToUpperInvariant();
        return Colors.FirstOrDefault(color => string.Equals(color.Name, stored?.Trim(), StringComparison.OrdinalIgnoreCase)).Hex ?? DefaultColorHex;
    }

    public static string RawValue(this PointerStyle style) => style.ToString().ToLowerInvariant();

    public static PointerStyle StyleFrom(string? stored) =>
        Styles.FirstOrDefault(style => string.Equals(style.RawValue(), stored?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Title(this PointerStyle style) => style switch
    {
        PointerStyle.Eclat => "Éclat",
        PointerStyle.Arrow => "Flèche",
        PointerStyle.Dot => "Point",
        PointerStyle.Ring => "Anneau",
        _ => "Triangle",
    };
}
