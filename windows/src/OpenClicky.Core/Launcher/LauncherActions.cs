// The launcher's action menu (Ctrl + K), shared by every row: applications, files, notes, quicklinks, snippets and
// every later module. A provider only describes its actions (LauncherProviders.cs); this file decides their order,
// their keys, their labels and when to ask first, so every module behaves the same way. No WPF here: the window
// (OpenClicky.Windows/Launcher/LauncherWindow) turns key presses into virtual-key codes and asks Resolve.

using System.Globalization;
using System.Text;

namespace OpenClicky.Core.Launcher;

/// <summary>One line of the Ctrl + K menu.</summary>
/// <param name="Shortcut">The key it really has here: None when another line of the same menu already uses it.</param>
/// <param name="Confirm">Asked before running it; set for every destructive action.</param>
/// <param name="IsDestructive">Deletes or loses something: shown last, in the danger colour, and always confirmed.</param>
public sealed record LauncherMenuEntry(LauncherAction Action, LauncherShortcut Shortcut, string Glyph, LauncherConfirmation? Confirm, bool IsDestructive)
{
    public string Title => Action.Hint;

    /// <summary>« Ctrl + E », or "" when the action has no key.</summary>
    public string ShortcutLabel => LauncherActions.Label(Shortcut);
}

/// <summary>What a key press means in the launcher.</summary>
public enum LauncherKeyCommand
{
    /// <summary>Not one of the launcher's keys: the search field gets it.</summary>
    None,

    /// <summary>Ctrl + K: show or hide the action menu.</summary>
    ToggleMenu,

    /// <summary>One of <see cref="LauncherShortcut"/>'s keys.</summary>
    Shortcut,
}

public static class LauncherActions
{
    /// <summary>The menu's own key, shown in the footer.</summary>
    public const string MenuLabel = "Ctrl + K";

    /// <summary>An Enter pressed sooner than this after a confirmation appeared is ignored (a double press, a held key).</summary>
    public static readonly TimeSpan ConfirmationKeyDelay = TimeSpan.FromMilliseconds(350);

    // Windows virtual-key codes, so Core needs no WPF: KeyInterop.VirtualKeyFromKey gives the same numbers.
    public const int KeyEnter = 0x0D;
    public const int KeyDelete = 0x2E;
    public const int KeyC = 0x43;
    public const int KeyD = 0x44;
    public const int KeyE = 0x45;
    public const int KeyK = 0x4B;
    public const int KeyP = 0x50;
    public const int KeyY = 0x59;

    /// <summary>The menu for a row: Primary, Secondary, the other actions, then the destructive ones last.</summary>
    public static IReadOnlyList<LauncherMenuEntry> Menu(LauncherItem item)
    {
        var entries = new List<LauncherMenuEntry> { Entry(item.Primary, LauncherShortcut.Primary, item.Title) };
        if (item.Secondary is { } secondary) entries.Add(Entry(secondary, LauncherShortcut.Secondary, item.Title));
        var used = new HashSet<LauncherShortcut> { LauncherShortcut.Primary, LauncherShortcut.Secondary };
        var others = item.Actions.Where(action => action is not null).ToList();
        foreach (var action in others.Where(action => !Destructive(action)).Concat(others.Where(Destructive)))
        {
            // A key used twice keeps its first action; the second stays in the menu without a key.
            var shortcut = action.Shortcut;
            if (shortcut != LauncherShortcut.None && !used.Add(shortcut)) shortcut = LauncherShortcut.None;
            entries.Add(Entry(action, shortcut, item.Title));
        }
        return entries;
    }

    /// <summary>The menu's line for a key, or null when this row has nothing on it.</summary>
    public static LauncherMenuEntry? Find(IReadOnlyList<LauncherMenuEntry> menu, LauncherShortcut shortcut) =>
        shortcut == LauncherShortcut.None ? null : menu.FirstOrDefault(entry => entry.Shortcut == shortcut);

    /// <summary>
    /// What a key press means. <paramref name="textSelected"/> is true while text is selected in the field that has
    /// the focus: the delete key is then left to the text, never taken for an item.
    /// </summary>
    public static (LauncherKeyCommand Command, LauncherShortcut Shortcut) Resolve(int virtualKey, bool control, bool shift, bool alt, bool textSelected = false)
    {
        if (alt || !control && virtualKey != KeyEnter) return (LauncherKeyCommand.None, LauncherShortcut.None);
        if (virtualKey == KeyK && !shift) return (LauncherKeyCommand.ToggleMenu, LauncherShortcut.None);
        LauncherShortcut? shortcut = (virtualKey, control, shift) switch
        {
            (KeyEnter, false, false) => LauncherShortcut.Primary,
            (KeyEnter, true, false) => LauncherShortcut.Secondary,
            (KeyE, true, false) => LauncherShortcut.Edit,
            (KeyC, true, true) => LauncherShortcut.CopyMore,
            (KeyD, true, false) => LauncherShortcut.Favorite,
            (KeyP, true, false) => LauncherShortcut.Pin,
            (KeyY, true, false) => LauncherShortcut.Preview,
            (KeyDelete, true, true) when !textSelected => LauncherShortcut.Delete,
            _ => null,
        };
        return shortcut is { } found ? (LauncherKeyCommand.Shortcut, found) : (LauncherKeyCommand.None, LauncherShortcut.None);
    }

    /// <summary>The key as the launcher shows it, in French.</summary>
    public static string Label(LauncherShortcut shortcut) => shortcut switch
    {
        LauncherShortcut.Primary => "↵",
        LauncherShortcut.Secondary => "Ctrl + ↵",
        LauncherShortcut.Edit => "Ctrl + E",
        LauncherShortcut.CopyMore => "Ctrl + Maj + C",
        LauncherShortcut.Favorite => "Ctrl + D",
        LauncherShortcut.Pin => "Ctrl + P",
        LauncherShortcut.Delete => "Ctrl + Maj + Suppr",
        LauncherShortcut.Preview => "Ctrl + Y",
        _ => "",
    };

    /// <summary>The menu's lines matching what was typed in its search field (accents and case ignored), in menu order.</summary>
    public static IReadOnlyList<LauncherMenuEntry> Filter(IReadOnlyList<LauncherMenuEntry> menu, string text)
    {
        var term = Fold(text);
        if (term.Length == 0) return menu;
        return menu.Where(entry => LauncherSearch.Score(Fold(entry.Title), term) > 0).ToList();
    }

    /// <summary>True when an Enter on a confirmation is a deliberate answer, not a double press or a held key.</summary>
    public static bool AcceptsConfirmationKey(TimeSpan sinceShown, bool isRepeat) => !isRepeat && sinceShown >= ConfirmationKeyDelay;

    /// <summary>The question asked before a destructive action that did not bring its own.</summary>
    public static LauncherConfirmation DefaultConfirmation(string itemTitle) =>
        new($"Supprimer « {Shorten(itemTitle)} » ?", "Cette action est définitive.");

    /// <summary>The glyph used when an action brings none (Segoe Fluent Icons).</summary>
    public static string DefaultGlyph(LauncherShortcut shortcut, bool destructive) => destructive ? "" : shortcut switch
    {
        LauncherShortcut.Primary => "",
        LauncherShortcut.Secondary or LauncherShortcut.CopyMore => "",
        LauncherShortcut.Edit => "",
        LauncherShortcut.Favorite => "",
        LauncherShortcut.Pin => "",
        LauncherShortcut.Preview => "",
        _ => "",
    };

    private static bool Destructive(LauncherAction action) => action.IsDestructive || action.Shortcut == LauncherShortcut.Delete;

    private static LauncherMenuEntry Entry(LauncherAction action, LauncherShortcut shortcut, string itemTitle)
    {
        var destructive = Destructive(action);
        var confirm = destructive ? action.Confirm ?? DefaultConfirmation(itemTitle) : action.Confirm;
        return new LauncherMenuEntry(action, shortcut, action.Glyph ?? DefaultGlyph(shortcut, destructive), confirm, destructive);
    }

    private static string Shorten(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= 60 ? line : line[..57].TrimEnd() + "…";
    }

    internal static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var letter in text.Trim().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark) builder.Append(letter);
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
