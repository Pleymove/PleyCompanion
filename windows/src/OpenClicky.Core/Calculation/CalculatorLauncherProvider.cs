// The calculator in Alt + Espace (Launcher/LauncherProviders.cs). Typing a calculation ("2 * (3,5 + 4)",
// "200 + 10 %", "5 km en miles") shows one row with the result at the top of the launcher:
//   Entrée            copies the result in French notation, without spaces (« 1234,5 », « 3,10686 mi »);
//   Ctrl + Entrée     copies the bare number with a decimal point (« 1234.5 »);
//   Ctrl + Maj + C    copies the whole calculation (« 2 * (3,5 + 4) = 15 »).
// "calc …" or "= …" asks for the calculator explicitly. Nothing is sent anywhere: CalculatorEngine is local,
// synchronous and evaluates only its own grammar, never a script.

using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Calculation;

public sealed class CalculatorLauncherProvider : ILauncherProvider
{
    /// <summary>Registered under this id, the provider replaces the launcher's built-in calculator row.</summary>
    public const string ProviderId = LauncherProviderIds.Calculator;
    public const string CategoryName = "Calculatrice";
    public const string ItemId = "calculator:result";
    public const string Glyph = "\uE8EF";       // Calculator
    public const string CopyMoreGlyph = "\uE8C8"; // Copy

    /// <summary>"calc 2 + 2" or "calcul 2 + 2": the words before a calculation that the calculator ignores.</summary>
    public static readonly IReadOnlySet<string> ScopeKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "calc", "calcul", "calculatrice", "calculer",
    };

    public string Id => ProviderId;

    /// <summary>Before every module: a calculation is what the person is looking for when it parses.</summary>
    public int Order => 5;

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        if (query.IsEmpty) return [];
        var text = ScopeKeywords.Contains(query.Keyword) ? query.Argument : query.Trimmed;
        return CalculatorEngine.Evaluate(text) is { } result ? [Item(result)] : [];
    }

    /// <summary>"calc …": only the calculator's row shows.</summary>
    public bool ClaimsQuery(LauncherQuery query) => ScopeKeywords.Contains(query.Keyword);

    /// <summary>The launcher row for a result.</summary>
    public static LauncherItem Item(CalculationResult result)
    {
        var subtitle = result.Kind == CalculationKind.Conversion
            ? $"{result.Dimension} · {result.Expression}"
            : "Calculatrice · Copier le résultat";
        return new LauncherItem(
            ItemId,
            result.Display,
            subtitle,
            Glyph,
            CategoryName,
            100,
            new LauncherAction("Copier le résultat", invocation => invocation.CopyText(result.Copy)),
            new LauncherAction("Copier avec un point décimal", invocation => invocation.CopyText(result.Invariant)))
        {
            // A result lasts one query and every calculation shares ItemId: never a frequent, favourite, alias or shortcut.
            IsPrivate = true,
            Preview = Preview(result),
            Actions =
            [
                new LauncherAction("Copier le calcul", invocation => invocation.CopyText(result.Expression))
                {
                    Shortcut = LauncherShortcut.CopyMore,
                    Glyph = CopyMoreGlyph,
                },
            ],
        };
    }

    /// <summary>The pane beside the row: the whole calculation and both ways of writing the result.</summary>
    public static LauncherPreview Preview(CalculationResult result)
    {
        var facts = new List<LauncherFact> { new("Résultat", result.Copy), new("Format international", result.Invariant) };
        if (result.Dimension is { } dimension) facts.Insert(0, new("Grandeur", dimension));
        return new LauncherPreview(Text: result.Expression)
        {
            Title = result.Kind == CalculationKind.Conversion ? "Conversion" : "Calcul",
            Facts = facts,
        };
    }
}
