// The ranking behind Pley Memory's searches (the memories given with a question, the vault notes, Alt + Espace), on this PC
// and without any model. Each text is cut into its meaningful words (MemoryRelevance.Words, kept with their repeats),
// reduced to a root so a family matches (« voyage », « voyager », « voyages » ; « chat », « chats »), and scored like a
// search engine (BM25): a word that few notes hold counts more than a word that most notes hold, a word said again counts
// a little more, a long note is not favoured for its length. A note's title counts three times, its tags and aliases
// twice, and a note that holds every word of the question goes before one that holds only some.

using System.Text.RegularExpressions;
using OpenClicky.Core.Notes;

namespace OpenClicky.Core.PleyMemory;

/// <summary>A text's roots and how often each comes.</summary>
public sealed class KnowledgeTerms
{
    public static readonly KnowledgeTerms Empty = new(new Dictionary<string, int>(StringComparer.Ordinal), 0);

    public KnowledgeTerms(IReadOnlyDictionary<string, int> counts, int length)
    {
        Counts = counts;
        Length = length;
    }

    public IReadOnlyDictionary<string, int> Counts { get; }

    /// <summary>How many meaningful words the text holds.</summary>
    public int Length { get; }

    public int this[string root] => Counts.TryGetValue(root, out var count) ? count : 0;

    public bool Contains(string root) => Counts.ContainsKey(root);
}

/// <summary>A document as the search sees it: its body, its title, and its tags and aliases.</summary>
public sealed record KnowledgeDocument(KnowledgeTerms Body, KnowledgeTerms Title, KnowledgeTerms Keywords);

/// <summary>How many documents hold each root, for the weight of a word.</summary>
public sealed class KnowledgeCorpus
{
    private readonly Dictionary<string, int> documentFrequency = new(StringComparer.Ordinal);

    public KnowledgeCorpus(IEnumerable<KnowledgeDocument> documents)
    {
        var total = 0L;
        foreach (var document in documents)
        {
            Count++;
            total += document.Body.Length;
            var roots = new HashSet<string>(document.Body.Counts.Keys, StringComparer.Ordinal);
            roots.UnionWith(document.Title.Counts.Keys);
            roots.UnionWith(document.Keywords.Counts.Keys);
            foreach (var root in roots) documentFrequency[root] = documentFrequency.GetValueOrDefault(root) + 1;
        }
        AverageLength = Count == 0 ? 1 : Math.Max(1, (double)total / Count);
    }

    public int Count { get; }

    public double AverageLength { get; }

    /// <summary>A root's weight: high when few documents hold it, never negative.</summary>
    public double Weight(string root)
    {
        var frequency = documentFrequency.GetValueOrDefault(root);
        return Math.Log(1 + (Count - frequency + 0.5) / (frequency + 0.5));
    }
}

public static partial class KnowledgeSearch
{
    private const double K1 = 1.2;
    private const double B = 0.75;
    private const double TitleWeight = 3;
    private const double KeywordWeight = 2;

    /// <summary>A word's root: six letters or more cut to five, a plural « s » or « x » dropped from a shorter one.</summary>
    public static string Root(string word)
    {
        if (word.Length >= 6) return word[..5];
        if (word.Length >= 4 && word[^1] is 's' or 'x' && char.IsLetter(word[^2])) return word[..^1];
        return word;
    }

    /// <summary>A question's distinct roots, in order.</summary>
    public static IReadOnlyList<string> QueryRoots(string? question) =>
        MemoryRelevance.Words(question).Select(Root).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The roots of a text with their counts.</summary>
    public static KnowledgeTerms Terms(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return KnowledgeTerms.Empty;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var length = 0;
        foreach (var word in MemoryRelevance.AllWords(text))
        {
            var root = Root(word);
            counts[root] = counts.GetValueOrDefault(root) + 1;
            length++;
        }
        return new KnowledgeTerms(counts, length);
    }

    public static KnowledgeDocument Document(string? body, string? title = null, IEnumerable<string>? keywords = null) =>
        new(Terms(body), Terms(title), Terms(keywords is null ? null : string.Join(' ', keywords)));

    /// <summary>How many of the question's roots the document holds, anywhere.</summary>
    public static int Matched(IReadOnlyList<string> roots, KnowledgeDocument document) =>
        roots.Count(root => document.Body.Contains(root) || document.Title.Contains(root) || document.Keywords.Contains(root));

    /// <summary>The document's score for the question's roots (0 when it holds none).</summary>
    public static double Score(IReadOnlyList<string> roots, KnowledgeDocument document, KnowledgeCorpus corpus)
    {
        if (roots.Count == 0) return 0;
        var score = 0.0;
        var matched = 0;
        foreach (var root in roots)
        {
            var body = document.Body[root];
            var title = document.Title[root];
            var keyword = document.Keywords[root];
            if (body + title + keyword == 0) continue;
            matched++;
            var frequency = body + TitleWeight * Math.Min(title, 2) + KeywordWeight * Math.Min(keyword, 2);
            var norm = K1 * (1 - B + B * document.Body.Length / corpus.AverageLength);
            score += corpus.Weight(root) * frequency * (K1 + 1) / (frequency + norm);
        }
        if (matched == 0) return 0;
        // Holding every word of the question counts: half the score for a single word of two, all of it for both.
        return score * (0.5 + 0.5 * matched / roots.Count);
    }

    /// <summary>The tags and aliases of a note: « tags: [voyage, japon] », « - japon » under tags or aliases, and « #japon » in the text.</summary>
    public static IReadOnlyList<string> Keywords(string frontMatter, string body)
    {
        var keywords = new List<string>();
        string? list = null;
        foreach (var raw in (frontMatter ?? "").Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (FrontMatterKey().Match(line) is { Success: true } key)
            {
                list = key.Groups["key"].Value.ToLowerInvariant() is "tags" or "tag" or "aliases" or "alias" ? key.Groups["key"].Value : null;
                if (list is not null) keywords.AddRange(SplitList(key.Groups["value"].Value));
                continue;
            }
            if (list is not null && ListItem().Match(line) is { Success: true } item) keywords.Add(item.Groups["value"].Value);
            else if (line.Trim().Length > 0) list = null;
        }
        foreach (Match tag in InlineTag().Matches(body ?? "")) keywords.Add(tag.Groups["tag"].Value);
        return keywords.Select(keyword => keyword.Trim().Trim('"', '\'', '#').Replace('/', ' ').Replace('_', ' '))
            .Where(keyword => keyword.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(40).ToList();
    }

    private static IEnumerable<string> SplitList(string value) =>
        value.Trim().TrimStart('[').TrimEnd(']').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// About <paramref name="length"/> characters of <paramref name="text"/> where the question's words gather most: the
    /// window holding the most different roots, then the earliest.
    /// </summary>
    public static string Excerpt(string text, IReadOnlyList<string> roots, int length)
    {
        var clean = text.Trim();
        if (clean.Length <= length) return clean;
        var folded = NoteSearch.Fold(clean);
        var hits = new List<(int Index, string Root)>();
        foreach (var root in roots)
        {
            if (root.Length == 0) continue;
            for (var index = folded.IndexOf(root, StringComparison.Ordinal); index >= 0 && hits.Count < 400; index = folded.IndexOf(root, index + root.Length, StringComparison.Ordinal))
                hits.Add((index, root));
        }
        var start = 0;
        if (hits.Count > 0)
        {
            hits.Sort((left, right) => left.Index.CompareTo(right.Index));
            var span = length * 2 / 3;
            var best = (Count: -1, Index: 0);
            for (var first = 0; first < hits.Count; first++)
            {
                var distinct = new HashSet<string>(StringComparer.Ordinal);
                for (var next = first; next < hits.Count && hits[next].Index - hits[first].Index <= span; next++) distinct.Add(hits[next].Root);
                if (distinct.Count > best.Count) best = (distinct.Count, hits[first].Index);
            }
            start = Math.Max(0, best.Index - length / 4);
            if (start > 0)
            {
                var space = clean.IndexOf(' ', start);
                if (space > 0 && space < best.Index) start = space + 1;
            }
        }
        var take = Math.Min(length, clean.Length - start);
        return (start > 0 ? "…" : "") + clean.Substring(start, take).Trim() + (start + take < clean.Length ? "…" : "");
    }

    [GeneratedRegex(@"^(?<key>[A-Za-z][\w-]*)\s*:\s*(?<value>.*)$")]
    private static partial Regex FrontMatterKey();

    [GeneratedRegex(@"^\s+-\s+(?<value>.+)$|^-\s+(?<value>.+)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"(?:^|\s)#(?<tag>[\p{L}\p{N}_/-]*\p{L}[\p{L}\p{N}_/-]*)")]
    private static partial Regex InlineTag();
}
