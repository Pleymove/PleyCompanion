// Contrast between two colours, as WCAG 2.1 defines it (relative luminance, ratio from 1 to 21). Used by the tests of
// the Pley design tokens and by the gallery probe, so that a new colour never makes a text unreadable.

using System.Globalization;

namespace OpenClicky.Core.Appearance;

public readonly record struct Rgba(byte A, byte R, byte G, byte B)
{
    /// <summary>Reads "#RGB", "#RRGGBB" or "#AARRGGBB" (the XAML forms). Throws on anything else.</summary>
    public static Rgba Parse(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        var digits = hex.StartsWith('#') ? hex[1..] : hex;
        if (digits.Length == 3) digits = string.Concat(digits.Select(c => new string(c, 2)));
        if (digits.Length == 6) digits = "FF" + digits;
        if (digits.Length != 8 || !uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            throw new FormatException($"Not a colour: {hex}");
        return new Rgba((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    /// <summary>This colour drawn over an opaque background (alpha blending).</summary>
    public Rgba Over(Rgba background)
    {
        if (A == 255) return this;
        var alpha = A / 255.0;
        byte Mix(byte top, byte bottom) => (byte)Math.Round(top * alpha + bottom * (1 - alpha));
        return new Rgba(255, Mix(R, background.R), Mix(G, background.G), Mix(B, background.B));
    }

    public override string ToString() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}

public static class ColorContrast
{
    /// <summary>WCAG relative luminance of an opaque colour, from 0 (black) to 1 (white).</summary>
    public static double Luminance(Rgba color)
    {
        static double Channel(byte value)
        {
            var c = value / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    /// <summary>The contrast ratio of a foreground on a background (1 to 21). A translucent foreground is blended first.</summary>
    public static double Ratio(Rgba foreground, Rgba background)
    {
        var opaqueBackground = background with { A = 255 };
        var a = Luminance(foreground.Over(opaqueBackground));
        var b = Luminance(opaqueBackground);
        var (light, dark) = a >= b ? (a, b) : (b, a);
        return (light + 0.05) / (dark + 0.05);
    }

    public static double Ratio(string foreground, string background) => Ratio(Rgba.Parse(foreground), Rgba.Parse(background));
}
