// Pley Notes in Alt + Espace: « Nouvelle note », quick capture (« note acheter du pain »), and every note by title or text.

using OpenClicky.Core.Launcher;

namespace OpenClicky.Core.Notes;

public sealed class NotesLauncherProvider : ILauncherProvider
{
    public const string Category = "Notes";
    public const string NewNoteGlyph = "";   // QuickNote
    public const string NoteGlyph = "";
    public const string AnswerGlyph = "";    // Message

    /// <summary>Typing one of these first captures the rest as a new note (« note acheter du pain »).</summary>
    public static readonly IReadOnlyList<string> CaptureKeywords = ["note", "n"];

    private readonly PleyNotesService notes;
    private readonly Action<string> copy;

    /// <param name="copy">Puts text on the clipboard (the launcher's Ctrl + Entrée on a note).</param>
    public NotesLauncherProvider(PleyNotesService notes, Action<string> copy)
    {
        this.notes = notes;
        this.copy = copy;
    }

    public string Id => "notes";

    public int Order => 20;

    public IEnumerable<LauncherItem> Search(LauncherQuery query)
    {
        var all = notes.Store.Notes;
        if (query.IsEmpty)
        {
            yield return NewNote("", 6);
            var rank = 5;
            foreach (var note in all.Take(3)) yield return Row(note, rank--);
            yield break;
        }

        var keyword = NoteSearch.Fold(query.Keyword);
        if (keyword == "corbeille")
        {
            // Deleted notes, for 30 days: Enter brings one back.
            var rank = 99;
            foreach (var note in notes.Store.Bin.Where(note => query.Argument.Length == 0 || NoteSearch.Score(note, query.Argument) > 0))
                yield return new LauncherItem($"notes:bin:{note.Id}", note.DisplayTitle,
                    $"Corbeille · supprimée le {note.DeletedAt:dd/MM/yyyy} · {NoteSearch.Preview(note)}", "\uE74D", "Corbeille de Pley Notes",
                    Math.Max(1, rank--), new LauncherAction("Restaurer", _ => { notes.Store.Restore(note.Id); notes.Open(note.Id); }));
            yield break;
        }
        if (CaptureKeywords.Contains(keyword) && query.Argument.Length > 0)
        {
            // « note acheter du pain »: the capture comes first; notes matching the rest follow.
            yield return NewNote(query.Argument, 100);
            foreach (var (note, score) in NoteSearch.Find(all, query.Argument)) yield return Row(note, Math.Min(score, 90));
            yield break;
        }
        if (keyword is "notes" or "note" && query.Argument.Length == 0)
        {
            yield return NewNote("", 100);
            var rank = 99;
            foreach (var note in all) yield return Row(note, Math.Max(1, rank--));
            yield break;
        }

        var newNoteScore = LauncherSearch.Score("Nouvelle note", query.Trimmed);
        if (newNoteScore >= 70) yield return NewNote("", newNoteScore);
        foreach (var (note, score) in NoteSearch.Find(all, query.Trimmed)) yield return Row(note, score);
        // Anything typed can become a note, below the real matches.
        yield return NewNote(query.Trimmed, 20);
    }

    private LauncherItem NewNote(string text, int score)
    {
        var title = text.Length == 0 ? "Nouvelle note" : $"Nouvelle note : {text}";
        return new LauncherItem("notes:new", title,
            text.Length == 0 ? "Créer une note flottante" : "Créer cette note et l’ouvrir",
            NewNoteGlyph, Category, score,
            new LauncherAction("Créer", _ => notes.Create(text)),
            text.Length == 0 ? null : new LauncherAction("Créer sans ouvrir", _ => notes.Create(text, open: false)));
    }

    private LauncherItem Row(PleyNote note, int score) => new(
        $"notes:{note.Id}",
        note.DisplayTitle,
        (note.Origin == NoteOrigin.Assistant ? "Réponse de Pley · " : "Note · ") + NoteSearch.Preview(note),
        note.Origin == NoteOrigin.Assistant ? AnswerGlyph : NoteGlyph,
        Category,
        score,
        new LauncherAction("Ouvrir", _ => notes.Open(note.Id)),
        new LauncherAction("Copier le texte", _ => copy(note.Content)));
}
