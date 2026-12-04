// La cohérence de l’application selon ce qui est configuré (Mission G, 4 décembre 2026) : une seule table dit quelle
// fonction demande quoi, et la même phrase l’explique partout (paramètres, encoche, légendes). Sans IA, le launcher, la
// dictée brute, les notes, les liens rapides, les extraits et le presse-papiers restent entiers ; sans Obsidian, les notes
// restent locales. Une fonction qui demande une configuration absente ne se lance pas à moitié : elle explique ce qui
// manque et propose le bouton qui le configure.
//
// Inventaire complet des écrans vérifiés : windows/docs/coherence-capacites.md.

namespace OpenClicky.Core.Setup;

/// <summary>Une fonction visible de l’application, pour l’audit de cohérence.</summary>
public enum AppFunction
{
    // Sans aucune configuration
    Launcher,
    RawDictation,
    Notes,
    Quicklinks,
    Snippets,
    ClipboardHistory,
    FileSearch,
    // Fournisseur IA
    AssistantWritten,
    AssistantVoice,
    ScreenQuestion,
    MarkArea,
    Drawings,
    PointerGuidance,
    SmartDictation,
    // Obsidian
    Tasks,
    ObsidianMemory,
    // Pley Sync
    SyncBetweenPcs,
}

/// <summary>Ce qui manque pour une fonction, dit simplement, avec la configuration qui le règle.</summary>
public sealed record MissingRequirement(AppFunction Function, SetupFeature Needs, string Title, string Explanation, string ActionLabel);

public static class CapabilityRequirements
{
    /// <summary>Ce que chaque fonction demande. Une fonction absente de la table ne demande rien.</summary>
    public static IReadOnlyList<SetupFeature> Needs(AppFunction function) => function switch
    {
        AppFunction.AssistantWritten or AppFunction.ScreenQuestion or AppFunction.MarkArea or AppFunction.Drawings
            or AppFunction.PointerGuidance or AppFunction.SmartDictation => [SetupFeature.AiProvider],
        // Parler à l’assistant : il faut qu’il réponde, et qu’il entende (un modèle sur le PC ; la reconnaissance de
        // Windows reste un repli possible, réglé dans Dictée).
        AppFunction.AssistantVoice => [SetupFeature.AiProvider, SetupFeature.SpeechRecognition],
        AppFunction.Tasks or AppFunction.ObsidianMemory => [SetupFeature.Obsidian],
        AppFunction.SyncBetweenPcs => [SetupFeature.Sync],
        _ => [],
    };

    /// <summary>Les fonctions qui marchent sans rien configurer (aucune IA, aucun modèle, aucun coffre).</summary>
    public static IReadOnlyList<AppFunction> WorkWithoutSetup { get; } =
        Enum.GetValues<AppFunction>().Where(function => Needs(function).Count == 0).ToList();

    public static bool IsAvailable(AppFunction function, SetupCapabilities capabilities) =>
        Needs(function).All(capabilities.Has);

    /// <summary>Le premier manque d’une fonction (le fournisseur IA d’abord), ou null quand elle est disponible.</summary>
    public static MissingRequirement? Missing(AppFunction function, SetupCapabilities capabilities)
    {
        foreach (var feature in Needs(function))
        {
            if (!capabilities.Has(feature)) return Describe(function, feature);
        }
        return null;
    }

    /// <summary>
    /// Une question à l’assistant quand rien ne peut y répondre : la phrase à afficher, ou null quand un fournisseur répond.
    /// L’assistant s’arrête alors avant toute capture d’écran (rien n’est capturé pour être jeté). Avec le compte hébergé
    /// d’OpenClicky (jamais dans PleyCompanion), un invité peut encore être créé : la question continue.
    /// </summary>
    public static string? AskBlockedSentence(Providers.ProviderRoute route, bool hostedAccountsEnabled) =>
        !hostedAccountsEnabled && route.Kind == Providers.ProviderRouteKind.Unavailable
            ? route.Sentence ?? Providers.ProviderRouter.NeedsAnthropicKeySentence
            : null;

    /// <summary>
    /// La ligne de raccourcis du menu de la zone de notification : elle ne propose que ce qui marche maintenant. Parler à
    /// l’assistant (Ctrl + Win) seulement s’il répond et entend, lui écrire (Double Ctrl) s’il répond, sinon le launcher.
    /// La dictée est toujours là.
    /// </summary>
    public static string ShortcutHint(SetupCapabilities capabilities, string dictationKeyLabel)
    {
        var dictate = $"{dictationKeyLabel} pour dicter";
        if (IsAvailable(AppFunction.AssistantVoice, capabilities)) return $"Maintenez Ctrl + Win pour parler · {dictate}";
        if (IsAvailable(AppFunction.AssistantWritten, capabilities)) return $"Double Ctrl pour écrire à l’assistant · {dictate}";
        return $"Alt + Espace pour le launcher · {dictate}";
    }

    /// <summary>
    /// Le « i » de l’encoche : ce que fait PleyCompanion, sans promettre l’assistant quand aucun fournisseur IA ne répond.
    /// Avec un fournisseur, le texte habituel (IslandTexts.ExplainMessage) ; sans, la dictée et le launcher, puis comment
    /// ajouter l’IA.
    /// </summary>
    public static string ExplainMessage(SetupCapabilities capabilities, Shortcuts.DictationHotkey dictationKey, string? assistantName = null)
    {
        if (capabilities.HasAiProvider) return Companion.IslandTexts.ExplainMessage(dictationKey, assistantName);
        var name = Configuration.AssistantName.Cleaned(assistantName);
        if (name is null || string.Equals(name, Configuration.AssistantName.Default, StringComparison.OrdinalIgnoreCase)) name = Companion.IslandTexts.ProductName;
        return $"Bonjour, je suis {name}. Maintenez {Companion.IslandTexts.KeyName(dictationKey)} pour dicter dans n’importe quelle application, "
            + "et ouvrez le launcher avec Alt + Espace : applications, fichiers, notes, extraits et presse-papiers. "
            + "Pour me poser des questions sur votre écran, ajoutez un fournisseur IA dans Paramètres › Fournisseurs IA.";
    }

    /// <summary>Le titre court d’une fonction, dans les phrases d’explication.</summary>
    public static string Name(AppFunction function) => function switch
    {
        AppFunction.Launcher => "Le launcher",
        AppFunction.RawDictation => "La dictée",
        AppFunction.Notes => "Pley Notes",
        AppFunction.Quicklinks => "Les liens rapides",
        AppFunction.Snippets => "Les extraits",
        AppFunction.ClipboardHistory => "L’historique du presse-papiers",
        AppFunction.FileSearch => "La recherche de fichiers",
        AppFunction.AssistantWritten => "L’assistant écrit",
        AppFunction.AssistantVoice => "L’assistant vocal",
        AppFunction.ScreenQuestion => "Les questions sur l’écran",
        AppFunction.MarkArea => "Les questions sur une zone de l’écran",
        AppFunction.Drawings => "Les dessins explicatifs",
        AppFunction.PointerGuidance => "Le guidage par le curseur",
        AppFunction.SmartDictation => "La reformulation de la dictée",
        AppFunction.Tasks => "Pley Tasks",
        AppFunction.ObsidianMemory => "La mémoire dans Obsidian",
        _ => "La synchronisation entre vos PC",
    };

    private static MissingRequirement Describe(AppFunction function, SetupFeature feature) => feature switch
    {
        SetupFeature.AiProvider => new(function, feature, "Un fournisseur IA est nécessaire",
            $"{Name(function)} {(IsPlural(function) ? "demandent" : "demande")} un fournisseur IA. Connectez votre abonnement ChatGPT, une clé Claude, OpenRouter ou un autre fournisseur : la fonction sera disponible aussitôt. Le launcher, la dictée, les notes et les extraits fonctionnent déjà sans IA.",
            "Configurer un fournisseur IA"),
        SetupFeature.SpeechRecognition => new(function, feature, "Un modèle vocal est nécessaire",
            $"{Name(function)} {(IsPlural(function) ? "demandent" : "demande")} un modèle de reconnaissance vocale sur ce PC. Vous pouvez aussi écrire à l’assistant avec Double Ctrl.",
            "Télécharger un modèle vocal"),
        SetupFeature.Obsidian => new(function, feature, "Un coffre Obsidian est nécessaire",
            $"{Name(function)} {(IsPlural(function) ? "s’appuient" : "s’appuie")} sur un coffre Obsidian. Vos notes Pley Notes, elles, fonctionnent déjà sans Obsidian.",
            "Connecter Obsidian"),
        _ => new(function, feature, "Pley Sync n’est pas configuré",
            $"{Name(function)} demande de configurer Pley Sync une fois sur ce PC.",
            "Configurer Pley Sync"),
    };

    private static bool IsPlural(AppFunction function) => Name(function).StartsWith("Les ", StringComparison.Ordinal);
}
