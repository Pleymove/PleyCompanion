// Dictée intelligente (0.14) : les modes de dictée et les transformations du texte sélectionné,
// avec leurs libellés et leurs consignes par défaut, en français.
//
// Le mode « Style de l'application » est le comportement d'avant : le style de l'app au premier
// plan (DictationSpace) décide, rien ne change pour qui ne choisit pas de mode. « Brute » ne
// demande rien à un modèle. Les autres modes et toutes les transformations passent par le modèle
// de nettoyage configuré (ITakePolisher), qui est toujours un service distant sous Windows : ils
// ne partent qu'avec « nettoyer mes mots avec l'IA » activé (DictationEngineResolver.WantsModelPolish).

namespace OpenClicky.Core.Dictation.Smart;

/// <summary>Comment une dictée est écrite avant d'être insérée.</summary>
public enum DictationModeKind
{
    /// <summary>Le style de l'application au premier plan décide (comportement d'avant la 0.14, par défaut).</summary>
    AppStyle,
    /// <summary>La transcription telle quelle : espaces resserrés et dictionnaire personnel, aucun modèle.</summary>
    Raw,
    /// <summary>Orthographe, grammaire et ponctuation corrigées, mots et tournures gardés.</summary>
    Corrected,
    /// <summary>Ton professionnel, phrases complètes.</summary>
    Professional,
    /// <summary>Ton naturel et fluide, comme on écrit à l'oral soigné.</summary>
    Natural,
    /// <summary>Le plus court possible sans perdre d'information.</summary>
    Concise,
}

/// <summary>Ce qu'on fait au texte sélectionné dans l'application au premier plan.</summary>
public enum SelectionTransformKind
{
    Rephrase,
    Correct,
    Translate,
    Structure,
}

/// <summary>Une langue cible de traduction.</summary>
public sealed record TranslationLanguage(string Code, string Name);

public static class DictationModes
{
    /// <summary>L'ordre du menu et du raccourci « mode suivant ».</summary>
    public static IReadOnlyList<DictationModeKind> All { get; } =
    [
        DictationModeKind.AppStyle, DictationModeKind.Raw, DictationModeKind.Corrected,
        DictationModeKind.Professional, DictationModeKind.Natural, DictationModeKind.Concise,
    ];

    public static IReadOnlyList<SelectionTransformKind> Transforms { get; } =
    [
        SelectionTransformKind.Rephrase, SelectionTransformKind.Correct, SelectionTransformKind.Translate, SelectionTransformKind.Structure,
    ];

    public static IReadOnlyList<TranslationLanguage> TranslationLanguages { get; } =
    [
        new("en", "anglais"), new("fr", "français"), new("es", "espagnol"), new("de", "allemand"),
        new("it", "italien"), new("pt", "portugais"), new("nl", "néerlandais"), new("ja", "japonais"),
        new("zh", "chinois"),
    ];

    public static TranslationLanguage Language(string? code) =>
        TranslationLanguages.FirstOrDefault(language => string.Equals(language.Code, code, StringComparison.OrdinalIgnoreCase)) ?? TranslationLanguages[0];

    /// <summary>Le nom stocké dans smart-dictation.json (stable, indépendant du libellé).</summary>
    public static string Id(this DictationModeKind mode) => mode switch
    {
        DictationModeKind.AppStyle => "app-style",
        DictationModeKind.Raw => "raw",
        DictationModeKind.Corrected => "corrected",
        DictationModeKind.Professional => "professional",
        DictationModeKind.Natural => "natural",
        DictationModeKind.Concise => "concise",
        _ => "app-style",
    };

    /// <summary>Un nom inconnu ou absent garde le comportement d'avant : le style de l'application.</summary>
    public static DictationModeKind ModeFromId(string? id) =>
        All.FirstOrDefault(mode => string.Equals(mode.Id(), id?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Id(this SelectionTransformKind transform) => transform switch
    {
        SelectionTransformKind.Rephrase => "rephrase",
        SelectionTransformKind.Correct => "correct",
        SelectionTransformKind.Translate => "translate",
        SelectionTransformKind.Structure => "structure",
        _ => "rephrase",
    };

    public static SelectionTransformKind? TransformFromId(string? id) =>
        Transforms.Cast<SelectionTransformKind?>().FirstOrDefault(transform => string.Equals(transform!.Value.Id(), id?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Label(this DictationModeKind mode) => mode switch
    {
        DictationModeKind.AppStyle => "Style de l’application",
        DictationModeKind.Raw => "Brute",
        DictationModeKind.Corrected => "Corrigée",
        DictationModeKind.Professional => "Professionnelle",
        DictationModeKind.Natural => "Naturelle",
        DictationModeKind.Concise => "Concise",
        _ => "",
    };

    public static string Description(this DictationModeKind mode) => mode switch
    {
        DictationModeKind.AppStyle => "Le style choisi pour chaque application, comme avant.",
        DictationModeKind.Raw => "Les mots reconnus, sans retouche par l’IA. Rien ne quitte le PC.",
        DictationModeKind.Corrected => "Orthographe, grammaire et ponctuation corrigées, vos mots gardés.",
        DictationModeKind.Professional => "Un ton professionnel et des phrases complètes.",
        DictationModeKind.Natural => "Un ton naturel et fluide, sans hésitations.",
        DictationModeKind.Concise => "L’essentiel, en moins de mots.",
        _ => "",
    };

    public static string Label(this SelectionTransformKind transform) => transform switch
    {
        SelectionTransformKind.Rephrase => "Reformuler",
        SelectionTransformKind.Correct => "Corriger l’orthographe et la grammaire",
        SelectionTransformKind.Translate => "Traduire",
        SelectionTransformKind.Structure => "Structurer des notes",
        _ => "",
    };

    /// <summary>Ce que l'orbe affiche pendant le travail du modèle.</summary>
    public static string WorkingLabel(this SelectionTransformKind transform) => transform switch
    {
        SelectionTransformKind.Rephrase => "reformulation…",
        SelectionTransformKind.Correct => "correction…",
        SelectionTransformKind.Translate => "traduction…",
        SelectionTransformKind.Structure => "mise en forme des notes…",
        _ => "transformation…",
    };

    /// <summary>Le mode passe par un modèle distant (tous sauf « Brute » et « Style de l'application », qui suit le style).</summary>
    public static bool NeedsModel(this DictationModeKind mode) => mode is not (DictationModeKind.AppStyle or DictationModeKind.Raw);

    /// <summary>Le mode suivant, pour le raccourci qui fait défiler les modes.</summary>
    public static DictationModeKind Next(this DictationModeKind mode)
    {
        var index = All.ToList().IndexOf(mode);
        return All[(index + 1) % All.Count];
    }

    // MARK: consignes par défaut (modifiables dans smart-dictation.json et dans la fenêtre Dictée intelligente)

    /// <summary>La clé d'une consigne personnalisée : « mode.corrected », « transform.translate »…</summary>
    public static string PromptKey(this DictationModeKind mode) => $"mode.{mode.Id()}";

    public static string PromptKey(this SelectionTransformKind transform) => $"transform.{transform.Id()}";

    /// <summary>Les clés qu'on peut personnaliser, dans l'ordre de la fenêtre.</summary>
    public static IReadOnlyList<string> CustomizablePromptKeys { get; } =
        All.Where(NeedsModel).Select(mode => mode.PromptKey()).Concat(Transforms.Select(transform => transform.PromptKey())).ToList();

    public static string PromptLabel(string key)
    {
        foreach (var mode in All) if (mode.PromptKey() == key) return $"Mode {mode.Label()}";
        foreach (var transform in Transforms) if (transform.PromptKey() == key) return transform.Label();
        return key;
    }

    /// <summary>La consigne par défaut d'une clé, vide pour une clé inconnue.</summary>
    public static string DefaultPrompt(string key)
    {
        foreach (var mode in All) if (mode.PromptKey() == key) return mode.DefaultPrompt();
        foreach (var transform in Transforms) if (transform.PromptKey() == key) return transform.DefaultPrompt();
        return "";
    }

    public static string DefaultPrompt(this DictationModeKind mode) => mode switch
    {
        DictationModeKind.Corrected =>
            "Corrige l’orthographe, la grammaire, les accords et la ponctuation du texte dicté. Garde les mots, l’ordre et le ton de la personne ; retire seulement les hésitations (euh, hum) et les faux départs.",
        DictationModeKind.Professional =>
            "Réécris le texte dicté dans un ton professionnel et courtois : phrases complètes, vocabulaire précis, aucune familiarité. Garde toutes les informations, n’ajoute ni formule de politesse ni signature qui n’ont pas été dites.",
        DictationModeKind.Natural =>
            "Réécris le texte dicté pour qu’il se lise naturellement, comme un texte écrit avec soin : phrases fluides, hésitations et répétitions retirées, ton de la personne gardé. N’ajoute aucune information.",
        DictationModeKind.Concise =>
            "Réécris le texte dicté de la façon la plus concise possible : supprime les répétitions et les détours, garde toutes les informations utiles et le sens exact. N’ajoute rien.",
        _ => "",
    };

    public static string DefaultPrompt(this SelectionTransformKind transform) => transform switch
    {
        SelectionTransformKind.Rephrase =>
            "Reformule le texte pour qu’il soit plus clair et mieux écrit, sans changer son sens, son ton ni sa langue. N’ajoute aucune information.",
        SelectionTransformKind.Correct =>
            "Corrige l’orthographe, la grammaire, les accords, la conjugaison et la ponctuation du texte. Ne change ni les mots justes, ni le style, ni la mise en forme.",
        SelectionTransformKind.Translate =>
            "Traduis le texte en {langue}. Garde le sens, le ton, la mise en forme, les noms propres et le code tels quels.",
        SelectionTransformKind.Structure =>
            "Transforme ces notes brutes en texte structuré et lisible : un titre court si c’est utile, des paragraphes ou des listes à puces, les idées regroupées par thème. Garde toutes les informations et la langue des notes. Écris en texte simple avec des tirets pour les listes.",
        _ => "",
    };
}
