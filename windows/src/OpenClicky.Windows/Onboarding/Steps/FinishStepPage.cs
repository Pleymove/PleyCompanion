// Étape 7 — Vous êtes prêt : le récapitulatif de ce qui fonctionne déjà et de ce qui peut encore être configuré
// (OnboardingRecap, calculé sur ce qui est réellement installé), la note de démonstration à garder ou supprimer si la
// personne n’a pas encore choisi, et où relancer chaque visite. Rien n’est obligatoire : « Terminer la présentation »
// reste toujours possible. « Précédent » et « Revoir la présentation » sont des boutons du cadre.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OpenClicky.Core.Configuration;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.Settings;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.Onboarding.OnboardingUi;

namespace OpenClicky.Windows.Onboarding.Steps;

internal sealed class FinishStepPage : IOnboardingStepPage
{
    public OnboardingStep Step => OnboardingStep.Finish;

    public FrameworkElement Enter(OnboardingStepHost host)
    {
        var services = host.Services;
        var panel = new StackPanel();
        OnboardingCapabilities capabilities;
        try
        {
            capabilities = services.Capabilities();
        }
        catch (Exception error)
        {
            AppLog.Write($"onboarding: capabilities unreadable ({error.GetType().Name})");
            capabilities = new OnboardingCapabilities(false, false, false, false, false);
        }
        var items = OnboardingRecap.Build(capabilities, host.Session.WasAchieved);
        panel.Children.Add(Section("Prêt à l’emploi"));
        foreach (var item in items.Where(item => item.Ready)) panel.Children.Add(Row(host, item));
        var later = items.Where(item => !item.Ready).ToArray();
        if (later.Length > 0)
        {
            panel.Children.Add(Section("À configurer quand vous voulez"));
            foreach (var item in later) panel.Children.Add(Row(host, item));
        }

        if (host.Session.DemoNoteId is { } demo && services.Notes.Store.Find(demo) is { IsDeleted: false })
        {
            panel.Children.Add(Section("Votre note de démonstration"));
            panel.Children.Add(Actions(
                MakeButton("Pley.Button.Secondary", "Garder la note", () =>
                {
                    services.Notes.Store.Keep(demo);
                    host.Session.DemoNoteId = null;
                    host.Refresh();
                }),
                MakeButton("Pley.Button.Ghost", "Supprimer la note de démonstration", () =>
                {
                    services.Notes.Store.MoveToBin(demo);
                    host.Session.DemoNoteId = null;
                    host.Refresh();
                })));
        }

        panel.Children.Add(Text("Vous pourrez relancer la présentation, la visite IA ou la visite Obsidian à tout moment dans Paramètres › Général.", "Pley.Caption", 10));
        return panel;
    }

    public void Leave() { }

    private static Border Row(OnboardingStepHost host, OnboardingRecapItem item)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var mark = Glyph(item.Ready ? "" : "", 16, item.Ready ? "Pley.Success" : "Pley.Accent");
        mark.Margin = new Thickness(0, 0, 14, 0);
        grid.Children.Add(mark);
        var text = new StackPanel();
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        heading.Children.Add(Styled(new TextBlock { Text = item.Title }, "Pley.Heading.Title"));
        var state = new Border { Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(8, 1, 8, 1), CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center };
        state.SetResourceReference(Border.BackgroundProperty, item.Ready ? "Pley.Success.Surface" : "Pley.Info.Surface");
        var stateText = Styled(new TextBlock { Text = item.Ready ? (item.Achieved ? "Prêt · essayé" : "Prêt") : "À configurer", FontSize = 11 }, "Pley.Caption");
        stateText.SetResourceReference(TextBlock.ForegroundProperty, item.Ready ? "Pley.Success" : "Pley.Text.Secondary");
        state.Child = stateText;
        heading.Children.Add(state);
        text.Children.Add(heading);
        text.Children.Add(Text(item.Detail, "Pley.Body.Secondary", 0));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        if (item.Action != OnboardingRecapAction.None && item.ActionLabel.Length > 0)
        {
            var button = MakeButton(item.Ready ? "Pley.Button.Ghost" : "Pley.Button.Secondary", item.ActionLabel, () => Run(host, item.Action), $"{item.ActionLabel} : {item.Title}");
            button.VerticalAlignment = VerticalAlignment.Center;
            button.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(button, 2);
            grid.Children.Add(button);
        }
        var card = Card(grid);
        card.Margin = new Thickness(0, 0, 0, 8);
        AutomationProperties.SetName(card, $"{item.Title}, {(item.Ready ? "prêt" : "à configurer")}. {item.Detail}");
        return card;
    }

    /// <summary>Configurer depuis la fin : revenir à l’étape qui le fait quand elle est dans la visite, sinon ouvrir l’endroit qui le fait.</summary>
    private static void Run(OnboardingStepHost host, OnboardingRecapAction action)
    {
        var services = host.Services;
        switch (action)
        {
            case OnboardingRecapAction.OpenLauncher:
                services.OpenLauncher();
                break;
            case OnboardingRecapAction.OpenNotes:
                var store = services.Notes.Store;
                if (store.Notes.FirstOrDefault(note => note.Id != Core.Notes.PleyNotesStore.ScratchpadId) is { } recent) services.Notes.Open(recent.Id);
                else services.Notes.Create("");
                break;
            case OnboardingRecapAction.SetUpVoice:
                if (host.HasStep(OnboardingStep.Voice)) host.GoTo(OnboardingStep.Voice);
                else services.OpenSettings(DictationSettingsPage.Recognition);
                break;
            case OnboardingRecapAction.SetUpProvider:
                if (host.HasStep(OnboardingStep.Ai)) host.GoTo(OnboardingStep.Ai);
                else services.Providers.OpenProviderSettings();
                break;
            case OnboardingRecapAction.SetUpObsidian:
                if (host.HasStep(OnboardingStep.Memory)) host.GoTo(OnboardingStep.Memory);
                else services.ShowObsidianSetup();
                break;
            case OnboardingRecapAction.SetUpSync:
                services.ShowSync();
                break;
        }
    }
}
