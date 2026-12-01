// Orders what the index or the folder scan found. The index returns the most recently modified matches; this file
// puts the best names first (exact name, then start of the name, then start of a word, then anywhere), with a small
// bonus for recent files and folders, on the launcher's 0 to 100 scale (LauncherSearch.Score).

using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.FileSearch;

public static class FileSearchRanking
{
    /// <summary>
    /// The best <paramref name="limit"/> hits: excluded, hidden and system items removed, every word and extension
    /// required, duplicates dropped, best score first, then the most recent.
    /// </summary>
    public static IReadOnlyList<(FileHit Hit, int Score)> Rank(IEnumerable<FileHit> hits, FileSearchQuery query,
        FileExclusions exclusions, DateTimeOffset now, int limit)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return hits
            .Where(hit => !hit.IsHiddenOrSystem && query.Matches(hit.Name) && !exclusions.Excludes(hit.Path) && seen.Add(hit.Path))
            .Select(hit => (Hit: hit, Score: Score(hit, query, now)))
            .Where(ranked => ranked.Score > 0)
            .OrderByDescending(ranked => ranked.Score)
            .ThenByDescending(ranked => ranked.Hit.Modified ?? DateTimeOffset.MinValue)
            .ThenBy(ranked => ranked.Hit.Path.Length)
            .Take(Math.Max(0, limit))
            .ToList();
    }

    /// <summary>The hit's score from 1 to 100, or 0 when its name doesn't hold every word.</summary>
    public static int Score(FileHit hit, FileSearchQuery query, DateTimeOffset now)
    {
        if (!query.Matches(hit.Name)) return 0;
        var name = FileSearchText.Fold(hit.Name);
        var stem = hit.IsFolder ? name : FileSearchText.Fold(Path.GetFileNameWithoutExtension(hit.Name));
        int score;
        if (query.Terms.Count == 0) score = 50;
        else
        {
            var whole = FileSearchText.Fold(string.Join(' ', query.Terms));
            // "rapport annuel" typed as one phrase that is the whole name, or its start.
            if (stem == whole || name == whole) score = 96;
            else if (stem.StartsWith(whole, StringComparison.Ordinal)) score = 86;
            else score = query.Terms.Min(term => TermScore(stem, name, FileSearchText.Fold(term)));
        }
        score += Recency(hit.Modified, now);
        if (hit.IsFolder) score += 2;
        return Math.Clamp(score, 1, 100);
    }

    private static int TermScore(string stem, string name, string term)
    {
        if (stem.StartsWith(term, StringComparison.Ordinal)) return 82;
        if (WordStart(stem, term)) return 76;
        if (name.Contains(term, StringComparison.Ordinal)) return 66;
        return 0;
    }

    /// <summary>True when <paramref name="term"/> starts a word of <paramref name="text"/> ("annuel" in "rapport-annuel").</summary>
    private static bool WordStart(string text, string term)
    {
        for (var index = text.IndexOf(term, StringComparison.Ordinal); index >= 0; index = text.IndexOf(term, index + 1, StringComparison.Ordinal))
            if (index == 0 || !char.IsLetterOrDigit(text[index - 1])) return true;
        return false;
    }

    private static int Recency(DateTimeOffset? modified, DateTimeOffset now)
    {
        if (modified is not { } when) return 0;
        var age = now - when;
        if (age < TimeSpan.FromDays(1)) return 6;
        if (age < TimeSpan.FromDays(7)) return 4;
        if (age < TimeSpan.FromDays(30)) return 2;
        return 0;
    }
}
