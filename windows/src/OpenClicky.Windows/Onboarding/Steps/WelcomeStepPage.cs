// Étape 1 — Bienvenue dans PleyCompanion : ce qu’est l’application, en quatre tuiles, et la promesse qu’elle fonctionne
// sans fournisseur IA ni Obsidian. « Commencer » est le bouton principal du cadre.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OpenClicky.Core.Onboarding;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.Onboarding.OnboardingUi;

namespace OpenClicky.Windows.Onboarding.Steps;

internal sealed class WelcomeStepPage : IOnboardingStepPage
{
    private static readonly (string Glyph, string Title, string Detail)[] Tiles =
    [
        ("", "Trouver", "Applications, fichiers, calculs et liens en quelques lettres."),
        ("", "Dicter", "Vos mots s’écrivent pendant que vous parlez, sur votre PC."),
        ("", "Noter", "Des notes flottantes, toujours à portée de main."),
        ("", "Être guidé", "Avec un fournisseur IA : questions, écran et accompagnement."),
    ];

    public OnboardingStep Step => OnboardingStep.Welcome;

    public FrameworkElement Enter(OnboardingStepHost host)
    {
        var panel = new StackPanel();
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 12) };
        foreach (var (glyph, title, detail) in Tiles)
        {
            var tile = new StackPanel();
            tile.Children.Add(Glyph(glyph, 20));
            tile.Children.Add(Styled(new TextBlock { Text = title, Margin = new Thickness(0, 8, 0, 4) }, "Pley.Heading.Title"));
            tile.Children.Add(Text(detail, "Pley.Caption", 0));
            var card = Card(tile);
            card.Margin = new Thickness(0, 0, 10, 0);
            AutomationProperties.SetName(card, $"{title} : {detail}");
            grid.Children.Add(card);
        }
        panel.Children.Add(grid);
        panel.Children.Add(Message(PleyMessageKind.Info, "Aucun compte, aucun abonnement obligatoire.",
            "Le launcher, la dictée locale et les notes fonctionnent dès maintenant. L’assistant IA et Obsidian sont facultatifs : vous les configurerez si vous le souhaitez."));
        return panel;
    }

    public void Leave() { }
}
