// Port of NotchHUDPanels.swift's NotchVoiceDestination: what the island says about the dictation
// engine (the voice pill's call to action) and where its button leads.

using OpenClicky.Core.Dictation;
using OpenClicky.Core.Settings;

namespace OpenClicky.Core.Companion;

public static class IslandVoiceDestination
{
    /// <summary>Null when the engine can run; otherwise the pill's call to action, naming what is missing.</summary>
    public static string? BlockedPillLabel(DictationEngineChoice engine, string? unavailableReason)
    {
        if (unavailableReason is null) return null;
        return engine switch
        {
            DictationEngineChoice.Sarvam => "Ajouter la clé Sarvam ›",
            // Downloaded but pinned to a language it doesn't hear: downloading again would not help.
            DictationEngineChoice.Parakeet => unavailableReason == DictationEngineResolver.ParakeetLanguageNotHeardReason
                ? "Choisir une langue comprise par Parakeet ›"
                : "Télécharger Parakeet ›",
            DictationEngineChoice.Moonshine => unavailableReason == DictationEngineResolver.MoonshineLanguageNotHeardReason
                ? "Choisir l’anglais ou la détection automatique ›"
                : "Choisir un autre moteur ›",
            _ => "Configurer la dictée ›",
        };
    }

    public enum SetupDestination { AccountSettings, KeySettings, DictationSettings, LanguageSettings }

    /// <summary>Where the engine is fixed, given why it can't run (null: it can, and the pill opens the engines).</summary>
    public static SetupDestination Destination(DictationEngineChoice engine, string? unavailableReason)
    {
        if (unavailableReason is null) return SetupDestination.DictationSettings;
        if (unavailableReason is DictationEngineResolver.ParakeetLanguageNotHeardReason or DictationEngineResolver.MoonshineLanguageNotHeardReason)
            return SetupDestination.LanguageSettings;
        if (engine.IsOnDevice()) return SetupDestination.DictationSettings;
        // A missing key is added on Fournisseurs IA; a missing sign-in on Account.
        if (engine == DictationEngineChoice.Sarvam || unavailableReason == DictationEngineResolver.NeedsOwnKeyReason) return SetupDestination.KeySettings;
        return SetupDestination.AccountSettings;
    }

    /// <summary>The warning's button, named for the page it really opens.</summary>
    public static string ButtonTitle(DictationEngineChoice engine, string? unavailableReason) => Destination(engine, unavailableReason) switch
    {
        SetupDestination.AccountSettings => "Ouvrir les clés API",
        SetupDestination.KeySettings => "Ajouter une clé",
        SetupDestination.DictationSettings => "Ouvrir les réglages de dictée",
        _ => "Ouvrir les réglages de langue",
    };

    public static DictationSettingsPage SetupPage(DictationEngineChoice engine, string? unavailableReason) => Destination(engine, unavailableReason) switch
    {
        SetupDestination.AccountSettings => DictationSettingsPage.Account,
        SetupDestination.KeySettings => DictationSettingsPage.Account,
        _ => DictationSettingsPage.Dictation,
    };
}
