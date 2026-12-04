// Les lignes des paramètres de la Mission G : les cartes « Personnaliser votre expérience » en tête de Général, le bouton
// « Réafficher les suggestions » avec les visites, et les avis « Un fournisseur IA est nécessaire » en tête des sections
// de l’assistant quand aucun fournisseur ne répond. SettingsCatalog les ajoute et SettingsLayout les place ; les lignes
// elles-mêmes sont dessinées par Windows/Setup/SetupSettingsRows.cs.

using OpenClicky.Core.Settings;

namespace OpenClicky.Core.Setup;

public static class SetupSettingsItems
{
    /// <summary>Le titre du groupe, déjà en français (SettingsSectionTitles l’affiche tel quel).</summary>
    public const string Group = SetupSuggestionTexts.SectionTitle;

    public const string SuggestionsId = "setup.suggestions";
    public const string ShowAgainId = "setup.showAgain";
    /// <summary>En tête de la section « Parler » de l’assistant.</summary>
    public const string NeedsAiTalkingId = "setup.needsAi.talking";
    /// <summary>En tête de la section « Dessins » de l’assistant.</summary>
    public const string NeedsAiDrawingsId = "setup.needsAi.drawings";

    /// <summary>La fonction que chaque avis explique.</summary>
    public static AppFunction FunctionOf(string itemId) => itemId == NeedsAiDrawingsId ? AppFunction.Drawings : AppFunction.AssistantWritten;

    public static IReadOnlyList<SettingsItem> Items(Func<SetupSuggestionCenter?>? center = null)
    {
        var current = center ?? (() => SetupSuggestionCenter.Shared);
        string[] setup = ["suggestions", "personnaliser", "configurer", "configuration", "expérience", "fournisseur", "obsidian", "sync", "modèle vocal"];
        bool HasCards() => current() is { } shared && (shared.Current().Count > 0 || shared.DismissedCount > 0);
        bool NeedsAi() => current() is { } shared && !shared.ReadCapabilities().HasAiProvider;
        return
        [
            new SettingsItem
            {
                Id = SuggestionsId, Title = SetupSuggestionTexts.SectionTitle, Detail = SetupSuggestionTexts.SectionIntro,
                Keywords = setup, IsRelevant = HasCards,
            },
            new SettingsItem
            {
                Id = ShowAgainId, Title = "Suggestions de configuration",
                Detail = "Réaffiche les cartes « Personnaliser votre expérience » que vous avez masquées.",
                Keywords = [.. setup, "réafficher", "masquées", "cartes"], IsRelevant = () => current() is not null,
            },
            new SettingsItem
            {
                Id = NeedsAiTalkingId, Title = "Un fournisseur IA est nécessaire",
                Detail = CapabilityRequirements.Missing(AppFunction.AssistantWritten, SetupCapabilities.None)!.Explanation,
                Keywords = ["ia", "fournisseur", "assistant", "clé", "chatgpt", "claude"], IsRelevant = NeedsAi,
            },
            new SettingsItem
            {
                Id = NeedsAiDrawingsId, Title = "Un fournisseur IA est nécessaire",
                Detail = CapabilityRequirements.Missing(AppFunction.Drawings, SetupCapabilities.None)!.Explanation,
                Keywords = ["ia", "fournisseur", "dessins", "clé"], IsRelevant = NeedsAi,
            },
        ];
    }
}
