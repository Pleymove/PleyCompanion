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
            // Favourites first, then the most recent notes.
            foreach (var note in all.OrderByDescending(note => note.Favorite).Take(3)) yield return Row(note, rank--);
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
                    Math.Max(1, rank--), new LauncherAction("Restaurer et ouvrir", _ => { notes.Store.Restore(note.Id); notes.Open(note.Id); }),
                    new LauncherAction("Copier le texte", _ => copy(note.Content)))
                {
                    Actions = [new LauncherAction("Restaurer sans ouvrir", _ => notes.Store.Restore(note.Id), KeepOpen: true)
                        { Glyph = "\uE777", Done = $"« {note.DisplayTitle} » est de retour dans vos notes." }],
                };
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
            if (notes.Windows is { OpenCount: > 1 } windows) foreach (var command in OpenNotesCommands(windows, 98)) yield return command;
            var rank = 95;
            foreach (var note in all.OrderByDescending(note => note.Favorite)) yield return Row(note, Math.Max(1, rank--));
            yield break;
        }
        if (keyword is "favoris" or "favori" && query.Argument.Length == 0)
        {
            var rank = 99;
            foreach (var note in all.Where(note => note.Favorite)) yield return Row(note, Math.Max(1, rank--));
            yield break;
        }

        var newNoteScore = LauncherSearch.Score("Nouvelle note", query.Trimmed);
        if (newNoteScore >= 70) yield return NewNote("", newNoteScore);
        if (notes.Windows is { OpenCount: > 0 } openWindows)
            foreach (var command in OpenNotesCommands(openWindows, 0))
            {
                var score = LauncherSearch.Score(NoteSearch.Fold(command.Title), NoteSearch.Fold(query.Trimmed));
                if (score >= 60) yield return command with { Score = score };
            }
        foreach (var (note, score) in NoteSearch.Find(all, query.Trimmed)) yield return Row(note, score, query.Trimmed);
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
            text.Length == 0 ? null : new LauncherAction("Créer sans ouvrir", _ => notes.Create(text, open: false)))
        {
            // Built from what was typed: never written to launcher.json (frequents, favourites, aliases).
            IsPrivate = text.Length > 0,
        };
    }

    /// <summary>A note by its launcher id (« notes:… »), even renamed, for the launcher's favourites, frequents and aliases.</summary>
    public LauncherItem? Find(string id)
    {
        const string prefix = "notes:";
        if (!id.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var noteId = id[prefix.Length..];
        if (noteId.Length == 0 || noteId.Contains(':') || noteId is "new" or "arrange" or "close-all") return null;
        return notes.Store.Find(noteId) is { IsDeleted: false } note ? Row(note, 100) : null;
    }

    /// <summary>
    /// The pane beside the selected note (Ctrl + Y for the full view): its raw text, never rendered as markup, and a few
    /// facts. Built from the note already in memory, off the UI thread, only when the row is selected.
    /// </summary>
    internal static LauncherPreview PreviewOf(PleyNote note)
    {
        var facts = new List<LauncherFact>
        {
            new("Modifiée", note.UpdatedAt.ToLocalTime().ToString("d MMMM yyyy 'à' HH:mm", French)),
        };
        if (note.Tags is { Count: > 0 } tags) facts.Add(new LauncherFact("Étiquettes", string.Join(" ", tags.Select(tag => "#" + tag))));
        if (note.Favorite) facts.Add(new LauncherFact("Favori", "oui"));
        if (note.Origin == NoteOrigin.Assistant) facts.Add(new LauncherFact("Origine", "Réponse de Pley"));
        return new LauncherPreview(note.Content.Length == 0 ? "(note vide)" : note.Content) { Title = note.DisplayTitle, Facts = facts };
    }

    private static readonly System.Globalization.CultureInfo French = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>« Ranger les notes ouvertes » and « Fermer toutes les notes », for the open windows.</summary>
    private static IEnumerable<LauncherItem> OpenNotesCommands(INoteWindows windows, int score)
    {
        var count = windows.OpenCount;
        yield return new LauncherItem("notes:arrange", "Ranger les notes ouvertes",
            $"{count} {(count == 1 ? "note" : "notes")} côte à côte, à droite de l’écran", "\uF0E2", Category, score,
            new LauncherAction("Ranger", _ => windows.ArrangeOpen()));
        yield return new LauncherItem("notes:close-all", "Fermer toutes les notes",
            "Les fenêtres se ferment, les notes restent", "\uE8BB", Category, Math.Max(0, score - 1),
            new LauncherAction("Fermer", _ => windows.CloseAll()));
    }

    private LauncherItem Row(PleyNote note, int score, string? query = null)
    {
        var id = note.Id;
        var title = note.DisplayTitle;
        var pinned = note.Window.IsPinned;
        var favorite = note.Favorite;
        var kind = note.Origin == NoteOrigin.Assistant ? "Réponse de Pley" : "Note";
        var matched = query is null ? null : NoteSearch.MatchedLine(note, query);
        // Ctrl + K (Launcher/LauncherActions.cs). A note is edited in its own window, so Ctrl + E opens it there.
        return new LauncherItem(
            $"notes:{id}",
            title,
            (favorite ? "★ " : "") + kind + " · " + (matched ?? NoteSearch.Preview(note)),
            note.Origin == NoteOrigin.Assistant ? AnswerGlyph : NoteGlyph,
            Category,
            score,
            new LauncherAction("Ouvrir", _ => notes.Open(id)),
            new LauncherAction("Copier le texte", _ => copy(notes.Store.Find(id)?.Content ?? note.Content)))
        {
            LoadPreview = _ => Task.FromResult<LauncherPreview?>(PreviewOf(note)),
            Actions =
            [
                new LauncherAction("Modifier", _ => notes.Open(id)) { Shortcut = LauncherShortcut.Edit },
                new LauncherAction(pinned ? "Ne plus épingler" : "Épingler au premier plan", _ => SetPinned(id, !pinned), KeepOpen: true)
                {
                    Shortcut = LauncherShortcut.Pin,
                    Glyph = pinned ? "\uE77A" : "\uE718",
                    Done = pinned ? $"« {title} » n’est plus au premier plan." : $"« {title} » reste au premier plan.",
                },
                new LauncherAction(favorite ? "Retirer des favoris" : "Ajouter aux favoris", _ => notes.Store.SetFavorite(id, !favorite), KeepOpen: true)
                {
                    Shortcut = LauncherShortcut.Favorite,
                    Glyph = favorite ? "\uE8D9" : "\uE734",
                    Done = favorite ? $"« {title} » n’est plus dans les favoris." : $"« {title} » est dans les favoris.",
                },
                new LauncherAction("Exporter en Markdown (.md)…", _ => notes.Windows?.Export(id, NoteExportFormat.Markdown)) { Glyph = "\uEDE1" },
                new LauncherAction("Exporter en texte (.txt)…", _ => notes.Windows?.Export(id, NoteExportFormat.Text)) { Glyph = "\uE8A5" },
                new LauncherAction("Mettre à la corbeille", _ => notes.Store.MoveToBin(id), KeepOpen: true)
                {
                    Shortcut = LauncherShortcut.Delete,
                    IsDestructive = true,
                    Confirm = new LauncherConfirmation($"Mettre la note « {title} » à la corbeille ?",
                        "Elle reste 30 jours dans la corbeille : tapez « corbeille » pour la restaurer.", "Mettre à la corbeille"),
                    Done = $"« {title} » est dans la corbeille pour 30 jours.",
                },
            ],
        };
    }

    /// <summary>Keeps the note above other windows, or stops; an open window follows through the store's change.</summary>
    private void SetPinned(string id, bool pinned)
    {
        if (notes.Store.Find(id) is { IsDeleted: false } note && note.Window.IsPinned != pinned)
            notes.Store.SetWindow(id, note.Window with { IsPinned = pinned });
    }
}
