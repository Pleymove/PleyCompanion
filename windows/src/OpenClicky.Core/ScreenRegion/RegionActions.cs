// Screen region selection (0.14): the actions offered once a part of the screen is selected, their keys, their labels,
// whether they stay on this PC or ask the AI provider, and which ones the screen privacy and the PC allow. No WPF here:
// the selection window (OpenClicky.Windows/ScreenRegion) turns key presses into virtual-key codes and asks Resolve,
// exactly as the launcher's Ctrl + K menu does (Launcher/LauncherActions.cs), so both menus behave the same way.

using System.Globalization;
using System.Text;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.Platform;
using OpenClicky.Core.ScreenUnderstanding;

namespace OpenClicky.Core.ScreenRegion;

/// <summary>What can be done with a selected part of the screen.</summary>
public enum RegionActionKind
{
    Explain,
    ExtractText,
    CopyText,
    Translate,
    Summarize,
    ToNote,
    ExplainChart,
    Annotate,
    SaveCapture,
}

/// <summary>Where the work happens: on this PC only, or with the AI provider chosen in the settings.</summary>
public enum RegionActionLocality
{
    /// <summary>OCR, clipboard, notes and files: nothing leaves the PC.</summary>
    Local,

    /// <summary>The selected part of the screen goes to the AI provider with the question.</summary>
    RemoteAi,
}

/// <summary>One action of the region menu.</summary>
/// <param name="Id">Stable, used by the launcher rows and their shortcuts (« screen-region:translate »).</param>
/// <param name="ControlKey">The virtual-key code that runs it with Ctrl in the menu (Ctrl + T translates).</param>
/// <param name="UsesOcr">Reads the text of the zone with the local OCR first.</param>
public sealed record RegionActionInfo(
    RegionActionKind Kind,
    string Id,
    string Title,
    string Subtitle,
    string Glyph,
    int ControlKey,
    RegionActionLocality Locality,
    bool UsesOcr,
    IReadOnlyList<string> Keywords)
{
    /// <summary>« Ctrl + T ».</summary>
    public string ShortcutLabel => $"Ctrl + {(char)ControlKey}";

    /// <summary>The badge beside the title: where the zone goes.</summary>
    public string LocalityLabel => RegionActions.LocalityLabel(Locality);
}

/// <summary>One line of the menu, with whether it can run now and why not.</summary>
public sealed record RegionMenuEntry(RegionActionInfo Action, bool IsEnabled, string? DisabledReason)
{
    public string Title => Action.Title;
}

/// <summary>What the screen privacy lets a selection do.</summary>
public enum RegionAccess
{
    /// <summary>Every action.</summary>
    Full,

    /// <summary>« Ne pas regarder l'écran » is on: only what stays on this PC (OCR, copy, note, capture).</summary>
    LocalOnly,

    /// <summary>An excluded app (a password manager) or a private window is in front: no selection at all.</summary>
    Refused,
}

/// <summary>
/// The screen privacy for a selection, in two halves that never mix: <paramref name="Paused"/> (« Ne pas regarder l'écran »)
/// only stops what would leave the PC, while <paramref name="Protection"/>, decided as if the screen were not paused, keeps
/// refusing an excluded app or a private window in front and keeps the masks of the others even during a pause.
/// </summary>
public sealed record RegionPrivacy(bool Paused, ScreenDecision Protection)
{
    public RegionAccess Access => Protection is ScreenDecision.Withhold ? RegionAccess.Refused
        : Paused ? RegionAccess.LocalOnly : RegionAccess.Full;

    /// <summary>The areas painted over in the capture (excluded apps, private windows, password fields).</summary>
    public IReadOnlyList<PixelRect> Masks => Protection is ScreenDecision.Send send ? send.Masks : [];
}

public static class RegionActions
{
    public const string IdPrefix = "screen-region:";

    // Windows virtual-key codes (KeyInterop.VirtualKeyFromKey gives the same numbers).
    public const int KeyEnter = 0x0D;
    public const int KeyEscape = 0x1B;
    public const int KeyUp = 0x26;
    public const int KeyDown = 0x28;
    public const int KeyA = 0x41;
    public const int KeyC = 0x43;
    public const int KeyE = 0x45;
    public const int KeyG = 0x47;
    public const int KeyM = 0x4D;
    public const int KeyN = 0x4E;
    public const int KeyR = 0x52;
    public const int KeyS = 0x53;
    public const int KeyT = 0x54;
    public const int KeyX = 0x58;

    /// <summary>Every action, in menu order: understanding first, then the text, then keeping things.</summary>
    public static IReadOnlyList<RegionActionInfo> All { get; } =
    [
        new(RegionActionKind.Explain, IdPrefix + "explain", "Expliquer cette zone", "L'assistant explique ce qu'il voit dans la zone.",
            "", KeyE, RegionActionLocality.RemoteAi, false, ["expliquer", "comprendre", "c'est quoi", "explique", "question"]),
        new(RegionActionKind.ExtractText, IdPrefix + "extract-text", "Extraire le texte", "Lit le texte de la zone avec l'OCR de Windows et l'affiche.",
            "", KeyX, RegionActionLocality.Local, true, ["ocr", "lire", "texte", "reconnaissance", "extraire"]),
        new(RegionActionKind.CopyText, IdPrefix + "copy-text", "Copier le texte", "Lit le texte de la zone et le met dans le presse-papiers.",
            "", KeyC, RegionActionLocality.Local, true, ["copier", "ocr", "presse-papiers", "texte"]),
        new(RegionActionKind.Translate, IdPrefix + "translate", "Traduire", "Traduit le texte de la zone en français, ou en anglais s'il est déjà en français.",
            "", KeyT, RegionActionLocality.RemoteAi, false, ["traduire", "traduction", "anglais", "français", "langue"]),
        new(RegionActionKind.Summarize, IdPrefix + "summarize", "Résumer", "Résume le contenu de la zone en quelques points.",
            "", KeyR, RegionActionLocality.RemoteAi, false, ["résumer", "résumé", "synthèse", "points clés"]),
        new(RegionActionKind.ToNote, IdPrefix + "to-note", "Transformer en note", "Crée une note Pley Notes avec le texte de la zone.",
            "", KeyN, RegionActionLocality.Local, true, ["note", "pley notes", "garder", "noter"]),
        new(RegionActionKind.ExplainChart, IdPrefix + "explain-chart", "Expliquer un graphique ou un tableau", "Lit les axes, les valeurs et les tendances de la zone.",
            "", KeyG, RegionActionLocality.RemoteAi, false, ["graphique", "tableau", "courbe", "diagramme", "chiffres", "données"]),
        new(RegionActionKind.Annotate, IdPrefix + "annotate", "Annoter", "L'assistant entoure et nomme les éléments importants de la zone.",
            "", KeyM, RegionActionLocality.RemoteAi, false, ["annoter", "annotation", "entourer", "marquer", "dessiner"]),
        new(RegionActionKind.SaveCapture, IdPrefix + "save-capture", "Enregistrer une capture", "Enregistre la zone en image PNG dans Images › PleyCompanion.",
            "", KeyS, RegionActionLocality.Local, false, ["capture", "image", "png", "enregistrer", "screenshot"]),
    ];

    public static RegionActionInfo Info(RegionActionKind kind) => All.First(action => action.Kind == kind);

    public static RegionActionInfo? FromId(string id) => All.FirstOrDefault(action => action.Id == id);

    public static string LocalityLabel(RegionActionLocality locality) =>
        locality == RegionActionLocality.Local ? "Sur ce PC" : "IA distante";

    /// <summary>The access a privacy decision leaves to a selection (ScreenPrivacyPolicy decides before anything is captured).</summary>
    public static RegionAccess Access(ScreenDecision decision) => decision switch
    {
        ScreenDecision.Withhold { Reason: ScreenWithheldReason.Paused } => RegionAccess.LocalOnly,
        ScreenDecision.Withhold => RegionAccess.Refused,
        _ => RegionAccess.Full,
    };

    /// <summary>Said instead of opening the selection when <see cref="Access"/> is <see cref="RegionAccess.Refused"/>.</summary>
    public const string RefusedSentence = "Je ne regarde pas cette application : la sélection de zone n'est pas disponible ici.";

    public const string PausedReason = "L'écran est en pause : seules les actions sur ce PC restent disponibles.";
    public const string NoAiReason = "Aucun fournisseur IA n'est configuré.";
    public const string NoOcrReason = "Aucune langue de reconnaissance de texte (OCR) n'est installée sur ce PC.";

    /// <summary>The menu for a selection: every action, with the ones that cannot run now greyed out and why.</summary>
    /// <param name="aiAvailable">Something can answer (a key, a plan or an account).</param>
    /// <param name="ocrAvailable">Windows has an OCR language installed.</param>
    public static IReadOnlyList<RegionMenuEntry> Menu(RegionAccess access, bool aiAvailable, bool ocrAvailable) =>
        All.Select(action => new RegionMenuEntry(action, Reason(action, access, aiAvailable, ocrAvailable) is null,
            Reason(action, access, aiAvailable, ocrAvailable))).ToList();

    /// <summary>Why this action cannot run now, or null when it can.</summary>
    public static string? Reason(RegionActionInfo action, RegionAccess access, bool aiAvailable, bool ocrAvailable)
    {
        if (access == RegionAccess.Refused) return RefusedSentence;
        if (action.Locality == RegionActionLocality.RemoteAi)
        {
            if (access == RegionAccess.LocalOnly) return PausedReason;
            if (!aiAvailable) return NoAiReason;
        }
        if (action.UsesOcr && !ocrAvailable) return NoOcrReason;
        return null;
    }

    /// <summary>The menu's lines matching what was typed in its search field (accents and case ignored), in menu order.</summary>
    public static IReadOnlyList<RegionMenuEntry> Filter(IReadOnlyList<RegionMenuEntry> menu, string text)
    {
        var term = Fold(text);
        if (term.Length == 0) return menu;
        return menu.Where(entry => Matches(entry.Action, term)).ToList();
    }

    private static bool Matches(RegionActionInfo action, string term) =>
        LauncherSearch.Score(Fold(action.Title), term) > 0 || action.Keywords.Any(keyword => LauncherSearch.Score(Fold(keyword), term) > 0);

    /// <summary>What a key press means in the menu: the action whose Ctrl key it is, or null (the search field gets it).</summary>
    /// <param name="textSelected">Text is selected in the search field: Ctrl + C is then left to copy it.</param>
    public static RegionActionKind? Resolve(int virtualKey, bool control, bool shift, bool alt, bool textSelected = false)
    {
        if (!control || shift || alt) return null;
        if (virtualKey == KeyC && textSelected) return null;
        return All.FirstOrDefault(action => action.ControlKey == virtualKey)?.Kind;
    }

    /// <summary>The next enabled line from <paramref name="index"/> going <paramref name="step"/> (+1 down, -1 up), wrapping round;
    /// -1 when none is enabled.</summary>
    public static int Move(IReadOnlyList<RegionMenuEntry> menu, int index, int step)
    {
        if (menu.Count == 0 || !menu.Any(entry => entry.IsEnabled)) return -1;
        var at = index;
        for (var tries = 0; tries < menu.Count; tries++)
        {
            at = ((at + step) % menu.Count + menu.Count) % menu.Count;
            if (menu[at].IsEnabled) return at;
        }
        return -1;
    }

    /// <summary>The first enabled line, or -1.</summary>
    public static int FirstEnabled(IReadOnlyList<RegionMenuEntry> menu)
    {
        for (var i = 0; i < menu.Count; i++) if (menu[i].IsEnabled) return i;
        return -1;
    }

    internal static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var letter in text.Trim().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark) builder.Append(letter);
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
