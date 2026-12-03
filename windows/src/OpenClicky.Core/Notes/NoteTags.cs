// Labels in Pley Notes (night mission of 1 December 2026): a « #mot » written anywhere in a note's text is a label, as in
// most note apps. Nothing to manage: write « #courses » and the note is found with « #courses » in Alt + Espace.
// A Markdown heading (« # Titre », with a space) is not a label, nor is « #1 » or a colour such as « #FFD966 » alone,
// nor anything inside `code` or a fenced code block.

namespace OpenClicky.Core.Notes;

public static class NoteTags
{
    public const int MaximumLength = 40;

    /// <summary>The labels of a text, folded (lower case, no accents), without the #, in order of first use.</summary>
    public static IReadOnlyList<string> Of(string content)
    {
        var tags = new List<string>();
        var inFence = false;
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }
            if (inFence) continue;
            var inCode = false;
            for (var index = 0; index < line.Length; index++)
            {
                var character = line[index];
                if (character == '`') { inCode = !inCode; continue; }
                if (inCode || character != '#') continue;
                // Starts a word: at the start of the line or after a space or an opening mark.
                if (index > 0 && !(char.IsWhiteSpace(line[index - 1]) || line[index - 1] is '(' or '[' or ',' or ';')) continue;
                var end = index + 1;
                while (end < line.Length && (char.IsLetterOrDigit(line[end]) || line[end] is '-' or '_' or '/')) end++;
                var word = line[(index + 1)..end].TrimEnd('-', '_', '/');
                index = end - 1;
                if (word.Length == 0 || word.Length > MaximumLength || !char.IsLetter(word[0])) continue;
                if (word.Length is 3 or 6 or 8 && word.All(Uri.IsHexDigit) && word.Any(char.IsDigit)) continue; // a colour
                var folded = NoteSearch.Fold(word);
                if (!tags.Contains(folded)) tags.Add(folded);
            }
        }
        return tags;
    }

    /// <summary>Every label in these notes with how many notes carry it, most used first.</summary>
    public static IReadOnlyList<(string Tag, int Count)> All(IEnumerable<PleyNote> notes) =>
        notes.SelectMany(note => note.Tags).GroupBy(tag => tag, StringComparer.Ordinal)
            .Select(group => (Tag: group.Key, Count: group.Count()))
            .OrderByDescending(entry => entry.Count).ThenBy(entry => entry.Tag, StringComparer.Ordinal)
            .ToList();
}
