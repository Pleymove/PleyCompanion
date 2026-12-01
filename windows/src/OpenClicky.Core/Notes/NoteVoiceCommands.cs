// Spoken note commands, recognised on this PC before anything is sent to an AI provider:
//   « Crée une note : acheter du pain »            → a new note
//   « Crée une note intitulée Courses : du pain »   → a new note with a title
//   « Prends note que la réunion est à 15 h »       → a new note
//   « Ajoute à la note Courses : des œufs »         → text added at the end of « Courses »
//   « Complète la note Courses avec des œufs »      → the same
//   « Ouvre la note Courses »                       → its window
//   « Garde ta réponse en note »                    → the last answer as a note
// Anything else is a question for the assistant, as before.

using System.Text.RegularExpressions;

namespace OpenClicky.Core.Notes;

public abstract record NoteVoiceCommand
{
    public sealed record Create(string Title, string Content) : NoteVoiceCommand;
    public sealed record Append(string NoteTitle, string Content) : NoteVoiceCommand;
    public sealed record Open(string NoteTitle) : NoteVoiceCommand;
    public sealed record KeepLastAnswer : NoteVoiceCommand;
}

public static partial class NoteVoiceCommands
{
    // Patterns run on NoteSearch.Fold(text): lower case, no accents, same length, so groups index the original text.
    private const string Lead = @"^(?:(?:pley|ok pley|dis pley)\s*,?\s*)?(?:(?:est-ce que )?(?:tu peux|peux-tu|pourrais-tu)\s+)?";
    private const string Separator = @"\s*(?::|,|-|\bqui dit\b|\bdisant\b|\bavec\b|\bcontenant\b|\bque\b)\s*";

    [GeneratedRegex(Lead + @"(?:cree|creer|creez|fais|faire|ajoute|ajouter|ouvre|ecris|ecrire)(?:-moi|\s+moi)?\s+une\s+(?:nouvelle\s+)?note(?:\s+(?:intitulee|appelee|nommee|titree)\s+(?<title>.+?))?(?:" + Separator + @"(?<content>.+))?$")]
    private static partial Regex CreatePattern();

    [GeneratedRegex(Lead + @"nouvelle note(?:\s+(?:intitulee|appelee|nommee)\s+(?<title>.+?))?(?:" + Separator + @"(?<content>.+))?$")]
    private static partial Regex NewNotePattern();

    [GeneratedRegex(Lead + @"(?:prends|prend|prenez|prendre)\s+(?:en\s+)?note\s*(?::|,|\bque\b|\bde\b|\bqu')?\s*(?<content>.+)$")]
    private static partial Regex TakeNotePattern();

    [GeneratedRegex(@"^note\s*(?::|,|\bque\b|\bqu')\s*(?<content>.+)$")]
    private static partial Regex NoteThatPattern();

    [GeneratedRegex(Lead + @"(?:ajoute|ajouter|rajoute|rajouter|ecris|ecrire|mets|mettre)\s+(?:a|dans)\s+(?:ma\s+|la\s+)?note\s+(?<title>.+?)\s*(?::|,|-|\bque\b|\bqu')\s*(?<content>.+)$")]
    private static partial Regex AppendToPattern();

    [GeneratedRegex(Lead + @"(?:complete|completer|continue|continuer)\s+(?:ma\s+|la\s+)?note\s+(?<title>.+?)\s*(?::|,|\bavec\b|\bpar\b|\ben ajoutant\b)\s*(?<content>.+)$")]
    private static partial Regex CompletePattern();

    [GeneratedRegex(Lead + @"(?:ouvre|ouvrir|affiche|afficher|montre|montrer)(?:-moi|\s+moi)?\s+(?:ma\s+|la\s+)?note\s+(?<title>.+)$")]
    private static partial Regex OpenPattern();

    [GeneratedRegex(Lead + @"(?:garde|garder|enregistre|enregistrer|sauvegarde|sauvegarder|mets|mettre|transforme|transformer|note|noter)\s+(?:ta|cette|la|ce|ton)\s+(?:derniere\s+)?(?:reponse|explication|texte)(?:\s+(?:en|dans une|comme|sous forme de)\s+note)?$")]
    private static partial Regex KeepAnswerPattern();

    /// <summary>The command in a transcript, or null when it is not a note command.</summary>
    public static NoteVoiceCommand? Parse(string transcript)
    {
        var original = transcript.Trim().TrimEnd('.', '!', '?', '…').Trim();
        if (original.Length == 0) return null;
        var folded = NoteSearch.Fold(original);

        if (KeepAnswerPattern().IsMatch(folded)) return new NoteVoiceCommand.KeepLastAnswer();
        if (Match(AppendToPattern()) is { } append) return AppendFrom(append);
        if (Match(CompletePattern()) is { } complete) return AppendFrom(complete);
        if (Match(CreatePattern()) is { } create) return CreateFrom(create);
        if (Match(NewNotePattern()) is { } newNote) return CreateFrom(newNote);
        if (Match(TakeNotePattern()) is { } take) return new NoteVoiceCommand.Create("", Sentence(Group(take, "content")));
        if (Match(NoteThatPattern()) is { } noteThat) return new NoteVoiceCommand.Create("", Sentence(Group(noteThat, "content")));
        if (Match(OpenPattern()) is { } open && Group(open, "title") is { Length: > 0 } title) return new NoteVoiceCommand.Open(title);
        return null;

        Match? Match(Regex pattern) => pattern.Match(folded) is { Success: true } match ? match : null;
        string Group(Match match, string name) => match.Groups[name] is { Success: true } group
            ? original.Substring(group.Index, group.Length).Trim().Trim('«', '»', '"', '“', '”').Trim()
            : "";
        NoteVoiceCommand CreateFrom(Match match) => new NoteVoiceCommand.Create(Group(match, "title"), Sentence(Group(match, "content")));
        NoteVoiceCommand? AppendFrom(Match match) => Group(match, "title") is { Length: > 0 } title && Group(match, "content") is { Length: > 0 } content
            ? new NoteVoiceCommand.Append(title, Sentence(content))
            : null;
    }

    /// <summary>Dictated text with a capital first letter.</summary>
    private static string Sentence(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) + text[1..];
}
