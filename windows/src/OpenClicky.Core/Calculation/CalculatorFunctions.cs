// The calculator's functions: a fixed list of pure System.Math calls, in French and English. Nothing else can be called.
// Arguments are separated by « ; » (French spreadsheets) or by « , » followed by a space: max(1; 2), max(1, 2).
// Trigonometry works in radians; write 30° for degrees: sin(30°).

namespace OpenClicky.Core.Calculation;

internal sealed record CalculatorFunction(int MinArguments, int MaxArguments, Func<IReadOnlyList<double>, double> Body)
{
    public double Apply(IReadOnlyList<double> arguments)
    {
        if (arguments.Count < MinArguments || arguments.Count > MaxArguments) throw new ArithmeticException("Wrong argument count.");
        return Body(arguments);
    }
}

internal static class CalculatorFunctions
{
    private const int MaxListArguments = 50;

    private static readonly Dictionary<string, CalculatorFunction> Functions = Build();

    public static CalculatorFunction? Find(string name) => Functions.GetValueOrDefault(name);

    public static IReadOnlyCollection<string> Names => Functions.Keys;

    private static Dictionary<string, CalculatorFunction> Build()
    {
        var functions = new Dictionary<string, CalculatorFunction>(StringComparer.OrdinalIgnoreCase);
        void One(Func<double, double> body, params string[] names)
        {
            foreach (var name in names) functions.Add(name, new(1, 1, arguments => body(arguments[0])));
        }
        void List(Func<IReadOnlyList<double>, double> body, params string[] names)
        {
            foreach (var name in names) functions.Add(name, new(1, MaxListArguments, body));
        }

        One(value => value < 0 ? double.NaN : Math.Sqrt(value), "sqrt", "racine", "rac");
        One(Math.Cbrt, "cbrt");
        One(Math.Abs, "abs");
        One(Math.Floor, "floor", "plancher");
        One(Math.Ceiling, "ceil", "plafond");
        One(Math.Truncate, "trunc", "tronque");
        One(value => value <= 0 ? double.NaN : Math.Log(value), "ln");
        One(value => value <= 0 ? double.NaN : Math.Log10(value), "log", "log10");
        One(value => value <= 0 ? double.NaN : Math.Log2(value), "log2");
        One(Math.Exp, "exp");
        One(Math.Sin, "sin");
        One(Math.Cos, "cos");
        One(Math.Tan, "tan");
        One(Math.Asin, "asin", "arcsin");
        One(Math.Acos, "acos", "arccos");
        One(Math.Atan, "atan", "arctan");
        List(arguments => arguments.Min(), "min");
        List(arguments => arguments.Max(), "max");
        List(arguments => arguments.Sum(), "somme", "sum");
        List(arguments => arguments.Average(), "moyenne", "avg", "mean");

        // arrondi(2,345; 2) = 2,35: halves go away from zero, as in a spreadsheet.
        var round = new CalculatorFunction(1, 2, arguments =>
        {
            var digits = arguments.Count == 2 ? arguments[1] : 0;
            if (digits != Math.Floor(digits) || digits is < 0 or > 15) return double.NaN;
            return Math.Round(arguments[0], (int)digits, MidpointRounding.AwayFromZero);
        });
        functions.Add("round", round);
        functions.Add("arrondi", round);
        return functions;
    }
}
