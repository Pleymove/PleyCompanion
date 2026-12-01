// Where providers' rows go among the launcher's own rows (calculator, commands, applications, files).
// A provider whose best row matches at least as well as the best application comes before the applications;
// otherwise it comes after them, so typing an application's name still opens it with Enter.

namespace OpenClicky.Core.Launcher;

public static class LauncherArrangement
{
    /// <summary>Splits the providers' rows (already in provider order) into those shown before and after the applications.</summary>
    /// <param name="bestApplicationScore">The best application's LauncherSearch.Score, or 0 when no application matches.</param>
    public static (IReadOnlyList<LauncherItem> BeforeApplications, IReadOnlyList<LauncherItem> AfterApplications) Split(
        IReadOnlyList<LauncherItem> items, LauncherQuery query, int bestApplicationScore)
    {
        var before = new List<LauncherItem>();
        var after = new List<LauncherItem>();
        // Rows stay grouped by category, so one heading shows per category.
        foreach (var group in items.GroupBy(item => item.Category))
        {
            var best = group.Max(item => item.Score);
            var first = !query.IsEmpty && (bestApplicationScore == 0 || best >= bestApplicationScore) ? before : after;
            first.AddRange(group);
        }
        return (before, after);
    }
}
