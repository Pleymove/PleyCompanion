// Finding notes as you type: by title first, then by text, ignoring case and French accents.

using System.Text;
using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Notes;

public static class NoteSearch
{
    /// <summary>Lower case without accents, one character for one character, so positions match the original text.</summary>
    public static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text) builder.Append(FoldCharacter(char.ToLowerInvariant(character)));
        return builder.ToString();
    }

    private static char FoldCharacter(char c) => c switch
    {
        'à' or 'á' or 'â' or 'ã' or 'ä' or 'å' => 'a',
        'ç' => 'c',
        'è' or 'é' or 'ê' or 'ë' => 'e',
        'ì' or 'í' or 'î' or 'ï' => 'i',
        'ñ' => 'n',
        'ò' or 'ó' or 'ô' or 'õ' or 'ö' => 'o',
        'ù' or 'ú' or 'û' or 'ü' => 'u',
        'ý' or 'ÿ' => 'y',
        'œ' => 'o',
        'æ' => 'a',
        '’' or '‘' => '\'',
        _ => c,
    };

    /// <summary>
    /// 0 when the note does not match; on LauncherSearch.Score's scale otherwise. Every word must be found, in any order,
    /// in the title, the text or the labels; a « #mot » word only matches a label (NoteTags). A favourite comes a little
    /// higher than an equal note.
    /// </summary>
    public static int Score(PleyNote note, string query)
    {
        var term = Fold(query.Trim());
        if (term.Length == 0) return 1;
        var words = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var tagWords = words.Where(word => word.Length > 1 && word[0] == '#').Select(word => word[1..]).ToList();
        var textWords = words.Where(word => word[0] != '#').ToArray();
        IReadOnlyList<string> tags = tagWords.Count == 0 ? [] : note.Tags;
        var tagScore = 0;
        foreach (var tagWord in tagWords)
        {
            if (tags.Contains(tagWord)) tagScore = Math.Max(tagScore, 90);
            else if (tags.Any(tag => tag.StartsWith(tagWord, StringComparison.Ordinal))) tagScore = Math.Max(tagScore, 70);
            else return 0;
        }
        var score = textWords.Length == 0 ? tagScore : TextScore(note, string.Join(' ', textWords), textWords);
        if (score == 0) return 0;
        if (tagWords.Count > 0) score = Math.Min(score, tagScore);
        return note.Favorite ? Math.Min(100, score + 3) : score;
    }

    private static int TextScore(PleyNote note, string term, string[] words)
    {
        var title = Fold(note.DisplayTitle);
        var titleScore = LauncherSearch.Score(title, term);
        if (titleScore >= 60) return titleScore;
        // Every word in the title, in any order (« pain courses » finds « Courses : pain »).
        if (words.Length > 1 && words.All(word => title.Contains(word, StringComparison.Ordinal))) return 65;
        var everything = title + "\n" + Fold(note.Content);
        if (words.All(word => everything.Contains(word, StringComparison.Ordinal))) return 50;
        // A label written without its # still finds the note.
        if (words.Length == 1 && note.Tags.Any(tag => tag.StartsWith(words[0], StringComparison.Ordinal))) return 45;
        return titleScore;
    }

    /// <summary>Matching notes, best first, then favourites, then most recently changed.</summary>
    public static IReadOnlyList<(PleyNote Note, int Score)> Find(IEnumerable<PleyNote> notes, string query) =>
        notes.Select(note => (Note: note, Score: Score(note, query)))
            .Where(hit => hit.Score > 0)
            .OrderByDescending(hit => hit.Score)
            .ThenByDescending(hit => hit.Note.Favorite)
            .ThenByDescending(hit => hit.Note.UpdatedAt)
            .ToList();

    /// <summary>
    /// The line of the text where the query's first word appears, trimmed around it, for a launcher row's subtitle:
    /// the person sees why the note matched. Null when the word is only in the title (the preview is enough).
    /// </summary>
    public static string? MatchedLine(PleyNote note, string query, int length = 90)
    {
        var word = Fold(query.Trim()).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(word => word[0] != '#');
        if (word is null || Fold(note.DisplayTitle).Contains(word, StringComparison.Ordinal)) return null;
        foreach (var line in note.Content.Split('\n'))
        {
            var at = Fold(line).IndexOf(word, StringComparison.Ordinal);
            if (at < 0) continue;
            var text = line.Trim();
            at = Fold(text).IndexOf(word, StringComparison.Ordinal);
            if (text.Length <= length) return text;
            var start = Math.Clamp(at - length / 3, 0, text.Length - length);
            return (start > 0 ? "…" : "") + text.Substring(start, length).Trim() + (start + length < text.Length ? "…" : "");
        }
        return null;
    }

    /// <summary>The note a spoken name means ("la note courses"), or null when none is close enough.</summary>
    public static PleyNote? BestByTitle(IEnumerable<PleyNote> notes, string spokenTitle)
    {
        var term = Fold(spokenTitle.Trim().TrimEnd('.', '!', '?'));
        if (term.Length == 0) return null;
        return notes.Select(note => (note, score: LauncherSearch.Score(Fold(note.DisplayTitle), term)))
            .Where(hit => hit.score >= 60)
            .OrderByDescending(hit => hit.score)
            .ThenByDescending(hit => hit.note.UpdatedAt)
            .Select(hit => hit.note)
            .FirstOrDefault();
    }

    /// <summary>A short preview of a note's text for a launcher row.</summary>
    public static string Preview(PleyNote note, int length = 90)
    {
        var text = string.Join(' ', note.Content.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(part => part.Trim()));
        if (note.Title.Length == 0 && text.StartsWith(note.DisplayTitle, StringComparison.Ordinal))
            text = text[Math.Min(text.Length, note.DisplayTitle.TrimEnd('…').Length)..].Trim();
        if (text.Length == 0) return "Note vide";
        return text.Length <= length ? text : text[..(length - 1)].TrimEnd() + "…";
    }
}
