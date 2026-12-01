// The launcher's calculator: arithmetic, percentages, a few functions and unit conversions, typed in French or English.
//
// Security: this is a small hand-written parser over a fixed grammar. It never hands the text to a script engine,
// a compiler, DataTable.Compute, a process or the network, and it never reads a file. Unknown words stop the parse.
// Cost: one pass over at most MaxLength characters, bounded nesting, no allocation beyond the token list, so it can
// run on every keystroke on the UI thread.
//
// Grammar (lowest precedence first):
//   input      := expression | expression unit SEPARATOR unit         (SEPARATOR: en, in, to, vers, ->, →, =>)
//   expression := term (('+' | '-') term)*                          200 + 10 % = 220, 200 - 10 % = 180
//   term       := unary (('*' | '×' | '·' | 'x' | '/' | '÷' | 'mod' | 'de' | 'of') unary | '(' …)*
//                                                                     10 % de 200 = 20, 2(3 + 4) = 14
//   unary      := ('-' | '+') unary | power
//   power      := postfix ('^' | '**') unary                          right-associative, -2^2 = -4
//   postfix    := primary ('!' | '%' | '°' | '²' | '³')*          '°' turns degrees into radians: sin(30°)
//   primary    := number | '(' expression ')' | '√' power | constant | function '(' expression (';' expression)* ')'
// Numbers: 3,5 or 3.5, 1 000 000 (spaces between groups of three), 1,5e-3.

using System.Globalization;

namespace OpenClicky.Core.Calculation;

public enum CalculationKind
{
    Arithmetic,
    Conversion,
}

/// <summary>A finished calculation, already formatted for the launcher.</summary>
/// <param name="Display">The row's title, in French notation with thin spaces between thousands (« 1 234,5 », « 3,10686 mi »).</param>
/// <param name="Copy">What Enter copies: French notation without spaces, so it pastes as a number (« 1234,5 », « 3,10686 mi »).</param>
/// <param name="Invariant">The bare number with a decimal point, for code and English software (« 1234.5 »).</param>
/// <param name="Expression">The whole calculation (« 2 * (3,5 + 4) = 15 », « 5 km = 3,10686 mi »).</param>
/// <param name="Dimension">For a conversion, what is measured (« Longueur »).</param>
public sealed record CalculationResult(
    CalculationKind Kind,
    double Value,
    string Display,
    string Copy,
    string Invariant,
    string Expression,
    string? Dimension = null);

public static class CalculatorEngine
{
    /// <summary>Longer text is not a calculation (and keeps every evaluation cheap).</summary>
    public const int MaxLength = 200;

    /// <summary>Parentheses and function calls nested deeper than this are refused.</summary>
    public const int MaxDepth = 32;

    /// <summary>Significant digits shown for arithmetic and for conversions (the integer part is never rounded).</summary>
    public const int ArithmeticDigits = 12;
    public const int ConversionDigits = 6;
    private const int ExactConversionDigits = 10;

    private static readonly string[] Separators = [" en ", " in ", " to ", " vers ", "->", "→", "=>"];

    /// <summary>
    /// The result of what was typed, or null when it is not a calculation: a plain number, a word, an error
    /// (division by zero, unknown unit) or anything the grammar above does not accept.
    /// </summary>
    public static CalculationResult? Evaluate(string? input)
    {
        if (input is null) return null;
        var text = input.Trim();
        if (text.StartsWith('=')) text = text[1..].TrimStart();
        if (text.EndsWith('=') && !text.EndsWith("=>", StringComparison.Ordinal)) text = text[..^1].TrimEnd();
        if (text.Length is 0 or > MaxLength) return null;
        // Cheap refusal of plain words ("notepad"): a calculation has a digit, π or a function's parenthesis.
        if (!text.Any(letter => char.IsAsciiDigit(letter) || letter is 'π' or '(')) return null;

        try
        {
            return Conversion(text) ?? Arithmetic(text);
        }
        catch (CalculationException) { return null; }
        catch (ArithmeticException) { return null; }
    }

    private static CalculationResult? Arithmetic(string text)
    {
        var parser = new Parser(text, allowSuffixes: true);
        var value = parser.Expression();
        if (!parser.AtEnd || parser.Operations == 0) return null;
        var number = Finite(value.Number);
        var copy = CalculatorFormat.Number(number, ArithmeticDigits, grouped: false);
        return new(CalculationKind.Arithmetic, number,
            CalculatorFormat.Number(number, ArithmeticDigits, grouped: true),
            copy,
            CalculatorFormat.Number(number, ArithmeticDigits, grouped: false, decimalSeparator: '.'),
            $"{text} = {copy}");
    }

    private static CalculationResult? Conversion(string text)
    {
        // "5 in en cm": "in" is both a unit and a separator, so every separator position is tried in turn.
        for (var index = 0; index < text.Length; index++)
        {
            foreach (var separator in Separators)
            {
                if (string.Compare(text, index, separator, 0, separator.Length, StringComparison.OrdinalIgnoreCase) != 0) continue;
                if (TryConvert(text[..index], text[(index + separator.Length)..]) is { } result) return result;
            }
        }
        return null;
    }

    private static CalculationResult? TryConvert(string left, string right)
    {
        if (CalculatorUnits.Find(right) is not { } target) return null;
        try
        {
            // ° and ² stay part of the unit here ("90° en rad", "3 m² en cm²"), not the suffixes of plain arithmetic.
            var parser = new Parser(left, allowSuffixes: false);
            var value = parser.Expression();
            if (CalculatorUnits.Find(parser.Rest) is not { } source || source.Dimension != target.Dimension) return null;
            var amount = Finite(value.Number);
            var converted = Finite(target.FromBase(source.ToBase(amount)));
            // A short exact result keeps its digits (123 456,789 km); a long one is rounded (3,10686 mi).
            var digits = CalculatorFormat.Number(converted, ExactConversionDigits, grouped: false)
                == CalculatorFormat.Number(converted, 15, grouped: false) ? ExactConversionDigits : ConversionDigits;
            var unit = CalculatorUnits.Spelling(target, right);
            var copy = $"{CalculatorFormat.Number(converted, digits, grouped: false)} {unit}";
            var from = $"{CalculatorFormat.Number(amount, ArithmeticDigits, grouped: false)} {CalculatorUnits.Spelling(source, parser.Rest)}";
            return new(CalculationKind.Conversion, converted,
                $"{CalculatorFormat.Number(converted, digits, grouped: true)} {unit}",
                copy,
                CalculatorFormat.Number(converted, digits, grouped: false, decimalSeparator: '.'),
                $"{from} = {copy}",
                source.Dimension);
        }
        catch (CalculationException) { return null; }
        catch (ArithmeticException) { return null; }
    }

    private static double Finite(double value) =>
        double.IsFinite(value) ? value : throw new CalculationException();

    /// <summary>A number, and whether it was written as a percentage (kept as a fraction: 10 % is 0.1).</summary>
    private readonly record struct Value(double Number, bool IsPercent = false);

    private sealed class CalculationException : Exception;

    private enum TokenKind { Number, Word, Symbol, End }

    private readonly record struct Token(TokenKind Kind, int Start, double Number = 0, string Text = "")
    {
        public bool Is(string symbol) => Kind == TokenKind.Symbol && Text == symbol;
        public bool IsWord(params string[] words)
        {
            if (Kind != TokenKind.Word) return false;
            foreach (var word in words)
                if (string.Equals(word, Text, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    private sealed class Parser
    {
        private readonly string text;
        private readonly bool allowSuffixes;
        private readonly List<Token> tokens;
        private int position;
        private int depth;

        public Parser(string text, bool allowSuffixes)
        {
            this.text = text;
            this.allowSuffixes = allowSuffixes;
            tokens = Tokenize(text);
        }

        /// <summary>Operators, functions, percentages and conversions used: 0 means the text was only a number.</summary>
        public int Operations { get; private set; }

        public bool AtEnd => Current.Kind == TokenKind.End;

        /// <summary>The text after what was parsed (the unit of "5 km").</summary>
        public string Rest => text[Current.Start..].Trim();

        private Token Current => tokens[position];

        /// <summary>The current token, moving past it; the end token is never passed.</summary>
        private Token Next()
        {
            var token = tokens[position];
            if (token.Kind != TokenKind.End) position++;
            return token;
        }

        public Value Expression()
        {
            var left = Term();
            while (true)
            {
                if (Current.Is("+") || Current.Is("-"))
                {
                    var plus = Next().Is("+");
                    var right = Term();
                    Operations++;
                    left = (left.IsPercent, right.IsPercent) switch
                    {
                        (true, true) => new(plus ? left.Number + right.Number : left.Number - right.Number, IsPercent: true),
                        // 200 + 10 % is 220: the percentage applies to what comes before it.
                        (false, true) => new(left.Number * (plus ? 1 + right.Number : 1 - right.Number)),
                        _ => new(plus ? left.Number + right.Number : left.Number - right.Number),
                    };
                }
                else return left;
            }
        }

        private Value Term()
        {
            var left = Unary();
            while (true)
            {
                if (Current.Is("*") || Current.IsWord("x"))
                {
                    Next();
                    left = new(left.Number * Unary().Number);
                }
                else if (Current.Is("/"))
                {
                    Next();
                    var divisor = Unary().Number;
                    if (divisor == 0) throw new CalculationException();
                    left = new(left.Number / divisor);
                }
                else if (Current.IsWord("mod"))
                {
                    Next();
                    var divisor = Unary().Number;
                    if (divisor == 0) throw new CalculationException();
                    left = new(left.Number - divisor * Math.Floor(left.Number / divisor));
                }
                else if (left.IsPercent && Current.IsWord("de", "of"))
                {
                    // 10 % de 200 is 20.
                    Next();
                    left = new(left.Number * Unary().Number);
                }
                else if (Current.Is("("))
                {
                    // 2(3 + 4) is 2 × (3 + 4).
                    left = new(left.Number * Unary().Number);
                }
                else return left;
                Operations++;
            }
        }

        private Value Unary()
        {
            if (Current.Is("-")) { Next(); var value = Unary(); return value with { Number = -value.Number }; }
            if (Current.Is("+")) { Next(); return Unary(); }
            return Power();
        }

        private Value Power()
        {
            var value = Postfix();
            if (!Current.Is("^")) return value;
            Next();
            var exponent = Unary().Number;
            Operations++;
            return new(Math.Pow(value.Number, exponent));
        }

        private Value Postfix()
        {
            var value = Primary();
            while (true)
            {
                if (Current.Is("%"))
                {
                    Next();
                    value = new(value.Number / 100, IsPercent: true);
                }
                else if (Current.Is("!"))
                {
                    Next();
                    value = new(Factorial(value.Number));
                }
                else if (allowSuffixes && Current.Is("°"))
                {
                    Next();
                    value = new(value.Number * Math.PI / 180);
                }
                else if (allowSuffixes && (Current.Is("²") || Current.Is("³")))
                {
                    value = new(Math.Pow(value.Number, Next().Is("²") ? 2 : 3));
                }
                else return value;
                Operations++;
            }
        }

        private Value Primary()
        {
            var token = Next();
            switch (token.Kind)
            {
                case TokenKind.Number:
                    return new(token.Number);
                case TokenKind.Symbol when token.Text == "(":
                {
                    Enter();
                    var inner = Expression();
                    Expect(")");
                    depth--;
                    return inner;
                }
                case TokenKind.Symbol when token.Text == "√":
                    Operations++;
                    return new(Root(Power().Number));
                case TokenKind.Word when Constants.TryGetValue(token.Text, out var constant):
                    return new(constant);
                case TokenKind.Word when CalculatorFunctions.Find(token.Text) is { } function && Current.Is("("):
                {
                    Next();
                    Enter();
                    var arguments = new List<double> { Expression().Number };
                    while (Current.Is(";")) { Next(); arguments.Add(Expression().Number); }
                    Expect(")");
                    depth--;
                    Operations++;
                    return new(function.Apply(arguments));
                }
                default:
                    throw new CalculationException();
            }
        }

        private void Enter()
        {
            if (++depth > MaxDepth) throw new CalculationException();
        }

        private void Expect(string symbol)
        {
            if (!Next().Is(symbol)) throw new CalculationException();
        }

        private static double Root(double value) => value < 0 ? throw new CalculationException() : Math.Sqrt(value);

        private static double Factorial(double value)
        {
            if (value < 0 || value > 170 || value != Math.Floor(value)) throw new CalculationException();
            var result = 1.0;
            for (var factor = 2; factor <= value; factor++) result *= factor;
            return result;
        }

        private static readonly Dictionary<string, double> Constants = new(StringComparer.OrdinalIgnoreCase)
        {
            ["pi"] = Math.PI,
            ["π"] = Math.PI,
            ["e"] = Math.E,
        };

        private static List<Token> Tokenize(string text)
        {
            var tokens = new List<Token>();
            var index = 0;
            while (true)
            {
                while (index < text.Length && IsSpace(text[index])) index++;
                if (index == text.Length) { tokens.Add(new(TokenKind.End, index)); return tokens; }
                var start = index;
                var letter = text[index];
                if (char.IsAsciiDigit(letter))
                {
                    tokens.Add(new(TokenKind.Number, start, ReadNumber(text, ref index)));
                }
                else if (char.IsLetter(letter))
                {
                    while (index < text.Length && char.IsLetter(text[index])) index++;
                    // log2 and log10 are the only names with digits ("m2" stays the unit m followed by 2).
                    if (string.Equals(text[start..index], "log", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var suffix in new[] { "10", "2" })
                            if (string.CompareOrdinal(text, index, suffix, 0, suffix.Length) == 0) { index += suffix.Length; break; }
                    }
                    tokens.Add(new(TokenKind.Word, start, Text: text[start..index]));
                }
                else
                {
                    index++;
                    var symbol = letter switch
                    {
                        '×' or '·' or '∙' => "*",
                        '÷' => "/",
                        '−' or '–' => "-",
                        ',' => ";",
                        '*' when index < text.Length && text[index] == '*' => "^",
                        _ => letter.ToString(),
                    };
                    if (letter == '*' && symbol == "^") index++;
                    tokens.Add(new(TokenKind.Symbol, start, Text: symbol));
                }
            }
        }

        /// <summary>1 000 000,5 · 3.5 · 1,5e-3. A comma or a point followed by a digit is the decimal separator.</summary>
        private static double ReadNumber(string text, ref int index)
        {
            var digits = new System.Text.StringBuilder();
            var groupStart = index;
            while (index < text.Length && char.IsAsciiDigit(text[index])) digits.Append(text[index++]);
            // Thousands separated by one space: only after a first group of one to three digits, and only for
            // groups of exactly three digits ("1 000 000"), so "2 3" stays two numbers.
            if (index - groupStart <= 3)
            {
                while (index + 3 < text.Length && IsSpace(text[index])
                    && char.IsAsciiDigit(text[index + 1]) && char.IsAsciiDigit(text[index + 2]) && char.IsAsciiDigit(text[index + 3])
                    && (index + 4 == text.Length || !char.IsAsciiDigit(text[index + 4])))
                {
                    digits.Append(text, index + 1, 3);
                    index += 4;
                }
            }
            if (index + 1 < text.Length && text[index] is ',' or '.' && char.IsAsciiDigit(text[index + 1]))
            {
                digits.Append('.');
                index++;
                while (index < text.Length && char.IsAsciiDigit(text[index])) digits.Append(text[index++]);
            }
            if (index < text.Length && text[index] is 'e' or 'E')
            {
                var exponent = index + 1;
                if (exponent < text.Length && text[exponent] is '+' or '-') exponent++;
                if (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
                {
                    digits.Append('e');
                    digits.Append(text, index + 1, exponent - index - 1);
                    index = exponent;
                    while (index < text.Length && char.IsAsciiDigit(text[index])) digits.Append(text[index++]);
                }
            }
            return double.Parse(digits.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static bool IsSpace(char letter) => letter is ' ' or '\t' or ' ' or ' ' or ' ';
    }
}
