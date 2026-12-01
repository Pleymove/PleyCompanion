// How the calculator writes numbers: French notation (decimal comma, thin spaces between thousands) for the title,
// the same without spaces for the copy, and a decimal point for the international copy. Never the machine's culture,
// so a result reads the same on every PC and pastes as a number in French software.

using System.Globalization;

namespace OpenClicky.Core.Calculation;

public static class CalculatorFormat
{
    /// <summary>The narrow no-break space of French typography, between groups of three digits.</summary>
    public const char GroupSeparator = ' ';

    /// <summary>Beyond these magnitudes the number is written with an exponent (« 1,5E+20 »).</summary>
    private const double LargeLimit = 1e15;
    private const double SmallLimit = 1e-9;

    /// <summary>
    /// The number rounded to <paramref name="significant"/> significant digits, never rounding its integer part,
    /// without trailing zeros. Also hides binary noise: 0,1 + 0,2 is written 0,3.
    /// </summary>
    public static string Number(double value, int significant, bool grouped, char decimalSeparator = ',')
    {
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        if (value == 0) return "0";
        var magnitude = Math.Abs(value);
        if (magnitude >= LargeLimit || magnitude < SmallLimit) return Scientific(value, significant, decimalSeparator);

        var exponent = (int)Math.Floor(Math.Log10(magnitude));
        var decimals = Math.Clamp(significant - exponent - 1, 0, 27);
        var rounded = Math.Round((decimal)value, decimals, MidpointRounding.AwayFromZero);
        if (rounded == 0) return "0";
        var text = rounded.ToString("0.###########################", CultureInfo.InvariantCulture);
        var negative = text.StartsWith('-');
        if (negative) text = text[1..];
        var point = text.IndexOf('.');
        var integer = point < 0 ? text : text[..point];
        var fraction = point < 0 ? "" : text[(point + 1)..];
        if (grouped && integer.Length > 3) integer = Group(integer);
        return (negative ? "-" : "") + integer + (fraction.Length > 0 ? decimalSeparator + fraction : "");
    }

    private static string Group(string digits)
    {
        var builder = new System.Text.StringBuilder(digits.Length + digits.Length / 3);
        for (var index = 0; index < digits.Length; index++)
        {
            if (index > 0 && (digits.Length - index) % 3 == 0) builder.Append(GroupSeparator);
            builder.Append(digits[index]);
        }
        return builder.ToString();
    }

    private static string Scientific(double value, int significant, char decimalSeparator)
    {
        var format = "0." + new string('#', Math.Max(1, significant - 1)) + "E+0";
        var text = value.ToString(format, CultureInfo.InvariantCulture);
        return decimalSeparator == '.' ? text : text.Replace('.', decimalSeparator);
    }
}
