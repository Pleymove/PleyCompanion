// Screen region selection in Alt + Espace: « Sélectionner une zone de l'écran » and one row per action (« Zone de l'écran :
// traduire »). Each row can take its own global shortcut through Ctrl + K › « Attribuer un raccourci global… », which is
// how every action gets a configurable shortcut without a second shortcut system.

using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.ScreenRegion;

public sealed class ScreenRegionLauncherProvider : ILauncherProvider
{
    public const string Category = "Zone de l'écran";
    public const string SelectId = RegionActions.IdPrefix + "select";
    public const string SelectGlyph = ""; // Crop

    /// <summary>Words that bring the rows up even when they are not in a title.</summary>
    private static readonly IReadOnlyList<string> CommonKeywords = ["zone", "ecran", "selection", "selectionner", "capture", "ocr", "region"];

    private readonly Action<RegionActionKind?> start;
    private readonly Func<string?> shortcutLabel;

    /// <param name="start">Opens the selection (after the launcher has closed), with the action to run or null for the menu.</param>
    /// <param name="shortcutLabel">The selection's global shortcut as shown (« Alt + Maj + S »), or null when there is none.</param>
    public ScreenRegionLauncherProvider(Action<RegionActionKind?> start, Func<string?>? shortcutLabel = null)
    {
        this.start = start;
        this.shortcutLabel = shortcutLabel ?? (() => null);
    }

    public string Id => "screen-region";

    public int Order => 45;

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        var term = RegionActions.Fold(query.Trimmed).ToLowerInvariant();
        // One letter matches nearly everything: these rows wait for a real word.
        if (term.Length < 2) yield break;
        var common = CommonKeywords.Any(keyword => (term.Length >= 3 && keyword.StartsWith(term, StringComparison.Ordinal)) || term.Contains(keyword, StringComparison.Ordinal));
        // The selection itself ranks above its actions, which all start with « Zone de l'écran ».
        var selectScore = Score(Fold("Sélectionner une zone de l'écran"), term, common, 80) is > 0 and var found ? Math.Max(found, 90) : 0;
        if (selectScore > 0) yield return SelectRow(selectScore);
        foreach (var action in RegionActions.All)
        {
            var score = Math.Max(Score(Fold(RowTitle(action)), term, common, 60),
                action.Keywords.Max(keyword => term.Length >= 3 && LauncherSearch.Score(Fold(keyword), term) >= 60 ? 40 : 0));
            if (score > 0) yield return ActionRow(action, score);
        }
    }

    public LauncherItem? Find(string id)
    {
        if (id == SelectId) return SelectRow(1);
        return RegionActions.FromId(id) is { } action ? ActionRow(action, 1) : null;
    }

    /// <summary>« Zone de l'écran : traduire ».</summary>
    public static string RowTitle(RegionActionInfo action) => $"Zone de l'écran : {char.ToLowerInvariant(action.Title[0])}{action.Title[1..]}";

    private LauncherItem SelectRow(int score)
    {
        var shortcut = shortcutLabel();
        var subtitle = "Sélectionner une partie de l'écran, puis choisir quoi en faire" + (shortcut is null ? "" : $" · {shortcut}");
        return new LauncherItem(SelectId, "Sélectionner une zone de l'écran", subtitle, SelectGlyph, Category, score,
            new LauncherAction("Sélectionner", _ => start(null)) { Glyph = SelectGlyph });
    }

    private LauncherItem ActionRow(RegionActionInfo action, int score) =>
        new(action.Id, RowTitle(action), $"{action.Subtitle} · {action.LocalityLabel}", action.Glyph, Category, score,
            new LauncherAction("Sélectionner une zone", _ => start(action.Kind)) { Glyph = action.Glyph });

    /// <summary>A real match (whole, start, inside, one typo) keeps its score; letters scattered through a long title do not
    /// count, so these rows never crowd a search for something else. A common word (« zone », « ocr ») brings them all.</summary>
    private static int Score(string title, string term, bool common, int whenCommon)
    {
        var score = LauncherSearch.Score(title, term);
        if (score >= 60) return score;
        return common ? whenCommon / 2 : 0;
    }

    private static string Fold(string text) => RegionActions.Fold(text).ToLowerInvariant();
}
