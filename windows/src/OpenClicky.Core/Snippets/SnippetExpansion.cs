//
//  SnippetExpansion.cs
//  PleyCompanion (Extraits de texte)
//
//  Optional expansion of abbreviations as you type (";sig" becomes the signature), off by default.
//  This file is the pure part: the matcher that follows what was typed, and the guard that decides
//  whether an expansion may happen in the field that has the focus. The platform part
//  (OpenClicky.Windows/Snippets/SnippetExpansionService.cs) feeds the matcher from the keyboard monitor,
//  erases the abbreviation with Backspace and pastes the text through dictation's paste.
//
//  What never expands:
//  - keystrokes PleyCompanion sends itself (dictation's live typing and paste carry a marker the
//    keyboard monitor drops), so a dictated take or a spoken shortcut never triggers an abbreviation;
//  - keystrokes other programs inject;
//  - anything typed with Ctrl, Alt or Win held (shortcuts), AltGr excepted (it types @, # and € on French keyboards);
//  - a password field, PleyCompanion's own windows, password managers, a field that is not a text box,
//    or a field whose text before the caret does not end with the abbreviation when UI Automation can read it.
//

using System.Globalization;
using System.Text;
using OpenClicky.Core.Platform;

namespace OpenClicky.Core.Snippets;

/// <summary>Preference keys of the snippets module (in preferences.json).</summary>
public static class SnippetPreferences
{
    /// <summary>Automatic expansion of abbreviations. False (off) unless the person turns it on.</summary>
    public const string ExpansionEnabledKey = "snippets.expansion.enabled";

    public const bool ExpansionEnabledDefault = false;
}

/// <summary>An abbreviation was just typed: erase <see cref="CharactersToErase"/> characters, then put the snippet's text in.</summary>
public sealed record SnippetExpansionCandidate(Snippet Snippet, string Abbreviation, int CharactersToErase);

/// <summary>
/// Follows the characters typed in the field that has the focus and says when one of the abbreviations has just been
/// completed after a word boundary (start of what was followed, a space, a line break or a punctuation mark).
/// Not thread-safe: feed it from one thread (the keyboard monitor's).
/// </summary>
public sealed class AbbreviationMatcher
{
    private readonly StringBuilder typed = new();
    /// <summary>Longest first, so ";sig" wins over "sig" when both end what was typed.</summary>
    private IReadOnlyList<(string Abbreviation, Snippet Snippet)> abbreviations = [];
    private int longest;
    /// <summary>Whether the start of <see cref="typed"/> is known to be a word boundary (nothing was cut or erased past it).</summary>
    private bool startIsBoundary = true;

    /// <summary>The snippets that have an abbreviation (the rest are ignored). Call again when the store changes.</summary>
    public void SetSnippets(IEnumerable<Snippet> snippets)
    {
        abbreviations = snippets
            .Where(snippet => snippet.Abbreviation is { Length: >= SnippetRules.MinAbbreviationLength })
            .GroupBy(snippet => snippet.Abbreviation!, StringComparer.Ordinal)
            .Select(group => (Abbreviation: group.Key, Snippet: group.First()))
            .OrderByDescending(entry => entry.Abbreviation.Length)
            .ToArray();
        longest = abbreviations.Count == 0 ? 0 : abbreviations[0].Abbreviation.Length;
        Break();
    }

    public bool HasAbbreviations => abbreviations.Count > 0;

    /// <summary>What is being followed (tests and logs only).</summary>
    internal string Typed => typed.ToString();

    /// <summary>
    /// Characters a key produced. Returns the expansion to make when they complete an abbreviation, else null.
    /// A line break or a tab counts as a boundary.
    /// </summary>
    public SnippetExpansionCandidate? OnCharacters(string characters)
    {
        if (abbreviations.Count == 0 || string.IsNullOrEmpty(characters)) return null;
        typed.Append(characters);
        // Keep one character more than the longest abbreviation: the one before it, to check the boundary.
        if (typed.Length > longest + 1)
        {
            typed.Remove(0, typed.Length - (longest + 1));
            startIsBoundary = false;
        }
        var text = typed.ToString();
        foreach (var (abbreviation, snippet) in abbreviations)
        {
            if (!text.EndsWith(abbreviation, StringComparison.Ordinal)) continue;
            var before = text.Length - abbreviation.Length;
            var atBoundary = before == 0 ? startIsBoundary : IsBoundary(text[before - 1]);
            if (!atBoundary) continue;
            Break();
            return new SnippetExpansionCandidate(snippet, abbreviation, new StringInfo(abbreviation).LengthInTextElements);
        }
        return null;
    }

    /// <summary>Backspace erases the last character followed; past the start, what precedes is unknown.</summary>
    public void OnBackspace()
    {
        if (typed.Length == 0)
        {
            startIsBoundary = false;
            return;
        }
        var elements = StringInfo.ParseCombiningCharacters(typed.ToString());
        typed.Length = elements[^1];
    }

    /// <summary>The caret moved or the context changed (arrows, Home, a click into another window, a shortcut…): start over.</summary>
    public void Break()
    {
        typed.Clear();
        startIsBoundary = true;
    }

    /// <summary>The caret may be anywhere after this: start over, without counting the start as a boundary.</summary>
    public void Lose()
    {
        typed.Clear();
        startIsBoundary = false;
    }

    public static bool IsBoundary(char character) =>
        char.IsWhiteSpace(character) || char.IsPunctuation(character) || char.IsSymbol(character);
}

/// <summary>Why an expansion was not made in the focused field (None: it may be).</summary>
public enum SnippetExpansionRefusal
{
    None,
    Disabled,
    OwnApp,
    ExcludedApp,
    PasswordField,
    NotATextBox,
    TextBeforeCaretDiffers,
    AppChanged,
}

public static class SnippetExpansionGuard
{
    /// <summary>Password managers: their fields are never expanded into, whatever UI Automation says.</summary>
    public static readonly IReadOnlySet<string> ExcludedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "keepass.exe", "keepassxc.exe", "1password.exe", "bitwarden.exe", "dashlane.exe", "enpass.exe", "nordpass.exe", "proton pass.exe",
    };

    /// <summary>
    /// Whether the abbreviation just typed may be replaced in <paramref name="focus"/>. Stricter than a paste from the
    /// launcher, because nobody asked for this one at that moment: the field must say it is a text box (an app that says
    /// nothing is not enough), and when its text can be read, the text just before the caret must be the abbreviation
    /// (a click elsewhere in the same field between two keys would otherwise erase the wrong characters).
    /// </summary>
    public static SnippetExpansionRefusal Decide(bool enabled, FocusedFieldSnapshot focus, string abbreviation, int ownProcessId,
                                                 string? processNameWhenTyped = null)
    {
        if (!enabled) return SnippetExpansionRefusal.Disabled;
        if (focus.ProcessId == ownProcessId) return SnippetExpansionRefusal.OwnApp;
        if (focus.AppProcessName is { } process && ExcludedProcesses.Contains(process)) return SnippetExpansionRefusal.ExcludedApp;
        if (processNameWhenTyped is not null && focus.AppProcessName is { } now &&
            !string.Equals(processNameWhenTyped, now, StringComparison.OrdinalIgnoreCase)) return SnippetExpansionRefusal.AppChanged;
        if (focus.IsSecure) return SnippetExpansionRefusal.PasswordField;
        if (!focus.IsEditable) return SnippetExpansionRefusal.NotATextBox;
        if (focus.Value is { } value && focus.SelectionStart is { } caret && caret >= 0 && caret <= value.Length)
        {
            if (focus.SelectionLength is > 0) return SnippetExpansionRefusal.TextBeforeCaretDiffers;
            if (!value.AsSpan(0, caret).EndsWith(abbreviation, StringComparison.Ordinal)) return SnippetExpansionRefusal.TextBeforeCaretDiffers;
        }
        return SnippetExpansionRefusal.None;
    }
}
