// The units the calculator converts between, with their French and English names. Everything is a fixed table:
// no currency (it would need the network), no unit typed by the person is ever looked up anywhere else.
//
// A unit is found by its exact spelling first ("J" joule, "j" jour), then without case, accents or spaces
// ("KM", "kilomètre", "° C"), then without the final s of each word ("kilomètres", "mètres carrés"). Two units that would share a
// relaxed spelling keep only their exact one.
// Data units: Ko, Mo, Go and kB, MB, GB are powers of 1000; Kio, Mio, Gio and KiB, MiB, GiB powers of 1024.

using System.Globalization;
using System.Text;

namespace OpenClicky.Core.Calculation;

/// <summary>A unit: Value in the dimension's base unit = value × Factor + Offset (the offset is for temperatures).</summary>
/// <param name="Symbol">How results are written, unless the person typed one of <see cref="Symbols"/>.</param>
public sealed record CalculatorUnit(string Symbol, string Dimension, double Factor, double Offset = 0)
{
    /// <summary>The symbols written as typed ("MB" stays "MB", "Mo" stays "Mo"); names are written as <see cref="Symbol"/>.</summary>
    public IReadOnlyList<string> Symbols { get; init; } = [Symbol];

    public double ToBase(double value) => value * Factor + Offset;

    public double FromBase(double value) => (value - Offset) / Factor;
}

public static class CalculatorUnits
{
    public const string Length = "Longueur";
    public const string Mass = "Masse";
    public const string Volume = "Volume";
    public const string Area = "Surface";
    public const string Time = "Durée";
    public const string Speed = "Vitesse";
    public const string Data = "Données";
    public const string Temperature = "Température";
    public const string Energy = "Énergie";
    public const string Angle = "Angle";

    private static readonly Dictionary<string, CalculatorUnit> Exact = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, CalculatorUnit?> Relaxed = new(StringComparer.Ordinal);
    private static readonly List<CalculatorUnit> All = [];

    static CalculatorUnits()
    {
        // Length (metre).
        Add(Length, 1e-9, "nm", "nanomètre");
        Add(Length, 1e-6, "µm|μm", "um", "micromètre", "micron");
        Add(Length, 1e-3, "mm", "millimètre");
        Add(Length, 1e-2, "cm", "centimètre");
        Add(Length, 1e-1, "dm", "décimètre");
        Add(Length, 1, "m", "mètre", "meter", "metre");
        Add(Length, 1e3, "km", "kilomètre", "kilometer");
        Add(Length, 0.0254, "in", "pouce", "inch", "inches", "\"", "″");
        Add(Length, 0.3048, "ft", "pied", "foot", "feet", "′");
        Add(Length, 0.9144, "yd", "yard");
        Add(Length, 1609.344, "mi", "mile");
        Add(Length, 1852, "nmi", "mille marin", "nautical mile");

        // Mass (kilogram).
        Add(Mass, 1e-6, "mg", "milligramme", "milligram");
        Add(Mass, 1e-3, "g", "gramme", "gram");
        Add(Mass, 1, "kg", "kilogramme", "kilogram", "kilo");
        Add(Mass, 1e3, "t", "tonne", "ton");
        Add(Mass, 0.45359237, "lb|lbs", "livre", "pound");
        Add(Mass, 0.028349523125, "oz", "once", "ounce");

        // Volume (litre).
        Add(Volume, 1e-3, "ml|mL", "millilitre", "milliliter", "cm³", "cm3");
        Add(Volume, 1e-2, "cl|cL", "centilitre");
        Add(Volume, 1e-1, "dl|dL", "décilitre");
        Add(Volume, 1, "l|L", "litre", "liter", "dm³", "dm3");
        Add(Volume, 1e3, "m³|m3", "mètre cube");
        Add(Volume, 3.785411784, "gal", "gallon");
        Add(Volume, 0.0295735295625, "fl oz|floz", "fluid ounce");

        // Area (square metre).
        Add(Area, 1e-6, "mm²|mm2");
        Add(Area, 1e-4, "cm²|cm2");
        Add(Area, 1, "m²|m2", "mètre carré");
        Add(Area, 1e2, "are");
        Add(Area, 1e4, "ha", "hectare");
        Add(Area, 1e6, "km²|km2", "kilomètre carré");
        Add(Area, 0.09290304, "ft²|ft2", "pied carré");
        Add(Area, 4046.8564224, "acre");

        // Time (second).
        Add(Time, 1e-3, "ms", "milliseconde", "millisecond");
        Add(Time, 1, "s", "sec", "seconde", "second");
        Add(Time, 60, "min", "mn", "minute");
        Add(Time, 3600, "h", "hr", "heure", "hour");
        Add(Time, 86400, "j", "jour", "day", "d");
        Add(Time, 604800, "sem", "semaine", "week", "wk");
        Add(Time, 31557600 / 12.0, "mois", "month");
        Add(Time, 31557600, "an", "année", "year", "yr");

        // Speed (metre per second).
        Add(Speed, 1, "m/s");
        Add(Speed, 1 / 3.6, "km/h", "kmh", "kph");
        Add(Speed, 0.44704, "mph");
        Add(Speed, 1852 / 3600.0, "nd|kn|kt", "nœud", "noeud", "knot");

        // Data (byte).
        Add(Data, 0.125, "bit");
        Add(Data, 1, "o|B", "octet", "byte");
        Add(Data, 1e3, "Ko|kB|KB", "kilooctet", "kilobyte");
        Add(Data, 1e6, "Mo|MB", "mégaoctet", "megabyte");
        Add(Data, 1e9, "Go|GB", "gigaoctet", "gigabyte");
        Add(Data, 1e12, "To|TB", "téraoctet", "terabyte");
        Add(Data, 1024, "Kio|KiB", "kibioctet");
        Add(Data, 1024.0 * 1024, "Mio|MiB", "mébioctet");
        Add(Data, 1024.0 * 1024 * 1024, "Gio|GiB", "gibioctet");
        Add(Data, 1024.0 * 1024 * 1024 * 1024, "Tio|TiB", "tébioctet");

        // Temperature (kelvin).
        Add(Temperature, 1, 273.15, "°C", "C", "celsius", "degré celsius");
        Add(Temperature, 5 / 9.0, 459.67 * 5 / 9.0, "°F", "F", "fahrenheit", "degré fahrenheit");
        Add(Temperature, 1, 0, "K", "kelvin");

        // Energy (joule).
        Add(Energy, 1, "J", "joule");
        Add(Energy, 1e3, "kJ", "kilojoule");
        Add(Energy, 4.184, "cal", "calorie");
        Add(Energy, 4184, "kcal", "kilocalorie");
        Add(Energy, 3600, "Wh", "wattheure");
        Add(Energy, 3.6e6, "kWh", "kilowattheure");

        // Angle (radian).
        Add(Angle, 1, "rad", "radian");
        Add(Angle, Math.PI / 180, "°", "deg", "degré", "degree");
        Add(Angle, Math.PI / 200, "grad", "gon", "grade");
        Add(Angle, 2 * Math.PI, "tr", "tour", "turn");
    }

    /// <summary>Every unit, for the documentation and the tests.</summary>
    public static IReadOnlyList<CalculatorUnit> Units => All;

    /// <summary>The unit with this name or symbol, or null when there is none (or the name could mean two units).</summary>
    public static CalculatorUnit? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var text = name.Trim();
        if (Exact.TryGetValue(text, out var exact)) return exact;
        var relaxed = Relax(text);
        if (Relaxed.TryGetValue(relaxed, out var unit)) return unit;
        // Plurals: "kilomètres", "mètres carrés", "pieds".
        var singular = Relax(string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Length > 2 && word.EndsWith('s') ? word[..^1] : word)));
        return singular != relaxed && Relaxed.TryGetValue(singular, out var singularUnit) ? singularUnit : null;
    }

    private static void Add(string dimension, double factor, string symbols, params string[] names) =>
        Add(dimension, factor, 0, symbols, names);

    /// <summary>How to write the unit the person typed as <paramref name="typed"/>: their symbol, or the unit's own.</summary>
    public static string Spelling(CalculatorUnit unit, string typed)
    {
        var text = typed.Trim();
        return unit.Symbols.Contains(text, StringComparer.Ordinal) ? text : unit.Symbol;
    }

    /// <param name="symbols">« Mo|MB »: the unit's symbols, separated by |, the first one being its usual symbol.</param>
    private static void Add(string dimension, double factor, double offset, string symbols, params string[] names)
    {
        var spellings = symbols.Split('|');
        var unit = new CalculatorUnit(spellings[0], dimension, factor, offset) { Symbols = spellings };
        All.Add(unit);
        foreach (var name in spellings.Concat(names))
        {
            if (!Exact.TryAdd(name, unit)) throw new InvalidOperationException($"Calculator unit {name} is defined twice.");
            var relaxed = Relax(name);
            // Two units with the same relaxed spelling ("J" joule and "j" jour): only their exact spellings count.
            if (Relaxed.TryGetValue(relaxed, out var other)) { if (other != unit) Relaxed[relaxed] = null; }
            else Relaxed[relaxed] = unit;
        }
    }

    /// <summary>Lower case, without accents or spaces, ² and ³ as 2 and 3, µ as u: "Kilomètre²" → "kilometre2".</summary>
    private static string Relax(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var letter in name.Normalize(NormalizationForm.FormD))
        {
            if (char.IsWhiteSpace(letter) || CharUnicodeInfo.GetUnicodeCategory(letter) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(letter switch
            {
                '²' => '2',
                '³' => '3',
                'µ' or 'μ' => 'u',
                _ => char.ToLowerInvariant(letter),
            });
        }
        return builder.ToString();
    }
}
