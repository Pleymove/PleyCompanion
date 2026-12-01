// What the rest of the app does with notes: the launcher, spoken commands and the assistant's written answers.
//
// The shared interface for written answers (IAnswerNotes) is meant for every component that shows the assistant's
// text on screen (the pointer's captions, the Teacher's board, the drawing stage): call AnswerNotes.Current?.Keep(...)
// to turn the text the person is reading into a real note, without depending on the notes' windows.

namespace OpenClicky.Core.Notes;

/// <summary>The floating windows, implemented by OpenClicky.Windows/Notes.</summary>
public interface INoteWindows
{
    /// <summary>Shows the note's window (creating it if needed). <paramref name="activate"/> false keeps the focus where it is.</summary>
    void Open(string noteId, bool activate);

    /// <summary>Closes the window without deleting the note.</summary>
    void Close(string noteId);
}

/// <summary>Turns the assistant's written text into notes. Set once by the app; null in tests and tools.</summary>
public interface IAnswerNotes
{
    /// <summary>
    /// Shows a long answer in a temporary floating note (replacing the previous temporary one). It becomes a kept note
    /// when the person keeps, edits or pins it; closing it otherwise sends it to the bin.
    /// </summary>
    PleyNote ShowAnswer(string question, string answer);

    /// <summary>Saves text the person is reading as a kept note and opens it.</summary>
    PleyNote Keep(string title, string content, bool open = true);
}

public static class AnswerNotes
{
    public static IAnswerNotes? Current { get; set; }
}

/// <summary>Which answers go to a floating note instead of the caption beside the pointer.</summary>
public static class AnswerDisplayPolicy
{
    public const string PreferenceKey = "notes.longAnswersInNote";
    public const int LongAnswerCharacters = 320;
    public const int LongAnswerLines = 4;

    public static bool IsLong(string answer)
    {
        var trimmed = answer.Trim();
        return trimmed.Length >= LongAnswerCharacters || trimmed.Split('\n').Count(line => line.Trim().Length > 0) >= LongAnswerLines;
    }
}

/// <summary>What a spoken note command did, in French, for the caption beside the pointer.</summary>
public sealed record NoteCommandOutcome(bool Succeeded, string Sentence);

public sealed class PleyNotesService : IAnswerNotes
{
    private readonly Func<DateTimeOffset> clock;
    private string? temporaryAnswerId;

    public PleyNotesService(PleyNotesStore store, INoteWindows? windows = null, Func<DateTimeOffset>? clock = null)
    {
        Store = store;
        Windows = windows;
        this.clock = clock ?? (() => DateTimeOffset.Now);
    }

    public PleyNotesStore Store { get; }

    public INoteWindows? Windows { get; set; }

    /// <summary>A new personal note from the launcher or a spoken command; opened unless asked otherwise.</summary>
    public PleyNote Create(string content, string title = "", bool open = true)
    {
        var note = Store.Create(title, content, NoteOrigin.Personal, window: new NoteWindowState { IsOpen = open });
        if (open) Windows?.Open(note.Id, activate: true);
        return note;
    }

    public void Open(string id, bool activate = true) => Windows?.Open(id, activate);

    // MARK: - IAnswerNotes

    public PleyNote ShowAnswer(string question, string answer)
    {
        var title = AnswerTitle(question);
        // The previous temporary answer is replaced in place (same window) unless the person kept it meanwhile.
        if (temporaryAnswerId is { } previousId && Store.ReplaceTemporaryAnswer(previousId, title, answer))
        {
            Windows?.Open(previousId, activate: false);
            return Store.Find(previousId)!;
        }
        var note = Store.Create(title, answer, NoteOrigin.Assistant, isKept: false, new NoteWindowState { IsOpen = true });
        temporaryAnswerId = note.Id;
        Windows?.Open(note.Id, activate: false);
        return note;
    }

    public PleyNote Keep(string title, string content, bool open = true)
    {
        var note = Store.Create(title, content, NoteOrigin.Assistant, isKept: true, new NoteWindowState { IsOpen = open });
        if (open) Windows?.Open(note.Id, activate: false);
        return note;
    }

    /// <summary>A temporary answer note's window was closed: to the bin, unless the person kept it.</summary>
    public void WindowClosed(string id)
    {
        if (Store.Find(id) is { IsKept: false, Origin: NoteOrigin.Assistant }) Store.MoveToBin(id);
        if (temporaryAnswerId == id) temporaryAnswerId = null;
    }

    private static string AnswerTitle(string question)
    {
        var trimmed = question.Trim();
        if (trimmed.Length == 0) return "Réponse de Pley";
        return trimmed.Length <= 60 ? trimmed : trimmed[..59].TrimEnd() + "…";
    }

    // MARK: - Spoken commands

    /// <summary>Runs a spoken note command. <paramref name="lastAnswer"/> is the assistant's last answer, for « garde ta réponse ».</summary>
    public NoteCommandOutcome Execute(NoteVoiceCommand command, (string Question, string Answer)? lastAnswer)
    {
        switch (command)
        {
            case NoteVoiceCommand.Create create:
                var created = Create(create.Content, create.Title);
                return new(true, create.Content.Length == 0
                    ? $"Note « {created.DisplayTitle} » créée. Vous pouvez l’écrire."
                    : $"Note « {created.DisplayTitle} » créée.");
            case NoteVoiceCommand.Append append:
                if (NoteSearch.BestByTitle(Store.Notes, append.NoteTitle) is not { } target)
                    return new(false, $"Je n’ai pas trouvé de note « {append.NoteTitle} ». Rien n’a été modifié.");
                Store.Append(target.Id, append.Content);
                Windows?.Open(target.Id, activate: false);
                return new(true, $"Ajouté à la fin de la note « {target.DisplayTitle} ».");
            case NoteVoiceCommand.Open open:
                if (NoteSearch.BestByTitle(Store.Notes, open.NoteTitle) is not { } note)
                    return new(false, $"Je n’ai pas trouvé de note « {open.NoteTitle} ».");
                Windows?.Open(note.Id, activate: true);
                return new(true, $"Note « {note.DisplayTitle} » ouverte.");
            case NoteVoiceCommand.KeepLastAnswer:
                if (temporaryAnswerId is { } shownId && Store.Find(shownId) is { IsDeleted: false } shown)
                {
                    Store.Keep(shown.Id);
                    return new(true, $"Réponse gardée dans la note « {shown.DisplayTitle} ».");
                }
                if (lastAnswer is not { } last || last.Answer.Trim().Length == 0)
                    return new(false, "Je n’ai pas encore de réponse à garder.");
                var kept = Keep(AnswerTitle(last.Question), last.Answer);
                return new(true, $"Réponse gardée dans la note « {kept.DisplayTitle} ».");
            default:
                return new(false, "Commande de note inconnue.");
        }
    }
}
