// Step 6 of the welcome, « Donnez une mémoire à votre assistant » (mission F, 4 December 2026): why Obsidian is worth
// it, said honestly (no self-training model; the vault stays on the PC; excerpts leave only if allowed), then the
// button « Configurer mon espace Obsidian » that turns the page into the Obsidian mini-tour (ObsidianTourView), in the
// same window. Opened as the « visite Obsidian » (OnboardingTour.Obsidian, from the settings or the Espace personnel),
// the page starts directly with the mini-tour. The step is optional: « Suivant » and « Passer » always work.
// It counts as achieved only when the tour's real check succeeded (VaultCheckup).

using System.Windows;
using System.Windows.Controls;
using OpenClicky.Core.Onboarding;
using OpenClicky.Core.PersonalSpace;
using OpenClicky.Core.PleyMemory;
using OpenClicky.Windows.Onboarding;
using static OpenClicky.Windows.PersonalSpace.PersonalSpaceUi;

namespace OpenClicky.Windows.PersonalSpace;

internal sealed class MemoryOnboardingPage(Func<PersonalSpaceServices?> services) : IOnboardingStepPage
{
    private ContentControl? container;
    private OnboardingStepHost? host;

    public OnboardingStep Step => OnboardingStep.Memory;

    public OnboardingPage? Texts(OnboardingStepHost host) => new(
        MemoryStepTexts.Title,
        MemoryStepTexts.Lead,
        [],
        [],
        MemoryStepTexts.Spoken);

    public FrameworkElement Enter(OnboardingStepHost host)
    {
        this.host = host;
        container = new ContentControl { Focusable = false };
        if (host.Tour == OnboardingTour.Obsidian && services() is not null) ShowTour(restart: false);
        else ShowIntroduction();
        return container;
    }

    public void Leave()
    {
        if (container is not null) container.Content = null;
        container = null;
        host = null;
    }

    private void ShowIntroduction()
    {
        if (container is null || host is null) return;
        host.SetNextEnabled(true);
        var stack = new StackPanel();
        stack.Children.Add(Features(MemoryStepTexts.Benefits));
        stack.Children.Add(Card(Text(MemoryStepTexts.Honesty, "Pley.Body"), 4));
        stack.Children.Add(Card(Caption(MemoryStepTexts.Privacy, 0), 8));
        var available = services();
        var vault = available?.VaultPath;
        if (vault is not null && ObsidianVault.Check(vault).IsUsable)
            stack.Children.Add(Margin(OpenClicky.Windows.Theme.PleyTheme.Message(OpenClicky.Windows.Theme.PleyMessageKind.Success, MemoryStepTexts.AlreadySet, vault)));
        stack.Children.Add(Caption(MemoryStepTexts.WithoutAi, 10));
        if (available is null)
        {
            stack.Children.Add(Caption("La configuration d’Obsidian n’est pas disponible dans cette fenêtre.", 10));
        }
        else
        {
            var setup = Button("Pley.Button.Primary", MemoryStepTexts.SetupButton, () => ShowTour(restart: false));
            stack.Children.Add(Actions(setup));
        }
        stack.Children.Add(Caption(MemoryStepTexts.Optional, 6));
        container.Content = stack;
    }

    private static FrameworkElement Margin(FrameworkElement element)
    {
        element.Margin = new Thickness(0, 10, 0, 0);
        return element;
    }

    private void ShowTour(bool restart)
    {
        if (container is null || host is null || services() is not { } available) return;
        var stepHost = host;
        // The mini-tour has its own Précédent / Suivant: the welcome's are kept for the welcome itself.
        stepHost.SetNextEnabled(false);
        container.Content = new ObsidianTourView(available, new ObsidianTourHost(
            stepHost.Window,
            stepHost.ReduceMotion,
            Celebrate: message => { if (stepHost.IsCurrent) stepHost.Celebrate(message); },
            Verified: message => { if (stepHost.IsCurrent) stepHost.Succeeded(message); },
            Say: sentence => { if (stepHost.IsCurrent) stepHost.Say(sentence); },
            Leave: () =>
            {
                if (!stepHost.IsCurrent) return;
                if (stepHost.Tour == OnboardingTour.Obsidian)
                {
                    stepHost.SetNextEnabled(true);
                    stepHost.Next();
                    return;
                }
                ShowIntroduction();
            }), restart);
    }
}
