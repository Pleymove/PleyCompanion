// The part of the Obsidian Bases expression language PleyCompanion evaluates itself (https://help.obsidian.md/bases/syntax):
// literals, note properties (« statut », « note.statut », « note["échéance"] »), file fields (file.name, file.path,
// file.folder, file.ext, file.size, file.ctime, file.mtime, file.tags), formulas (« formula.x »), the operators
// ! && || == != < > <= >= + - * / %, today(), now(), date(), duration(), if(), list(), number(), min(), max(),
// file.inFolder(), file.hasTag(), file.hasProperty(), and the methods contains, containsAny, containsAll,
// startsWith, endsWith, isEmpty, isTruthy, lower, upper, trim, date and the fields length, year, month, day.
//
// Anything else (links, « this », lambdas, regular expressions…) is refused when the expression is read, with a French
// reason: the view is then shown as « non interprétable » rather than with a wrong result.

using System.Globalization;
using System.Text;

namespace OpenClicky.Core.PleyTasks;

/// <summary>An expression PleyCompanion can't evaluate; the message is French, ready to show.</summary>
public sealed class BaseNotInterpretableException(string message) : Exception(message);

/// <summary>What an expression sees of one note.</summary>
public sealed class BaseNoteContext
{
    public required IReadOnlyDictionary<string, object?> Properties { get; init; }
    public required string RelativePath { get; init; }
    public long Size { get; init; }
    public DateTime Created { get; init; }
    public DateTime Modified { get; init; }
    /// <summary>Tags of the front matter and of the body, without « # ».</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
    public IReadOnlyDictionary<string, BaseExpression> Formulas { get; init; } = new Dictionary<string, BaseExpression>();
    public DateTime Now { get; init; } = DateTime.Now;

    internal int FormulaDepth;

    public string Name => RelativePath.Contains('/') ? RelativePath[(RelativePath.LastIndexOf('/') + 1)..] : RelativePath;
    public string BaseName => Path.GetFileNameWithoutExtension(Name);
    public string Folder => RelativePath.Contains('/') ? RelativePath[..RelativePath.LastIndexOf('/')] : "";
    public string Extension => Path.GetExtension(Name).TrimStart('.');

    public object? Property(string name)
    {
        if (Properties.TryGetValue(name, out var value)) return value;
        foreach (var pair in Properties)
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)) return pair.Value;
        return null;
    }

    public bool HasProperty(string name) => Properties.Keys.Any(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A date value (with or without a time).</summary>
public readonly record struct BaseDate(DateTime Value, bool HasTime) : IComparable<BaseDate>
{
    public int CompareTo(BaseDate other) => Value.CompareTo(other.Value);
}

/// <summary>A duration (« 1d », « 2 weeks », « 1 month »).</summary>
public readonly record struct BaseDuration(int Months, TimeSpan Time);

public abstract class BaseExpression
{
    /// <summary>The expression as written.</summary>
    public string Source { get; private set; } = "";

    /// <summary>Reads an expression. Throws <see cref="BaseNotInterpretableException"/> for what PleyCompanion can't evaluate.</summary>
    public static BaseExpression Parse(string source)
    {
        var parser = new Parser(source);
        var expression = parser.ParseExpression(0);
        parser.ExpectEnd();
        expression.Source = source;
        return expression;
    }

    public abstract object? Evaluate(BaseNoteContext context);

    /// <summary>The note properties it reads (for the mapping screen).</summary>
    public virtual IEnumerable<string> Properties() => [];

    public bool IsTrue(BaseNoteContext context) => Truthy(Evaluate(context));

    // MARK: - Values

    internal static bool Truthy(object? value) => value switch
    {
        null => false,
        bool flag => flag,
        double number => number != 0 && !double.IsNaN(number),
        string text => text.Length > 0 && !string.Equals(text, "false", StringComparison.OrdinalIgnoreCase),
        IList<object?> list => list.Count > 0,
        _ => true,
    };

    internal static object? Normalize(object? value) => value switch
    {
        List<object?> list => list.Select(Normalize).ToList(),
        Dictionary<string, object?> => value,
        string text when text == "true" || text == "false" => text == "true",
        _ => value,
    };

    internal static bool TryDate(object? value, out BaseDate date)
    {
        switch (value)
        {
            case BaseDate already: date = already; return true;
            case string text: return TryParseDate(text, out date);
            default: date = default; return false;
        }
    }

    public static bool TryParseDate(string text, out BaseDate date)
    {
        var trimmed = text.Trim();
        string[] dateOnly = ["yyyy-MM-dd"];
        string[] withTime = ["yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss.fff", "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ"];
        if (DateTime.TryParseExact(trimmed, dateOnly, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            date = new BaseDate(day, false);
            return true;
        }
        if (DateTime.TryParseExact(trimmed, withTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var moment))
        {
            date = new BaseDate(moment, true);
            return true;
        }
        date = default;
        return false;
    }

    internal static bool TryNumber(object? value, out double number)
    {
        switch (value)
        {
            case double already: number = already; return true;
            case bool flag: number = flag ? 1 : 0; return true;
            case string text: return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
            default: number = 0; return false;
        }
    }

    internal static bool TryDuration(object? value, out BaseDuration duration)
    {
        if (value is BaseDuration already) { duration = already; return true; }
        duration = default;
        if (value is not string text) return false;
        var trimmed = text.Trim();
        var digits = 0;
        while (digits < trimmed.Length && (char.IsDigit(trimmed[digits]) || trimmed[digits] == '-')) digits++;
        if (digits == 0 || !int.TryParse(trimmed[..digits], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var amount)) return false;
        var unit = trimmed[digits..].Trim();
        switch (unit)
        {
            case "y" or "year" or "years": duration = new(12 * amount, TimeSpan.Zero); return true;
            case "M" or "month" or "months": duration = new(amount, TimeSpan.Zero); return true;
            case "w" or "week" or "weeks": duration = new(0, TimeSpan.FromDays(7 * amount)); return true;
            case "d" or "day" or "days": duration = new(0, TimeSpan.FromDays(amount)); return true;
            case "h" or "hour" or "hours": duration = new(0, TimeSpan.FromHours(amount)); return true;
            case "m" or "minute" or "minutes": duration = new(0, TimeSpan.FromMinutes(amount)); return true;
            case "s" or "second" or "seconds": duration = new(0, TimeSpan.FromSeconds(amount)); return true;
            default: return false;
        }
    }

    internal static string Text(object? value) => value switch
    {
        null => "",
        string text => text,
        bool flag => flag ? "true" : "false",
        double number => number.ToString(CultureInfo.InvariantCulture),
        BaseDate date => date.HasTime ? date.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IList<object?> list => string.Join(", ", list.Select(Text)),
        _ => value.ToString() ?? "",
    };

    /// <summary>Compares two values as Bases does: dates as dates, numbers as numbers, else as text. Null when they
    /// can't be ordered (a missing value).</summary>
    internal static int? Compare(object? left, object? right)
    {
        if (left is null || right is null) return null;
        if ((left is BaseDate || right is BaseDate) && TryDate(left, out var leftDate) && TryDate(right, out var rightDate))
        {
            // A day without time against a moment compares by day, as « échéance <= today() » expects.
            if (!leftDate.HasTime || !rightDate.HasTime) return leftDate.Value.Date.CompareTo(rightDate.Value.Date);
            return leftDate.CompareTo(rightDate);
        }
        if ((left is double || right is double || left is bool || right is bool) && TryNumber(left, out var leftNumber) && TryNumber(right, out var rightNumber))
            return leftNumber.CompareTo(rightNumber);
        if (left is IList<object?> || right is IList<object?>) return null;
        return string.Compare(Text(left), Text(right), StringComparison.OrdinalIgnoreCase);
    }

    internal static bool AreEqual(object? left, object? right)
    {
        if (left is null || right is null)
            return (left is null || left is string { Length: 0 } || left is IList<object?> { Count: 0 })
                && (right is null || right is string { Length: 0 } || right is IList<object?> { Count: 0 });
        if (left is IList<object?> leftList && right is IList<object?> rightList)
            return leftList.Count == rightList.Count && leftList.Zip(rightList).All(pair => AreEqual(pair.First, pair.Second));
        if (left is IList<object?> || right is IList<object?>) return false;
        return Compare(left, right) == 0;
    }

    // MARK: - Nodes

    private sealed class Literal(object? value) : BaseExpression
    {
        public override object? Evaluate(BaseNoteContext context) => value;
    }

    private sealed class NoteProperty(string name) : BaseExpression
    {
        public string Name { get; } = name;
        public override object? Evaluate(BaseNoteContext context) => Normalize(context.Property(Name));
        public override IEnumerable<string> Properties() => [Name];
    }

    private sealed class FormulaProperty(string name) : BaseExpression
    {
        public override object? Evaluate(BaseNoteContext context)
        {
            if (!context.Formulas.TryGetValue(name, out var formula)) return null;
            if (context.FormulaDepth > 16) throw new BaseNotInterpretableException($"La formule « {name} » se cite elle-même.");
            context.FormulaDepth++;
            try { return formula.Evaluate(context); }
            finally { context.FormulaDepth--; }
        }
    }

    private sealed class FileField(string field) : BaseExpression
    {
        public override object? Evaluate(BaseNoteContext context) => field switch
        {
            "name" => context.Name,
            "basename" => context.BaseName,
            "path" => context.RelativePath,
            "folder" => context.Folder,
            "ext" => context.Extension,
            "size" => (double)context.Size,
            "ctime" => new BaseDate(context.Created, true),
            "mtime" => new BaseDate(context.Modified, true),
            "tags" => context.Tags.Select(tag => (object?)tag).ToList(),
            _ => null,
        };
    }

    private sealed class Not(BaseExpression inner) : BaseExpression
    {
        public override object? Evaluate(BaseNoteContext context) => !Truthy(inner.Evaluate(context));
        public override IEnumerable<string> Properties() => inner.Properties();
    }

    private sealed class Negate(BaseExpression inner) : BaseExpression
    {
        public override object? Evaluate(BaseNoteContext context) => TryNumber(inner.Evaluate(context), out var number) ? -number : null;
        public override IEnumerable<string> Properties() => inner.Properties();
    }

    private sealed class Binary(string op, BaseExpression left, BaseExpression right) : BaseExpression
    {
        public override IEnumerable<string> Properties() => left.Properties().Concat(right.Properties());

        public override object? Evaluate(BaseNoteContext context)
        {
            if (op == "&&") return Truthy(left.Evaluate(context)) && Truthy(right.Evaluate(context));
            if (op == "||") return Truthy(left.Evaluate(context)) || Truthy(right.Evaluate(context));
            var a = left.Evaluate(context);
            var b = right.Evaluate(context);
            switch (op)
            {
                case "==": return AreEqual(a, b);
                case "!=": return !AreEqual(a, b);
                case "<": return Compare(a, b) is { } c1 && c1 < 0;
                case ">": return Compare(a, b) is { } c2 && c2 > 0;
                case "<=": return Compare(a, b) is { } c3 && c3 <= 0;
                case ">=": return Compare(a, b) is { } c4 && c4 >= 0;
                case "+" or "-":
                {
                    if (a is BaseDate || b is BaseDate)
                    {
                        if (TryDate(a, out var date) && TryDuration(b, out var duration))
                        {
                            var sign = op == "+" ? 1 : -1;
                            var moved = date.Value.AddMonths(sign * duration.Months).Add(sign * duration.Time);
                            return new BaseDate(moved, date.HasTime || duration.Time.Ticks % TimeSpan.TicksPerDay != 0);
                        }
                        if (op == "-" && TryDate(a, out var first) && TryDate(b, out var second))
                            return (first.Value - second.Value).TotalMilliseconds;
                        return null;
                    }
                    if (op == "+" && (a is string && !TryNumber(a, out _) || b is string && !TryNumber(b, out _))) return Text(a) + Text(b);
                    if (TryNumber(a, out var x) && TryNumber(b, out var y)) return op == "+" ? x + y : x - y;
                    return null;
                }
                default:
                {
                    if (!TryNumber(a, out var x) || !TryNumber(b, out var y)) return null;
                    return op switch
                    {
                        "*" => x * y,
                        "/" => y == 0 ? null : x / y,
                        _ => y == 0 ? null : x % y,
                    };
                }
            }
        }
    }

    private sealed class Call(string name, IReadOnlyList<BaseExpression> arguments) : BaseExpression
    {
        public override IEnumerable<string> Properties() => arguments.SelectMany(argument => argument.Properties());

        public override object? Evaluate(BaseNoteContext context)
        {
            switch (name)
            {
                case "today": return new BaseDate(context.Now.Date, false);
                case "now": return new BaseDate(context.Now, true);
                case "date": return TryDate(arguments[0].Evaluate(context), out var date) ? date : null;
                case "duration": return TryDuration(arguments[0].Evaluate(context), out var duration) ? duration : null;
                case "number": return TryNumber(arguments[0].Evaluate(context), out var number) ? number : null;
                case "list":
                {
                    var value = arguments[0].Evaluate(context);
                    return value is IList<object?> ? value : new List<object?> { value };
                }
                case "if":
                    return Truthy(arguments[0].Evaluate(context))
                        ? arguments[1].Evaluate(context)
                        : arguments.Count > 2 ? arguments[2].Evaluate(context) : null;
                case "min" or "max":
                {
                    object? best = null;
                    foreach (var argument in arguments)
                    {
                        var value = argument.Evaluate(context);
                        if (value is null) continue;
                        if (best is null || Compare(value, best) is { } order && (name == "min" ? order < 0 : order > 0)) best = value;
                    }
                    return best;
                }
                default: return null;
            }
        }
    }

    private sealed class FileCall(string name, IReadOnlyList<BaseExpression> arguments) : BaseExpression
    {
        public override object? Evaluate(BaseNoteContext context)
        {
            switch (name)
            {
                case "inFolder":
                {
                    var folder = Text(arguments[0].Evaluate(context)).Replace('\\', '/').Trim('/');
                    if (folder.Length == 0) return true;
                    return string.Equals(context.Folder, folder, StringComparison.OrdinalIgnoreCase)
                        || context.Folder.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase);
                }
                case "hasTag":
                    foreach (var argument in arguments)
                    {
                        var wanted = Text(argument.Evaluate(context)).TrimStart('#');
                        if (context.Tags.Any(tag => string.Equals(tag, wanted, StringComparison.OrdinalIgnoreCase)
                            || tag.StartsWith(wanted + "/", StringComparison.OrdinalIgnoreCase))) return true;
                    }
                    return false;
                case "hasProperty": return context.HasProperty(Text(arguments[0].Evaluate(context)));
                default: return null;
            }
        }
    }

    private sealed class Method(BaseExpression target, string name, IReadOnlyList<BaseExpression> arguments) : BaseExpression
    {
        public override IEnumerable<string> Properties() => target.Properties().Concat(arguments.SelectMany(argument => argument.Properties()));

        public override object? Evaluate(BaseNoteContext context)
        {
            var value = target.Evaluate(context);
            var args = arguments.Select(argument => argument.Evaluate(context)).ToList();
            switch (name)
            {
                case "isEmpty": return value is null || value is string { Length: 0 } || value is IList<object?> { Count: 0 };
                case "isTruthy": return Truthy(value);
                case "toString": return Text(value);
                case "lower": return value is null ? null : Text(value).ToLowerInvariant();
                case "upper": return value is null ? null : Text(value).ToUpperInvariant();
                case "trim": return value is null ? null : Text(value).Trim();
                case "date": return TryDate(value, out var date) ? new BaseDate(date.Value.Date, false) : null;
                case "startsWith": return value is not null && Text(value).StartsWith(Text(args[0]), StringComparison.OrdinalIgnoreCase);
                case "endsWith": return value is not null && Text(value).EndsWith(Text(args[0]), StringComparison.OrdinalIgnoreCase);
                case "contains" or "containsAny" or "containsAll":
                {
                    if (value is null) return false;
                    bool Has(object? wanted) => value is IList<object?> list
                        ? list.Any(item => AreEqual(item, wanted) || item is string text && wanted is string search && StripLink(text) == StripLink(search))
                        : Text(value).Contains(Text(wanted), StringComparison.OrdinalIgnoreCase);
                    if (args.Count == 0) return false;
                    return name == "containsAll" ? args.All(Has) : args.Any(Has);
                }
                default: return null;
            }
        }

        private static string StripLink(string text) => text.Trim().TrimStart('[').TrimEnd(']').TrimStart('#');
    }

    private sealed class Field(BaseExpression target, string name) : BaseExpression
    {
        public override IEnumerable<string> Properties() => target.Properties();

        public override object? Evaluate(BaseNoteContext context)
        {
            var value = target.Evaluate(context);
            if (name == "length")
                return value switch
                {
                    IList<object?> list => (double)list.Count,
                    null => null,
                    _ => (double)Text(value).Length,
                };
            if (!TryDate(value, out var date)) return null;
            return name switch
            {
                "year" => (double)date.Value.Year,
                "month" => (double)date.Value.Month,
                "day" => (double)date.Value.Day,
                "hour" => (double)date.Value.Hour,
                "minute" => (double)date.Value.Minute,
                _ => (object?)null,
            };
        }
    }

    // MARK: - Parser

    private sealed class Parser(string source)
    {
        private readonly List<Token> tokens = Tokenize(source);
        private int position;

        private static readonly HashSet<string> Functions = ["today", "now", "date", "duration", "number", "list", "if", "min", "max"];
        private static readonly HashSet<string> FileFields = ["name", "basename", "path", "folder", "ext", "size", "ctime", "mtime", "tags"];
        private static readonly HashSet<string> FileFunctions = ["inFolder", "hasTag", "hasProperty"];
        private static readonly HashSet<string> Methods = ["isEmpty", "isTruthy", "toString", "lower", "upper", "trim", "date", "startsWith", "endsWith", "contains", "containsAny", "containsAll"];
        private static readonly HashSet<string> Fields = ["length", "year", "month", "day", "hour", "minute"];

        private Token Peek => position < tokens.Count ? tokens[position] : new Token(TokenKind.End, "");

        private Token Next() => position < tokens.Count ? tokens[position++] : new Token(TokenKind.End, "");

        public void ExpectEnd()
        {
            if (Peek.Kind != TokenKind.End) throw new BaseNotInterpretableException($"Expression non reconnue près de « {Peek.Text} ».");
        }

        private static int Precedence(string op) => op switch
        {
            "||" => 1,
            "&&" => 2,
            "==" or "!=" => 3,
            "<" or ">" or "<=" or ">=" => 4,
            "+" or "-" => 5,
            "*" or "/" or "%" => 6,
            _ => 0,
        };

        public BaseExpression ParseExpression(int minimum)
        {
            var left = ParseUnary();
            while (Peek.Kind == TokenKind.Operator && Precedence(Peek.Text) > minimum)
            {
                var op = Next().Text;
                var right = ParseExpression(Precedence(op));
                left = new Binary(op, left, right);
            }
            return left;
        }

        private BaseExpression ParseUnary()
        {
            if (Peek.Kind == TokenKind.Operator && Peek.Text == "!") { Next(); return new Not(ParseUnary()); }
            if (Peek.Kind == TokenKind.Operator && Peek.Text == "-") { Next(); return new Negate(ParseUnary()); }
            return ParsePostfix(ParsePrimary());
        }

        private BaseExpression ParsePrimary()
        {
            var token = Next();
            switch (token.Kind)
            {
                case TokenKind.String: return new Literal(token.Text);
                case TokenKind.Number: return new Literal(double.Parse(token.Text, CultureInfo.InvariantCulture));
                case TokenKind.Open:
                {
                    var inner = ParseExpression(0);
                    Expect(TokenKind.Close, ")");
                    return inner;
                }
                case TokenKind.Identifier:
                    return Identifier(token.Text);
                default:
                    throw new BaseNotInterpretableException(token.Kind == TokenKind.End ? "Expression incomplète." : $"Expression non reconnue près de « {token.Text} ».");
            }
        }

        private BaseExpression Identifier(string name)
        {
            switch (name)
            {
                case "true": return new Literal(true);
                case "false": return new Literal(false);
                case "null": return new Literal(null);
                case "this": throw new BaseNotInterpretableException("« this » dépend de la note ouverte dans Obsidian : non interprétable.");
                case "note":
                    if (Peek.Kind == TokenKind.Dot) { Next(); return new NoteProperty(ExpectIdentifier()); }
                    if (Peek.Kind == TokenKind.OpenBracket) return new NoteProperty(Bracket());
                    return new NoteProperty(name);
                case "formula":
                    if (Peek.Kind == TokenKind.Dot) { Next(); return new FormulaProperty(ExpectIdentifier()); }
                    if (Peek.Kind == TokenKind.OpenBracket) return new FormulaProperty(Bracket());
                    return new NoteProperty(name);
                case "file":
                    if (Peek.Kind != TokenKind.Dot) throw new BaseNotInterpretableException("« file » seul n’est pas interprétable.");
                    Next();
                    var member = ExpectIdentifier();
                    if (Peek.Kind == TokenKind.Open)
                    {
                        if (!FileFunctions.Contains(member)) throw new BaseNotInterpretableException($"La fonction « file.{member}() » n’est pas interprétée par PleyCompanion.");
                        var arguments = Arguments();
                        if (arguments.Count == 0) throw new BaseNotInterpretableException($"« file.{member}() » attend un argument.");
                        return new FileCall(member, arguments);
                    }
                    if (!FileFields.Contains(member)) throw new BaseNotInterpretableException($"Le champ « file.{member} » n’est pas interprété par PleyCompanion.");
                    return new FileField(member);
            }
            if (Peek.Kind == TokenKind.Open)
            {
                if (!Functions.Contains(name)) throw new BaseNotInterpretableException($"La fonction « {name}() » n’est pas interprétée par PleyCompanion.");
                var arguments = Arguments();
                var needed = name switch { "today" or "now" => 0, "if" => 2, _ => 1 };
                if (arguments.Count < needed) throw new BaseNotInterpretableException($"« {name}() » attend {needed} argument{(needed > 1 ? "s" : "")}.");
                return new Call(name, arguments);
            }
            return new NoteProperty(name);
        }

        private BaseExpression ParsePostfix(BaseExpression target)
        {
            while (Peek.Kind == TokenKind.Dot)
            {
                Next();
                var member = ExpectIdentifier();
                if (Peek.Kind == TokenKind.Open)
                {
                    if (!Methods.Contains(member)) throw new BaseNotInterpretableException($"La méthode « {member}() » n’est pas interprétée par PleyCompanion.");
                    target = new Method(target, member, Arguments());
                }
                else
                {
                    if (!Fields.Contains(member)) throw new BaseNotInterpretableException($"Le champ « .{member} » n’est pas interprété par PleyCompanion.");
                    target = new Field(target, member);
                }
            }
            if (Peek.Kind == TokenKind.OpenBracket) throw new BaseNotInterpretableException("Les accès par index ne sont pas interprétés par PleyCompanion.");
            return target;
        }

        private List<BaseExpression> Arguments()
        {
            Expect(TokenKind.Open, "(");
            var arguments = new List<BaseExpression>();
            if (Peek.Kind == TokenKind.Close) { Next(); return arguments; }
            while (true)
            {
                if (Peek.Kind == TokenKind.Identifier && position + 1 < tokens.Count && tokens[position + 1] is { Kind: TokenKind.Operator, Text: "=>" })
                    throw new BaseNotInterpretableException("Les fonctions anonymes ne sont pas interprétées par PleyCompanion.");
                arguments.Add(ParseExpression(0));
                if (Peek.Kind == TokenKind.Comma) { Next(); continue; }
                Expect(TokenKind.Close, ")");
                return arguments;
            }
        }

        private string Bracket()
        {
            Expect(TokenKind.OpenBracket, "[");
            var token = Next();
            if (token.Kind != TokenKind.String) throw new BaseNotInterpretableException("Un nom de propriété entre crochets doit être un texte.");
            Expect(TokenKind.CloseBracket, "]");
            return token.Text;
        }

        private string ExpectIdentifier()
        {
            var token = Next();
            if (token.Kind != TokenKind.Identifier) throw new BaseNotInterpretableException($"Nom attendu près de « {token.Text} ».");
            return token.Text;
        }

        private void Expect(TokenKind kind, string text)
        {
            if (Next().Kind != kind) throw new BaseNotInterpretableException($"« {text} » attendu.");
        }
    }

    private enum TokenKind { Identifier, String, Number, Operator, Open, Close, OpenBracket, CloseBracket, Dot, Comma, End }

    private readonly record struct Token(TokenKind Kind, string Text);

    private static List<Token> Tokenize(string source)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < source.Length)
        {
            var c = source[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c is '"' or '\'')
            {
                var builder = new StringBuilder();
                var j = i + 1;
                while (j < source.Length && source[j] != c)
                {
                    if (source[j] == '\\' && j + 1 < source.Length) { j++; builder.Append(source[j] switch { 'n' => '\n', 't' => '\t', var other => other }); }
                    else builder.Append(source[j]);
                    j++;
                }
                if (j >= source.Length) throw new BaseNotInterpretableException("Texte entre guillemets non terminé.");
                tokens.Add(new Token(TokenKind.String, builder.ToString()));
                i = j + 1;
                continue;
            }
            if (char.IsDigit(c))
            {
                var j = i;
                while (j < source.Length && (char.IsDigit(source[j]) || source[j] == '.')) j++;
                tokens.Add(new Token(TokenKind.Number, source[i..j]));
                i = j;
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                var j = i;
                while (j < source.Length && (char.IsLetterOrDigit(source[j]) || source[j] is '_' or '-' && j + 1 < source.Length && char.IsLetterOrDigit(source[j + 1]) && !char.IsDigit(source[j + 1]))) j++;
                tokens.Add(new Token(TokenKind.Identifier, source[i..j]));
                i = j;
                continue;
            }
            var two = i + 1 < source.Length ? source.Substring(i, 2) : "";
            if (two is "==" or "!=" or "<=" or ">=" or "&&" or "||" or "=>")
            {
                tokens.Add(new Token(TokenKind.Operator, two));
                i += 2;
                continue;
            }
            switch (c)
            {
                case '<' or '>' or '+' or '-' or '*' or '/' or '%' or '!': tokens.Add(new Token(TokenKind.Operator, c.ToString())); break;
                case '(': tokens.Add(new Token(TokenKind.Open, "(")); break;
                case ')': tokens.Add(new Token(TokenKind.Close, ")")); break;
                case '[': tokens.Add(new Token(TokenKind.OpenBracket, "[")); break;
                case ']': tokens.Add(new Token(TokenKind.CloseBracket, "]")); break;
                case '.': tokens.Add(new Token(TokenKind.Dot, ".")); break;
                case ',': tokens.Add(new Token(TokenKind.Comma, ",")); break;
                case '=': throw new BaseNotInterpretableException("« = » seul n’existe pas : utilisez « == ».");
                default: throw new BaseNotInterpretableException($"Caractère non reconnu « {c} ».");
            }
            i++;
        }
        return tokens;
    }
}
