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

    /// <summary>0 when the note does not match; on LauncherSearch.Score's scale otherwise.</summary>
    public static int Score(PleyNote note, string query)
    {
        var term = Fold(query.Trim());
        if (term.Length == 0) return 1;
        var titleScore = LauncherSearch.Score(Fold(note.DisplayTitle), term);
        if (titleScore >= 60) return titleScore;
        var content = Fold(note.Content);
        var words = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.All(word => content.Contains(word, StringComparison.Ordinal))) return 50;
        return titleScore;
    }

    /// <summary>Matching notes, best first, then most recently changed.</summary>
    public static IReadOnlyList<(PleyNote Note, int Score)> Find(IEnumerable<PleyNote> notes, string query) =>
        notes.Select(note => (Note: note, Score: Score(note, query)))
            .Where(hit => hit.Score > 0)
            .OrderByDescending(hit => hit.Score)
            .ThenByDescending(hit => hit.Note.UpdatedAt)
            .ToList();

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
