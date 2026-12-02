// Pley Memory (0.14, 2 December 2026): what the person asked the assistant to remember (a preference, a fact about
// them, the context of their work). One short sentence per memory, kept on this PC only, in
// %LOCALAPPDATA%\PleyCompanion\memory.json. Nothing here sends anything anywhere; PleyMemoryService decides what goes
// into a question, and only when the person switched the memory and its use in answers on.

using System.Text.Json.Serialization;
using OpenClicky.Core.Notes;

namespace OpenClicky.Core.PleyMemory;

/// <summary>What kind of memory it is: only used to sort them and to say it in the prompt.</summary>
public enum MemoryKind
{
    /// <summary>« À propos de moi » : a fact about the person (the default).</summary>
    Fact,
    /// <summary>« Préférence » : how they like things done.</summary>
    Preference,
    /// <summary>« Contexte » : a project, a team, a tool they work with.</summary>
    Context,
}

/// <summary>Where a memory came from.</summary>
public static class MemorySources
{
    public const string Voice = "voix";
    public const string Manual = "manuel";
    public const string Obsidian = "obsidian";
    public const string Backup = "sauvegarde";
    public const string Launcher = "lanceur";

    public static string Normalized(string? source) => source switch
    {
        Voice or Manual or Obsidian or Backup or Launcher => source,
        _ => Manual,
    };
}

public sealed record MemoryFact(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("kind")] MemoryKind Kind,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("updatedAt")] DateTimeOffset UpdatedAt,
    [property: JsonPropertyName("source")] string Source)
{
    /// <summary>A shortened text for a list or a caption.</summary>
    [JsonIgnore]
    public string Title => MemoryText.Shorten(Text, 80);
}

public static class MemoryKinds
{
    public static IReadOnlyList<(string Id, string Title)> Choices { get; } =
    [
        ("fact", "À propos de moi"),
        ("preference", "Préférence"),
        ("context", "Contexte"),
    ];

    public static string Id(MemoryKind kind) => kind switch
    {
        MemoryKind.Preference => "preference",
        MemoryKind.Context => "context",
        _ => "fact",
    };

    public static MemoryKind FromId(string? id) => id switch
    {
        "preference" => MemoryKind.Preference,
        "context" => MemoryKind.Context,
        _ => MemoryKind.Fact,
    };

    /// <summary>« Préférence », « À propos de moi », « Contexte ».</summary>
    public static string Title(MemoryKind kind) => Choices.First(choice => choice.Id == Id(kind)).Title;

    /// <summary>
    /// The kind a sentence most likely is, from its words: « je préfère », « j’aime », « toujours », « jamais »… are a
    /// preference; « je travaille sur », « mon projet », « mon équipe »… are context; anything else is a fact.
    /// </summary>
    public static MemoryKind Guess(string text)
    {
        var folded = " " + NoteSearch.Fold(text).Replace('\'', ' ') + " ";
        string[] preference = [" prefere ", " preferes ", " j aime ", " je n aime pas ", " aime pas ", " deteste ", " toujours ", " jamais ",
            " plutot ", " evite ", " tutoie ", " vouvoie ", " appelle-moi ", " appelle moi ", " reponses courtes ", " reponds "];
        string[] context = [" travaille ", " projet ", " equipe ", " entreprise ", " societe ", " client ", " clients ", " boulot ",
            " poste ", " metier ", " utilise ", " outil ", " logiciel ", " depot ", " application "];
        if (preference.Any(folded.Contains)) return MemoryKind.Preference;
        if (context.Any(folded.Contains)) return MemoryKind.Context;
        return MemoryKind.Fact;
    }
}

public static partial class MemoryText
{
    /// <summary>The longest memory kept: a sentence or two. Longer belongs in a Pley note.</summary>
    public const int MaximumLength = 500;

    /// <summary>One line, trimmed, without control characters, at most <see cref="MaximumLength"/> characters.</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var builder = new System.Text.StringBuilder(text.Length);
        var lastWasSpace = false;
        foreach (var character in text)
        {
            var isSpace = char.IsWhiteSpace(character) || char.IsControl(character);
            if (isSpace)
            {
                if (!lastWasSpace && builder.Length > 0) builder.Append(' ');
                lastWasSpace = true;
                continue;
            }
            builder.Append(character);
            lastWasSpace = false;
        }
        var clean = builder.ToString().Trim();
        if (clean.Length > MaximumLength) clean = clean[..MaximumLength].TrimEnd();
        return clean;
    }

    /// <summary>
    /// Whether a sentence holds a secret that must never be remembered (nor sent with a question): something shaped like
    /// a key or a token (SecretFilter), a password, a PIN or a card's security code, or a card number.
    /// </summary>
    public static bool LooksLikeSecret(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (DataLibrary.SecretFilter.LooksLikeSecret(text)) return true;
        var folded = NoteSearch.Fold(text);
        return SecretWords().IsMatch(folded) || CardNumber().IsMatch(text);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\b(?:mot de passe|mots de passe|mdp|password|passwd|code pin|code secret|code de carte|cryptogramme|cvv|cvc|identifiants? de connexion)\b")]
    private static partial System.Text.RegularExpressions.Regex SecretWords();

    // 13 to 19 digits, possibly grouped by spaces or dashes: a payment card.
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<!\d)(?:\d[ -]?){12,18}\d(?!\d)")]
    private static partial System.Text.RegularExpressions.Regex CardNumber();

    public static string Shorten(string text, int length) => text.Length <= length ? text : text[..Math.Max(1, length - 1)].TrimEnd() + "…";

    /// <summary>The same memory for the person: case, accents, spaces and final punctuation ignored.</summary>
    public static string Comparable(string text) =>
        NoteSearch.Fold(Clean(text)).TrimEnd('.', '!', '?', '…', ' ').Trim();
}
