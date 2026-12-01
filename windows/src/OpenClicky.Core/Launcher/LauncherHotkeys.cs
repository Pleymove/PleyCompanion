// Personal global shortcuts for launcher items (« Attribuer un raccourci » in Ctrl + K): pressing one anywhere in Windows
// runs the item's main action without opening the launcher. Only the rules live here; the window registers the keys
// with RegisterHotKey and reports what Windows refuses.
//
// Rules, from the most common mistakes first:
// - At least Alt, or Ctrl + Maj, or a function key: a global Ctrl + letter would take Ctrl + C, Ctrl + V… from every app.
// - Never Win (Windows keeps those), never a key Windows or PleyCompanion already uses (Alt + Tab, Alt + Espace…).
// - Never Ctrl + Alt + a digit, E or a punctuation key: on a French keyboard that is AltGr, which types @ # { [ | € …
// - One shortcut per item, and never the same shortcut for two items.

using System.Text.Json.Serialization;

namespace OpenClicky.Core.Launcher;

/// <summary>The modifiers as RegisterHotKey reads them (MOD_ALT, MOD_CONTROL, MOD_SHIFT, MOD_WIN).</summary>
[Flags]
public enum LauncherHotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Windows = 0x8,
}

/// <summary>A global key combination: modifiers and a Windows virtual-key code.</summary>
public sealed record LauncherHotkey(
    [property: JsonPropertyName("modifiers")] LauncherHotkeyModifiers Modifiers,
    [property: JsonPropertyName("key")] int VirtualKey)
{
    /// <summary>« Ctrl + Alt + N », as the launcher shows it.</summary>
    [JsonIgnore]
    public string Label
    {
        get
        {
            var parts = new List<string>();
            if (Modifiers.HasFlag(LauncherHotkeyModifiers.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(LauncherHotkeyModifiers.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(LauncherHotkeyModifiers.Shift)) parts.Add("Maj");
            if (Modifiers.HasFlag(LauncherHotkeyModifiers.Windows)) parts.Add("Win");
            parts.Add(LauncherHotkeys.KeyName(VirtualKey) ?? $"Touche {VirtualKey}");
            return string.Join(" + ", parts);
        }
    }
}

/// <summary>A shortcut that already has an owner (« le lanceur », « le marqueur d’écran », an item's title).</summary>
public sealed record LauncherHotkeyOwner(LauncherHotkey Hotkey, string Owner);

public static class LauncherHotkeys
{
    private const int KeySpace = 0x20, KeyTab = 0x09, KeyEscape = 0x1B, KeyF4 = 0x73, KeyDelete = 0x2E;

    /// <summary>Combinations Windows itself uses (never offered, whatever is registered).</summary>
    public static readonly IReadOnlyList<LauncherHotkeyOwner> Windows =
    [
        new(new(LauncherHotkeyModifiers.Alt, KeyTab), "Windows (changer de fenêtre)"),
        new(new(LauncherHotkeyModifiers.Alt | LauncherHotkeyModifiers.Shift, KeyTab), "Windows (changer de fenêtre)"),
        new(new(LauncherHotkeyModifiers.Alt, KeyF4), "Windows (fermer la fenêtre)"),
        new(new(LauncherHotkeyModifiers.Alt, KeyEscape), "Windows (fenêtre suivante)"),
        new(new(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Shift, KeyEscape), "Windows (Gestionnaire des tâches)"),
        new(new(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt, KeyDelete), "Windows (écran de sécurité)"),
    ];

    /// <summary>PleyCompanion's own global keys: the launcher's three choices and the screen marker.</summary>
    public static readonly IReadOnlyList<LauncherHotkeyOwner> PleyCompanion =
    [
        new(new(LauncherHotkeyModifiers.Alt, KeySpace), "le lanceur (Alt + Espace)"),
        new(new(LauncherHotkeyModifiers.Control, KeySpace), "le lanceur (Ctrl + Espace)"),
        new(new(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Shift, 0x50), "le lanceur (Ctrl + Maj + P)"),
        new(new(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt, 0x4D), "le marqueur d’écran"),
        new(new(LauncherHotkeyModifiers.Control | LauncherHotkeyModifiers.Alt | LauncherHotkeyModifiers.Shift, 0x4D), "le marqueur d’écran"),
    ];

    /// <summary>The key's name in French, or null when it cannot be part of a personal shortcut.</summary>
    public static string? KeyName(int virtualKey) => virtualKey switch
    {
        >= 0x41 and <= 0x5A => ((char)virtualKey).ToString(),
        >= 0x30 and <= 0x39 => ((char)virtualKey).ToString(),
        >= 0x60 and <= 0x69 => $"Pavé {virtualKey - 0x60}",
        >= 0x70 and <= 0x87 => $"F{virtualKey - 0x6F}",
        KeySpace => "Espace",
        0x21 => "Page préc.",
        0x22 => "Page suiv.",
        0x23 => "Fin",
        0x24 => "Origine",
        0x25 => "Gauche",
        0x26 => "Haut",
        0x27 => "Droite",
        0x28 => "Bas",
        0x2D => "Inser",
        KeyDelete => "Suppr",
        _ => null,
    };

    /// <summary>
    /// Why this combination cannot be a personal shortcut, in one French sentence, or null when it can.
    /// Conflicts with other owners are checked by <see cref="Conflict"/>.
    /// </summary>
    public static string? Problem(LauncherHotkey hotkey)
    {
        var modifiers = hotkey.Modifiers;
        if (KeyName(hotkey.VirtualKey) is null) return "Choisissez une lettre, un chiffre, une touche F1 à F24, Espace ou une flèche.";
        if (modifiers.HasFlag(LauncherHotkeyModifiers.Windows)) return "Les raccourcis avec la touche Windows sont réservés à Windows.";
        bool control = modifiers.HasFlag(LauncherHotkeyModifiers.Control), alt = modifiers.HasFlag(LauncherHotkeyModifiers.Alt),
            shift = modifiers.HasFlag(LauncherHotkeyModifiers.Shift);
        bool functionKey = hotkey.VirtualKey is >= 0x70 and <= 0x87;
        if (!functionKey && !alt && !(control && shift))
            return "Ajoutez Alt, ou Ctrl + Maj : un raccourci global sans eux prendrait une touche de toutes les applications (Ctrl + C, Ctrl + V…).";
        if (functionKey && modifiers == LauncherHotkeyModifiers.None)
            return "Ajoutez Ctrl, Alt ou Maj : une touche F seule appartient aux applications (F2 renommer, F5 actualiser…).";
        // AltGr is Ctrl + Alt: on a French keyboard it types € with E and @ # { [ | ` \ ^ ] } with the digits.
        if (control && alt && !shift && (hotkey.VirtualKey is >= 0x30 and <= 0x39 || hotkey.VirtualKey == 0x45))
            return "Ctrl + Alt avec un chiffre ou E correspond à AltGr sur un clavier français (@, #, €…). Ajoutez Maj ou choisissez une autre lettre.";
        return null;
    }

    /// <summary>Who already has this combination (Windows, PleyCompanion or another item), or null.</summary>
    public static string? Conflict(LauncherHotkey hotkey, IEnumerable<LauncherHotkeyOwner> taken)
    {
        foreach (var owner in Windows.Concat(PleyCompanion).Concat(taken))
            if (owner.Hotkey == hotkey) return owner.Owner;
        return null;
    }

    /// <summary>The full answer for the dialog: the rule broken, then the owner, or null when the shortcut is free here.</summary>
    public static string? Check(LauncherHotkey hotkey, IEnumerable<LauncherHotkeyOwner> taken) =>
        Problem(hotkey) ?? (Conflict(hotkey, taken) is { } owner ? $"{hotkey.Label} est déjà utilisé par {owner}." : null);

    /// <summary>The sentence shown when Windows refuses to register a combination nothing here knew about.</summary>
    public static string RefusedByWindows(LauncherHotkey hotkey) =>
        $"{hotkey.Label} est déjà pris par une autre application ou par Windows. Choisissez une autre combinaison.";
}
