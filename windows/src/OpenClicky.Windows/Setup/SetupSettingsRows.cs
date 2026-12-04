// Paramètres, lignes de la Mission G (SetupSettingsItems) : les cartes « Personnaliser votre expérience » en tête de
// Général, « Réafficher les suggestions » avec les visites, et l’avis « Un fournisseur IA est nécessaire » en tête des
// sections de l’assistant. Les cartes se redessinent quand l’une est masquée (ici ou depuis l’encoche) ou quand une
// fonction est configurée ailleurs.

using System.Windows;
using OpenClicky.Core.Setup;
using OpenClicky.Core.Settings;
using OpenClicky.Windows.Setup;

namespace OpenClicky.Windows.AppWindow;

internal sealed partial class SettingsRowFactory
{
    private static Func<Action, IDisposable> SetupChanges => Changes.Event(
        handler => { if (SetupSuggestionCenter.Shared is { } center) center.Changed += handler; },
        handler => { if (SetupSuggestionCenter.Shared is { } center) center.Changed -= handler; });

    private UIElement? SetupRow(SettingsItem item, string query)
    {
        switch (item.Id)
        {
            case SetupSettingsItems.SuggestionsId:
                return new LiveContent(() => SetupSuggestionCenter.Shared is { } center
                    ? SetupSuggestionsPanel.Build(center.Current(), center.DismissedCount, query, center.Act, center.Dismiss, center.ShowDismissedAgain)
                    : new FrameworkElement(), SetupChanges);
            case SetupSettingsItems.ShowAgainId:
                return new LiveContent(() =>
                {
                    var dismissed = SetupSuggestionCenter.Shared?.DismissedCount ?? 0;
                    var detail = dismissed switch
                    {
                        0 => "Aucune suggestion masquée. Les cartes « Personnaliser votre expérience » apparaissent en haut de cette page tant qu’une fonction facultative reste à configurer.",
                        1 => "Une suggestion masquée. La réafficher en haut de cette page.",
                        _ => $"{dismissed} suggestions masquées. Les réafficher en haut de cette page.",
                    };
                    return Ui.Card(Ui.Row(item.Title, detail, query,
                        Ui.Button("Réafficher", () => SetupSuggestionCenter.Shared?.ShowDismissedAgain(), isEnabled: dismissed > 0)));
                }, SetupChanges);
            case SetupSettingsItems.NeedsAiTalkingId:
            case SetupSettingsItems.NeedsAiDrawingsId:
                return new LiveContent(() =>
                {
                    var center = SetupSuggestionCenter.Shared;
                    var missing = center is null ? null : CapabilityRequirements.Missing(SetupSettingsItems.FunctionOf(item.Id), center.ReadCapabilities());
                    // Un fournisseur vient d’être configuré : l’avis disparaît sans attendre qu’on rouvre la page.
                    return missing is null
                        ? new FrameworkElement()
                        : SetupSuggestionsPanel.RequirementNotice(missing, query, () => actions.ShowSettings(DictationSettingsPage.Account));
                }, SetupChanges);
            default:
                return null;
        }
    }
}
