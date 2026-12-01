// The fonts of written text (Mission 1 of 1 December 2026): Inter, compiled into the app (Assets/Fonts, SIL OFL 1.1),
// and the Windows 11 faces. A note's font choice (Core NoteFonts) names families; « Inter » there means the embedded
// copy, found through the app's resources, with Segoe UI Variable behind it for any character it lacks.

using System.Windows;
using System.Windows.Media;
using OpenClicky.Core.Notes;

namespace OpenClicky.Windows.Theme;

internal static class PleyFonts
{
    private static readonly Uri ResourceBase = new("pack://application:,,,/");
    private const string InterLocation = "./Assets/Fonts/#Inter";
    private static readonly Dictionary<string, FontFamily> cache = new(StringComparer.Ordinal);

    /// <summary>A note font choice's families as a WPF family, with Inter taken from the app's resources.</summary>
    public static FontFamily Family(NoteFonts.Choice choice) => Family(choice.Families);

    public static FontFamily Family(string families)
    {
        lock (cache)
        {
            if (cache.TryGetValue(families, out var known)) return known;
            var names = families.Split(',').Select(name => name.Trim()).Where(name => name.Length > 0)
                .Select(name => name == "Inter" ? InterLocation : name);
            var family = new FontFamily(ResourceBase, string.Join(", ", names));
            cache[families] = family;
            return family;
        }
    }

    /// <summary>
    /// The family for headings: Segoe UI Variable's « Display » cut for the Windows faces (drawn for large sizes), the
    /// same family otherwise (Inter's static files carry their weights).
    /// </summary>
    public static FontFamily HeadingFamily(NoteFonts.Choice choice) =>
        choice.Families.StartsWith("Segoe UI Variable Text", StringComparison.Ordinal)
            ? Family("Segoe UI Variable Display, Segoe UI")
            : Family(choice);

    /// <summary>Code and commands.</summary>
    public static FontFamily Code { get; } = new("Cascadia Mono, Cascadia Code, Consolas, Courier New");

    /// <summary>
    /// The real weights Inter brings (not synthesised): Regular, Medium, SemiBold, Bold, and an Italic. The Windows
    /// probe reads this to check that the embedded font is found.
    /// </summary>
    public static IReadOnlyList<string> InterFaces()
    {
        var family = Family("Inter");
        return family.GetTypefaces()
            .Where(typeface => typeface.TryGetGlyphTypeface(out var glyphs) && glyphs.FamilyNames.Values.Any(name => name.StartsWith("Inter", StringComparison.Ordinal)))
            .Select(typeface => $"{typeface.Weight}/{typeface.Style}")
            .Distinct()
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
    }
}
