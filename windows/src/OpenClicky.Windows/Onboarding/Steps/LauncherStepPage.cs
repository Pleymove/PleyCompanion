// Étape 2 — Trouvez tout instantanément : le défi « Découvrir Pley ». La personne ouvre Alt + Espace, tape « Découvrir
// Pley » et choisit le résultat. La commande (Core/Onboarding/DiscoverPleyLauncherProvider) n’ouvre rien : elle prévient
// l’accueil, qui note la réussite et joue la célébration (OnboardingWindow.CelebrateFromOutside), puis redessine cette
// page. Rien n’est validé autrement : ni un clic ici, ni une recherche sans sélection. « Passer » reste toujours possible.

using System.Windows;
using System.Windows.Controls;
using OpenClicky.Core.Onboarding;
using OpenClicky.Windows.Theme;
using static OpenClicky.Windows.Onboarding.OnboardingUi;

namespace OpenClicky.Windows.Onboarding.Steps;

internal sealed class LauncherStepPage : IOnboardingStepPage
{
    public OnboardingStep Step => OnboardingStep.Launcher;

    public FrameworkElement Enter(OnboardingStepHost host)
    {
        var panel = new StackPanel();
        var challenge = new StackPanel();
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var badge = Glyph(host.WasAchieved ? "" : "", 16, host.WasAchieved ? "Pley.Success" : "Pley.Accent");
        badge.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(badge, Dock.Left);
        heading.Children.Add(badge);
        heading.Children.Add(Styled(new TextBlock { Text = OnboardingTexts.LauncherChallengeTitle, VerticalAlignment = VerticalAlignment.Center }, "Pley.Heading.Title"));
        challenge.Children.Add(heading);
        challenge.Children.Add(Numbered(OnboardingTexts.LauncherChallenge));
        challenge.Children.Add(Text(OnboardingTexts.LauncherChallengeHint, "Pley.Caption", 0));
        panel.Children.Add(Card(challenge));

        if (host.WasAchieved)
        {
            panel.Children.Add(Message(PleyMessageKind.Success, OnboardingTexts.LauncherSucceeded, OnboardingTexts.LauncherAlreadyDone));
        }
        else
        {
            panel.Children.Add(Message(PleyMessageKind.Info, "En attente de votre essai…",
                "Appuyez sur Alt + Espace depuis n’importe où. Si le raccourci est déjà pris par une autre application, choisissez-en un autre dans le launcher, ou passez cette étape."));
            panel.Children.Add(Actions(MakeButton("Pley.Button.Ghost", "Ouvrir le launcher pour moi", host.Services.OpenLauncher,
                "Ouvrir le launcher pour moi, puis taper Découvrir Pley")));
        }
        return panel;
    }

    public void Leave() { }
}
