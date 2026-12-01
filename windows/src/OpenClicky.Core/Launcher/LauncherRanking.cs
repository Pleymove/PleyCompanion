// Ranking by use (« Classement selon l’usage », on by default): among the rows that match, the ones the person uses
// most, and most recently, come first. Exact title matches always stay on top, and the calculator stays first.
// Pure, so it is tested without the window; the window passes its rows with their key, category and title.

namespace OpenClicky.Core.Launcher;

public static class LauncherRanking
{
    public const string CalculatorCategory = "Calculatrice";

    /// <summary>
    /// The rows in their new order. Rows stay grouped by category (one heading each). Groups holding an exact title
    /// match come first, then groups holding used rows (most used first), then the others in their usual order.
    /// Within a group: exact matches, then used rows (most used first), then the others in their usual order.
    /// Nothing moves when ranking by use is off or the query is empty.
    /// </summary>
    public static IReadOnlyList<T> Arrange<T>(IReadOnlyList<T> rows, Func<T, string?> key, Func<T, string> category, Func<T, string> title,
        string query, LauncherPersonalization memory)
    {
        var term = LauncherActions.Fold(query).ToLowerInvariant();
        if (rows.Count < 2 || term.Length == 0 || !memory.RankByUsage) return rows;
        var ranked = rows.Select((row, index) => (Row: row, Index: index,
            Exact: LauncherActions.Fold(title(row)).ToLowerInvariant() == term,
            Use: key(row) is { Length: > 0 } id ? memory.Frecency(id) : 0)).ToList();
        var groups = ranked.GroupBy(entry => category(entry.Row))
            .Select((group, order) => (Category: group.Key, Order: order, Rows: group
                .OrderByDescending(entry => entry.Exact).ThenByDescending(entry => entry.Use).ThenBy(entry => entry.Index).ToList()))
            .OrderByDescending(group => group.Category == CalculatorCategory)
            .ThenByDescending(group => group.Rows.Any(entry => entry.Exact))
            .ThenByDescending(group => group.Rows.Max(entry => entry.Use))
            .ThenBy(group => group.Order);
        return groups.SelectMany(group => group.Rows.Select(entry => entry.Row)).ToList();
    }
}
