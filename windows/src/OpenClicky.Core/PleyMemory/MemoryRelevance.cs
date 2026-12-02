// How close a memory or a note is to a question, on this PC and without any model: the question's meaningful words
// (lower case, no accents, French and English small words left out) are looked for in the text; a long word also
// matches its family by its first five letters (« voyage », « voyager », « voyages »), a short one its plural. The
// ranking itself is KnowledgeSearch's. Fast enough to run on every
// question over a few hundred memories and a few thousand note excerpts.

using OpenClicky.Core.Notes;

namespace OpenClicky.Core.PleyMemory;

public static class MemoryRelevance
{
    private static readonly HashSet<string> SmallWords = new(StringComparer.Ordinal)
    {
        "les", "des", "une", "est", "que", "qui", "quoi", "dans", "pour", "par", "sur", "avec", "sans", "sous", "mais", "ou", "donc",
        "car", "pas", "plus", "moins", "tres", "trop", "bien", "tout", "tous", "toute", "toutes", "cette", "ces", "cet", "son", "sa",
        "ses", "mon", "mes", "ton", "tes", "notre", "nos", "votre", "vos", "leur", "leurs", "elle", "ils", "elles", "nous", "vous",
        "moi", "toi", "lui", "eux", "fait", "faire", "peux", "peut", "veux", "veut", "comment", "pourquoi", "quand", "quel", "quelle",
        "quels", "quelles", "est-ce", "c'est", "qu'est-ce", "aussi", "alors", "encore", "deja", "ici", "la-bas", "avoir", "etre", "suis",
        "sont", "ete", "etait", "dit", "dis", "dire", "the", "and", "for", "with", "what", "how", "why", "this", "that", "you", "your",
        "are", "can", "could", "would", "should", "about", "from", "have", "has", "was", "were", "will", "est-il", "y-a-t-il", "aux",
        "chez", "entre", "vers", "comme", "rien", "chose", "choses", "quelque", "explique", "montre", "donne", "aide", "aider",
    };

    /// <summary>The meaningful words of a text: folded, three letters or more, small words left out, each once.</summary>
    public static IReadOnlyList<string> Words(string? text) => AllWords(text).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The meaningful words of a text in order, with their repeats (KnowledgeSearch counts them).</summary>
    public static IEnumerable<string> AllWords(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) yield break;
        var folded = NoteSearch.Fold(text);
        var start = -1;
        for (var i = 0; i <= folded.Length; i++)
        {
            var isWordCharacter = i < folded.Length && (char.IsLetterOrDigit(folded[i]) || folded[i] == '-');
            if (isWordCharacter)
            {
                if (start < 0) start = i;
                continue;
            }
            if (start >= 0)
            {
                var word = folded[start..i].Trim('-');
                if (word.Length >= 3 && !SmallWords.Contains(word)) yield return word;
                start = -1;
            }
        }
    }

    /// <summary>The words' roots (KnowledgeSearch.Root): a word of six letters or more cut to its first five, a plural dropped.</summary>
    public static IReadOnlyList<string> Roots(IEnumerable<string> words) =>
        words.Select(KnowledgeSearch.Root).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>How many of the question's roots the text holds (0 when none).</summary>
    public static int Score(IReadOnlyList<string> questionRoots, string text)
    {
        if (questionRoots.Count == 0 || string.IsNullOrEmpty(text)) return 0;
        var textRoots = Roots(Words(text));
        if (textRoots.Count == 0) return 0;
        var set = new HashSet<string>(textRoots, StringComparer.Ordinal);
        return questionRoots.Count(set.Contains);
    }
}
