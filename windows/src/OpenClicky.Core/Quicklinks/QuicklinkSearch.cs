// Finding quicklinks from the launcher's text. "you" finds YouTube by name, "yt" by keyword, and
// "yt chats de bureau" finds YouTube with "chats de bureau" as the search text. Accents and case do not
// matter ("wikipedia" finds "Wikipédia"). In memory and allocation-light: it runs on every keystroke.

using System.Globalization;
using System.Text;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Quicklinks;

/// <param name="Argument">The search text for {query}, as typed (accents and case kept); "" when none.</param>
/// <param name="Score">On LauncherSearch.Score's scale: 0 hidden, 100 exact.</param>
public sealed record QuicklinkMatch(Quicklink Link, string Argument, int Score);

public static class QuicklinkSearch
{
    /// <summary>The best matches, best first. An empty text returns the favourites, most opened first, with a low score.</summary>
    public static IReadOnlyList<QuicklinkMatch> Find(IReadOnlyList<Quicklink> links, string? text, int max = LauncherProviderRegistry.MaxPerProvider)
    {
        var trimmed = (text ?? "").Trim();
        if (trimmed.Length == 0)
        {
            return links.Where(link => link.Favorite)
                .OrderByDescending(link => link.OpenCount).ThenBy(link => link.Name, StringComparer.CurrentCultureIgnoreCase)
                .Take(max)
                .Select((link, rank) => new QuicklinkMatch(link, "", Math.Max(1, 10 - rank)))
                .ToList();
        }

        var words = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var normalizedWords = words.Select(Normalize).ToArray();
        var whole = string.Join(' ', normalizedWords);
        var matches = new List<QuicklinkMatch>();
        foreach (var link in links)
        {
            var name = Normalize(link.Name);
            var keywords = link.Keywords.Select(Normalize).ToArray();
            var score = WholeScore(name, keywords, Normalize(link.Host), whole);
            var argument = "";
            if (link.TakesQuery && words.Length > 1)
            {
                // Try every split point: "google maps tour eiffel" → "google maps" + "tour eiffel".
                for (var split = words.Length - 1; split >= 1; split--)
                {
                    var head = string.Join(' ', normalizedWords[..split]);
                    var headScore = HeadScore(name, keywords, head, split);
                    if (headScore == 0 || headScore < score) continue;
                    score = headScore;
                    argument = string.Join(' ', words[split..]);
                    break;
                }
            }
            if (score <= 0) continue;
            var bonus = (link.Favorite ? 5 : 0) + Math.Min(link.OpenCount, 20) / 4;
            matches.Add(new QuicklinkMatch(link, argument, Math.Min(100, score + bonus)));
        }
        return matches.OrderByDescending(match => match.Score)
            .ThenByDescending(match => match.Link.OpenCount)
            .ThenBy(match => match.Link.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(max)
            .ToList();
    }

    /// <summary>The whole text against the name, the keywords and the site.</summary>
    private static int WholeScore(string name, string[] keywords, string host, string text)
    {
        var score = LauncherSearch.Score(name, text);
        foreach (var keyword in keywords)
        {
            if (keyword == text) return 100;
            if (keyword.StartsWith(text, StringComparison.Ordinal)) score = Math.Max(score, 80);
        }
        if (text.Length >= 3 && host.Contains(text, StringComparison.Ordinal)) score = Math.Max(score, 55);
        return score;
    }

    /// <summary>
    /// How well the words before the search text name the link: a keyword, the whole name or its start.
    /// More words is more specific, so "google maps tour eiffel" picks Google Maps over Google's "google".
    /// </summary>
    private static int HeadScore(string name, string[] keywords, string head, int headWords)
    {
        var specificity = 3 * Math.Min(headWords, 3);
        if (keywords.Contains(head)) return 91 + specificity;
        if (name == head) return 90 + specificity;
        if (head.Length >= 2 && name.StartsWith(head, StringComparison.Ordinal)) return 80 + specificity;
        return 0;
    }

    /// <summary>Upper case without accents: "Wikipédia" → "WIKIPEDIA".</summary>
    internal static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(char.ToUpperInvariant(c));
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
