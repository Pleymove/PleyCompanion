// The automatic text colour of a note without a background follows what is behind the note: light text with a dark
// halo over a dark page, dark text with a light halo over a light page. Windows reads a thin band of pixels just
// around the note (never under the note's own text), averages their luminance here and forgets them. Nothing is
// stored or sent. Two thresholds keep the text from flickering when the backdrop sits in between.

namespace OpenClicky.Core.Notes;

public static class NoteBackdrop
{
    /// <summary>The dark text colour used over a light backdrop (the « Noir » choice).</summary>
    public const string DarkText = "#16151C";

    /// <summary>Above this average luminance, light text turns dark.</summary>
    public const double DarkTextFrom = 0.40;

    /// <summary>Below this average luminance, dark text turns light again.</summary>
    public const double LightTextBelow = 0.25;

    private static readonly double[] Linear = Enumerable.Range(0, 256)
        .Select(c => { var s = c / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); })
        .ToArray();

    /// <summary>Sum and count of the relative luminance of 32-bit BGRA pixels (every <paramref name="step"/>-th pixel).</summary>
    public static (double Sum, int Count) Accumulate(ReadOnlySpan<byte> bgra, int step = 1)
    {
        if (step < 1) step = 1;
        double sum = 0;
        var count = 0;
        for (var index = 0; index + 3 < bgra.Length; index += 4 * step)
        {
            sum += 0.0722 * Linear[bgra[index]] + 0.7152 * Linear[bgra[index + 1]] + 0.2126 * Linear[bgra[index + 2]];
            count++;
        }
        return (sum, count);
    }

    /// <summary>Whether the automatic text should be dark over a backdrop of this average luminance.</summary>
    public static bool WantsDarkText(double backdropLuminance, bool darkTextNow) =>
        darkTextNow ? backdropLuminance >= LightTextBelow : backdropLuminance >= DarkTextFrom;
}
