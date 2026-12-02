// Dictée intelligente : les raccourcis clavier globaux, lus depuis smart-dictation.json
// (« hotkeys » : { "menu": "Ctrl+Alt+Maj+D", ... }, chaîne vide pour désactiver).
//
// Les raccourcis par défaut utilisent Ctrl + Alt + Maj : Ctrl + Alt seul est AltGr sur les claviers
// français (Ctrl + Alt + E écrit €), et Ctrl + Alt + M est déjà le marqueur d'écran. Un raccourci
// pris par une autre application n'est simplement pas enregistré : la fenêtre le signale.

namespace OpenClicky.Core.Dictation.Smart;

/// <summary>Une combinaison de touches, avec le code de touche virtuelle Windows (VK) de la touche principale.</summary>
public readonly record struct HotkeyGesture(bool Control, bool Alt, bool Shift, bool Windows, uint VirtualKey, string KeyName)
{
    /// <summary>« Ctrl + Alt + Maj + R ».</summary>
    public string Display
    {
        get
        {
            var parts = new List<string>();
            if (Control) parts.Add("Ctrl");
            if (Alt) parts.Add("Alt");
            if (Shift) parts.Add("Maj");
            if (Windows) parts.Add("Win");
            parts.Add(KeyName);
            return string.Join(" + ", parts);
        }
    }

    /// <summary>La forme stockée dans le fichier : « Ctrl+Alt+Maj+R ».</summary>
    public string Stored => Display.Replace(" + ", "+", StringComparison.Ordinal);

    /// <summary>
    /// Lit « Ctrl+Alt+Maj+R », « ctrl + shift + alt + espace », « Win+Alt+F2 »… Il faut au moins Ctrl,
    /// Alt ou Win (une lettre seule ou Maj + lettre taperait du texte) et une seule touche principale :
    /// lettre, chiffre, Espace ou F1 à F12.
    /// </summary>
    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 60) return false;
        bool control = false, alt = false, shift = false, windows = false;
        uint? key = null;
        string keyName = "";
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.ToLowerInvariant();
            switch (part)
            {
                case "ctrl" or "control" or "ctl": control = true; continue;
                case "alt": alt = true; continue;
                case "maj" or "shift": shift = true; continue;
                case "win" or "windows" or "meta": windows = true; continue;
            }
            if (key is not null) return false;
            if (part is "espace" or "space")
            {
                key = 0x20;
                keyName = "Espace";
            }
            else if (part.Length == 1 && part[0] is >= 'a' and <= 'z')
            {
                key = (uint)char.ToUpperInvariant(part[0]);
                keyName = part.ToUpperInvariant();
            }
            else if (part.Length == 1 && part[0] is >= '0' and <= '9')
            {
                key = part[0];
                keyName = part;
            }
            else if (part.Length is 2 or 3 && part[0] == 'f' && int.TryParse(part[1..], out var number) && number is >= 1 and <= 12)
            {
                key = (uint)(0x70 + number - 1);
                keyName = $"F{number}";
            }
            else
            {
                return false;
            }
        }
        if (key is null || !(control || alt || windows)) return false;
        gesture = new HotkeyGesture(control, alt, shift, windows, key.Value, keyName);
        return true;
    }
}

/// <summary>Les actions qu'un raccourci peut déclencher, et leurs raccourcis par défaut.</summary>
public static class SmartHotkeys
{
    public const string Menu = "menu";
    public const string NextMode = "next-mode";
    public const string PasteLast = "paste-last";
    public const string CopyLast = "copy-last";

    public static string Transform(SelectionTransformKind kind) => $"transform.{kind.Id()}";

    /// <summary>Toutes les actions, dans l'ordre de la fenêtre.</summary>
    public static IReadOnlyList<string> Actions { get; } =
        [Menu, NextMode, .. DictationModes.Transforms.Select(Transform), PasteLast, CopyLast];

    public static IReadOnlyDictionary<string, string> Defaults { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Menu] = "Ctrl+Alt+Maj+D",
        [NextMode] = "Ctrl+Alt+Maj+Espace",
        [Transform(SelectionTransformKind.Rephrase)] = "Ctrl+Alt+Maj+R",
        [Transform(SelectionTransformKind.Correct)] = "Ctrl+Alt+Maj+C",
        [Transform(SelectionTransformKind.Translate)] = "Ctrl+Alt+Maj+T",
        [Transform(SelectionTransformKind.Structure)] = "Ctrl+Alt+Maj+N",
        [PasteLast] = "Ctrl+Alt+Maj+V",
        [CopyLast] = "",
    };

    public static string Label(string action) => action switch
    {
        Menu => "Ouvrir le menu Dictée intelligente",
        NextMode => "Passer au mode de dictée suivant",
        PasteLast => "Coller la dernière dictée",
        CopyLast => "Copier la dernière dictée",
        "transform.rephrase" => "Reformuler la sélection",
        "transform.correct" => "Corriger la sélection",
        "transform.translate" => "Traduire la sélection",
        "transform.structure" => "Structurer la sélection en notes",
        _ => action,
    };

    /// <summary>
    /// Le raccourci de chaque action : celui du fichier, sinon celui par défaut ; null quand il est
    /// désactivé (chaîne vide) ou illisible. Deux actions ne partagent jamais un raccourci : la première gagne.
    /// </summary>
    public static IReadOnlyDictionary<string, HotkeyGesture?> Resolve(IReadOnlyDictionary<string, string>? overrides)
    {
        var result = new Dictionary<string, HotkeyGesture?>(StringComparer.Ordinal);
        var taken = new HashSet<(bool, bool, bool, bool, uint)>();
        foreach (var action in Actions)
        {
            var text = overrides is not null && overrides.TryGetValue(action, out var custom) ? custom : Defaults[action];
            if (HotkeyGesture.TryParse(text, out var gesture) && taken.Add((gesture.Control, gesture.Alt, gesture.Shift, gesture.Windows, gesture.VirtualKey)))
            {
                result[action] = gesture;
            }
            else
            {
                result[action] = null;
            }
        }
        return result;
    }
}
