// Insertion progressive pendant la dictée (0.14, mission B). The words of a take go into the app in front while the person
// speaks, not at release. Live typing (LiveTyping.cs) did this already for engines whose partials it could trust; this file
// holds what makes it safe with Voxtral Realtime in French, in Word, Outlook and the other rich editors:
//
// - only the words the streaming engine itself declared final (its committed text) are inserted, whole words only: the
//   split between committed and tentative text can fall inside a word (« L'acc » + « ident »);
// - a rich editor (a Word or Outlook document, an Electron box) is accepted only on the evidence read at press that it
//   takes keystrokes, and only that very element;
// - before each segment the text just before the caret must still end with what was inserted: a click elsewhere or a
//   manual edit stops the insertion, so nothing is ever written over or between the person's own changes.
//
// What could not be inserted stays in the orb's bubble and in history (never on the clipboard, which stays the person's).

using System.Globalization;
using System.Text;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Dictation;

/// <summary>The whole words of a streaming engine's committed text.</summary>
public static class EngineCommittedWords
{
    /// <summary>Characters after which a word is complete even with no space yet.</summary>
    private const string WordEndingPunctuation = ".,;:!?…»)]}\"";

    /// <summary>
    /// The committed words that are certainly whole: every word of <paramref name="committed"/>, except its last one when
    /// the next token could still continue it (no space or punctuation after it yet). <paramref name="tentative"/> tells:
    /// a tentative part that starts with a space starts a new word.
    /// </summary>
    public static IReadOnlyList<string> Settled(string committed, string tentative)
    {
        var words = StableWordCommitter.Words(committed);
        if (words.Count == 0) return words;
        var trimmedEnd = committed.TrimEnd();
        var endsWithSpace = trimmedEnd.Length < committed.Length;
        var lastIsComplete = endsWithSpace
            || WordEndingPunctuation.Contains(trimmedEnd[^1])
            || (tentative.Length > 0 && char.IsWhiteSpace(tentative[0]));
        return lastIsComplete ? words : words.Take(words.Count - 1).ToList();
    }
}

/// <summary>Whether the caret still sits right after the inserted text (nobody clicked elsewhere or edited meanwhile).</summary>
public static class CaretContinuity
{
    /// <summary>How much text before the caret is read (UTF-16 units).</summary>
    public const int ReadCharacters = 120;

    /// <summary>How many letters and digits at the end must match.</summary>
    public const int ComparedCharacters = 24;

    /// <summary>
    /// True when <paramref name="textBeforeCaret"/> ends with the end of <paramref name="insertedSoFar"/>, compared on
    /// letters and digits only, without case or accents (Word's autocorrect turns ' into ’, capitalises a sentence, puts a
    /// no-break space before « ? »). Unknown (null: the app does not expose its text) counts as true: the field and
    /// focus checks still apply.
    /// </summary>
    public static bool FollowsInsertedText(string? textBeforeCaret, string insertedSoFar)
    {
        if (textBeforeCaret is null) return true;
        var inserted = Folded(insertedSoFar);
        if (inserted.Length == 0) return true;
        var before = Folded(textBeforeCaret);
        if (before.Length == 0) return false;
        var compared = Math.Min(ComparedCharacters, inserted.Length);
        // A short read (the field holds little more than the take) is compared on what it has.
        if (before.Length < compared) return inserted.EndsWith(before, StringComparison.Ordinal);
        return before.EndsWith(inserted[^compared..], StringComparison.Ordinal);
    }

    /// <summary>
    /// True when the text before the caret is still exactly what was expected there, as far as it can be compared: an
    /// expected text with no letter means no letter may be there either (the field was empty and nothing landed yet).
    /// Unknown (null) counts as true.
    /// </summary>
    public static bool StillMatches(string? textBeforeCaret, string expected)
    {
        if (textBeforeCaret is null) return true;
        return Folded(expected).Length == 0 ? Folded(textBeforeCaret).Length == 0 : FollowsInsertedText(textBeforeCaret, expected);
    }

    /// <summary>Letters and digits only, lower case, accents and ligatures folded (« Œuvre » → « oeuvre »).</summary>
    public static string Folded(string text)
    {
        var decomposed = text.Replace("œ", "oe").Replace("Œ", "oe").Replace("æ", "ae").Replace("Æ", "ae").Normalize(NormalizationForm.FormD);
        var folded = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(character)) folded.Append(char.ToLowerInvariant(character));
        }
        return folded.ToString();
    }
}

/// <summary>Which focused fields take the words as they are spoken.</summary>
public static class ProgressiveInsertionTargets
{
    /// <summary>
    /// A plain text box (Edit, editable ComboBox) always; a rich editor (Document, or the generic element an Electron or
    /// web editor focuses) only when the reader found at press that this very element takes keystrokes
    /// (FocusedFieldSnapshot.TakesKeystrokes, same runtime id). Never a password field.
    /// </summary>
    public static bool Accepts(FocusedTextTarget target, FocusedFieldSnapshot fieldAtPress, out bool onEditableEvidence)
    {
        onEditableEvidence = false;
        if (target.IsSecure || fieldAtPress.IsSecure) return false;
        if (target.AcceptsLiveTyping) return true;
        if (!fieldAtPress.TakesKeystrokes || target.Role is null || !FocusedFieldEditability.EditableWithEvidenceRoles.Contains(target.Role)) return false;
        if (target.RuntimeId is null || target.RuntimeId != fieldAtPress.RuntimeId || fieldAtPress.Role != target.Role) return false;
        onEditableEvidence = true;
        return true;
    }

    /// <summary>The element focused now still takes the words: the same element as at press, of the same kind.</summary>
    public static bool StillAccepts(FocusedTextTarget focusedNow, LiveTypingSession session)
    {
        if (focusedNow.IsSecure || !focusedNow.IsSameElement(session.FocusedTargetAtPress)) return false;
        return session.AcceptedOnEditableEvidence ? focusedNow.Role == session.FocusedTargetAtPress.Role : focusedNow.AcceptsLiveTyping;
    }
}
