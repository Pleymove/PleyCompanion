//
//  SnippetSearch.cs
//  PleyCompanion (Extraits de texte)
//
//  Ranking snippets for the launcher and the management window, and preparing a snippet's text for
//  the app it goes into (date placeholders, Windows line breaks). Pure functions: no disk, no clock
//  except the one passed in.
//

using System.Globalization;
using System.Text.RegularExpressions;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Snippets;

public sealed record SnippetMatch(Snippet Snippet, int Score);

/// <summary>A snippet with its searchable fields already folded (upper case, no accents), built once per change.</summary>
public sealed class SnippetSearchEntry
{
    /// <summary>Only the start of a long text is searched: enough to find a snippet by a phrase it opens with.</summary>
    public const int SearchedContentLength = 4_000;

    public SnippetSearchEntry(Snippet snippet)
    {
        Snippet = snippet;
        Title = SnippetRules.Fold(snippet.Title);
        Keywords = snippet.Keywords.Select(SnippetRules.Fold).ToArray();
        Abbreviation = snippet.Abbreviation is { Length: > 0 } abbreviation ? SnippetRules.Fold(abbreviation) : null;
        Category = snippet.Category is { Length: > 0 } category ? SnippetRules.Fold(category) : null;
        Content = SnippetRules.Fold(snippet.Content.Length > SearchedContentLength ? snippet.Content[..SearchedContentLength] : snippet.Content);
    }

    public Snippet Snippet { get; }
    internal string Title { get; }
    internal IReadOnlyList<string> Keywords { get; }
    internal string? Abbreviation { get; }
    internal string? Category { get; }
    internal string Content { get; }
}

public static class SnippetSearch
{
    public static IReadOnlyList<SnippetSearchEntry> Index(IEnumerable<Snippet> snippets) =>
        snippets.Select(snippet => new SnippetSearchEntry(snippet)).ToArray();

    public static IReadOnlyList<SnippetMatch> Search(IEnumerable<Snippet> snippets, string query, string? category = null, bool favoritesOnly = false) =>
        Search(Index(snippets), query, category, favoritesOnly);

    /// <summary>
    /// Snippets matching <paramref name="query"/>, best first, on LauncherSearch.Score's scale (100 = exact).
    /// Searched, accents and case ignored: the abbreviation (an exact one wins), the title, the keywords, the
    /// category, and the text itself from three characters on. Favourites and often-used snippets come first among
    /// equals. An empty query lists favourites, then the most recently used, with low scores (1 to 10).
    /// </summary>
    public static IReadOnlyList<SnippetMatch> Search(IEnumerable<SnippetSearchEntry> entries, string query, string? category = null, bool favoritesOnly = false)
    {
        var term = SnippetRules.Fold(query.Trim());
        var matches = new List<SnippetMatch>();
        foreach (var entry in entries)
        {
            var snippet = entry.Snippet;
            if (favoritesOnly && !snippet.IsFavorite) continue;
            if (category is not null && !string.Equals(snippet.Category, category, StringComparison.CurrentCultureIgnoreCase)) continue;
            var score = term.Length == 0 ? EmptyQueryScore(snippet) : Score(entry, term);
            if (score > 0) matches.Add(new SnippetMatch(snippet, score));
        }
        return matches
            .OrderByDescending(match => match.Score)
            .ThenByDescending(match => match.Snippet.IsFavorite)
            .ThenByDescending(match => match.Snippet.UseCount)
            .ThenByDescending(match => match.Snippet.LastUsedAt ?? DateTimeOffset.MinValue)
            .ThenBy(match => match.Snippet.Title, StringComparer.Create(CultureInfo.GetCultureInfo("fr-FR"), ignoreCase: true))
            .ToArray();
    }

    /// <summary>One snippet against a folded (upper case, no accents) term; 0 when it does not match.</summary>
    internal static int Score(SnippetSearchEntry entry, string foldedTerm)
    {
        if (entry.Abbreviation == foldedTerm) return 100;
        var best = LauncherSearch.Score(entry.Title, foldedTerm);
        foreach (var keyword in entry.Keywords)
            best = Math.Max(best, LauncherSearch.Score(keyword, foldedTerm) - 5);
        if (entry.Abbreviation is { } abbreviation && abbreviation.StartsWith(foldedTerm, StringComparison.Ordinal))
            best = Math.Max(best, 80);
        if (entry.Category is { } category)
            best = Math.Max(best, LauncherSearch.Score(category, foldedTerm) - 25);
        if (best < 30 && foldedTerm.Length >= 3 && entry.Content.Contains(foldedTerm, StringComparison.Ordinal))
            best = 30;
        if (best <= 0) return 0;
        if (best >= 100) return 100;
        // Small nudges that never lift a weaker kind of match above an exact one.
        var bonus = (entry.Snippet.IsFavorite ? 3 : 0) + Math.Min(2, entry.Snippet.UseCount / 5);
        return Math.Min(99, best + bonus);
    }

    private static int EmptyQueryScore(Snippet snippet)
    {
        if (snippet.IsFavorite) return 10;
        if (snippet.LastUsedAt is not null) return Math.Clamp(3 + snippet.UseCount, 3, 8);
        return 0;
    }
}

/// <summary>A snippet's text as it goes into an app.</summary>
public static class SnippetText
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    // {{date}} writes "{date}" as it is; {date} is replaced. Unknown names stay untouched.
    private static readonly Regex Placeholder = new(@"\{\{([\p{L}-]+)\}\}|\{([\p{L}-]+)\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The placeholders a snippet can hold, with what each one becomes (shown in the editor).</summary>
    public static IReadOnlyList<(string Placeholder, string Meaning)> Placeholders { get; } =
    [
        ("{date}", "la date du jour (01/12/2026)"),
        ("{heure}", "l’heure (08:30)"),
        ("{date-heure}", "la date et l’heure"),
        ("{jour}", "le jour de la semaine (mardi)"),
        ("{presse-papiers}", "le dernier texte copié"),
    ];

    /// <summary>
    /// Replaces the placeholders, then gives every line break the Windows form (CR LF). <paramref name="clipboardText"/>
    /// is asked only when the text holds {presse-papiers} (or Raycast's {clipboard}), once; null or missing gives "".
    /// </summary>
    public static string Prepare(string content, DateTimeOffset now, Func<string?>? clipboardText = null) =>
        WindowsLineBreaks(ExpandPlaceholders(content, now, clipboardText));

    public static string ExpandPlaceholders(string content, DateTimeOffset now, Func<string?>? clipboardText = null)
    {
        string? clipboard = null;
        var clipboardRead = false;
        return Placeholder.Replace(content, match =>
        {
            if (match.Groups[1].Success) return "{" + match.Groups[1].Value + "}";
            switch (match.Groups[2].Value.ToLowerInvariant())
            {
                case "date": return now.ToString("dd/MM/yyyy", French);
                case "heure" or "time": return now.ToString("HH:mm", French);
                case "date-heure" or "datetime": return now.ToString("dd/MM/yyyy HH:mm", French);
                case "jour" or "day": return now.ToString("dddd", French);
                // Raycast's names too, so imported snippets keep working.
                case "presse-papiers" or "clipboard":
                    if (!clipboardRead)
                    {
                        clipboardRead = true;
                        try { clipboard = clipboardText?.Invoke(); }
                        catch (Exception error) when (error is not OutOfMemoryException) { clipboard = null; }
                    }
                    return clipboard ?? "";
                case "uuid": return Guid.NewGuid().ToString();
                default: return match.Value;
            }
        });
    }

    /// <summary>"a\nb\r\nc\rd" → "a\r\nb\r\nc\r\nd".</summary>
    public static string WindowsLineBreaks(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", "\r\n", StringComparison.Ordinal);
}
