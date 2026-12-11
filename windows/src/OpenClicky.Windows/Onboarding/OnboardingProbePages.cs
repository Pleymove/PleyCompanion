// Les pages d’étape de la sonde de la CI (--pley-smoke-onboarding), avec des services simulés : aucun profil, aucun
// réseau, aucun téléchargement. Chaque mission remplace seulement SA ligne réservée ci-dessous (une ligne vide les
// sépare, pour que les fusions ne se gênent pas). L’application réelle enregistre ses pages dans AppComposition.

using OpenClicky.Core.Onboarding;

namespace OpenClicky.Windows.Onboarding;

internal static class OnboardingProbePages
{
    public static void Register(OnboardingStepPages pages, IOnboardingServices services)
    {
        // Étapes 1, 2, 4 et 7 (mission C) : bienvenue, launcher, notes, fin.
        Steps.OnboardingCorePages.Register(pages, services);

        // Étape 3 « voice » (mission D).
        pages.Register(Voice.VoiceOnboardingProbe.Page);

        // Étape 5 « ai » (mission E) : démonstrations, fournisseur simulé (scénario PLEY_PROBE_AI), jamais de réseau.
        pages.Register(Ai.OnboardingAiProbe.Page());

        // Étape 6 « memory » (mission F) : la vraie page, sur un profil et un coffre temporaires.
        pages.Register(new PersonalSpace.MemoryOnboardingPage(PersonalSpace.PersonalSpaceProbe.OnboardingServices));
    }

    /// <summary>
    /// Après la capture d’une étape : une mission peut faire défiler les états de sa page et les capturer.
    /// <paramref name="capture"/>(« nom ») dessine la fenêtre telle qu’elle est sous « accueil-NN-etape-nom-ÉCHELLE.png ».
    /// </summary>
    public static async Task AfterCaptureAsync(OnboardingStep step, OnboardingWindow window, Func<string, Task> capture)
    {
        // Étape 3 « voice » (mission D).
        if (step == OnboardingStep.Voice) await Voice.VoiceOnboardingProbe.CaptureStatesAsync(window, capture);

        // Étape 5 « ai » (mission E) : fournisseurs avancés dépliés, fournisseur vérifié (essai vocal), essai écrit.
        if (step == OnboardingStep.Ai) await Ai.OnboardingAiProbe.CaptureStatesAsync(window, capture);

        // Étape 6 « memory » (mission F) : les neuf pages de la visite Obsidian.
        if (step == OnboardingStep.Memory) await PersonalSpace.PersonalSpaceProbe.CaptureStatesAsync(window, capture);

        await Task.CompletedTask;
    }
}
