// Les pages d’étape de la sonde de la CI (--pley-smoke-onboarding), avec des services simulés : aucun profil, aucun
// réseau, aucun téléchargement. Chaque mission remplace seulement SA ligne réservée ci-dessous (une ligne vide les
// sépare, pour que les fusions ne se gênent pas). L’application réelle enregistre ses pages dans AppComposition.

namespace OpenClicky.Windows.Onboarding;

internal static class OnboardingProbePages
{
    public static void Register(OnboardingStepPages pages, IOnboardingServices services)
    {
        // Étapes 1, 2, 4 et 7 (mission C) : bienvenue, launcher, notes, fin.
        Steps.OnboardingCorePages.Register(pages, services);

        // Étape 3 « voice » (mission D) : remplacer ce commentaire par pages.Register(...).

        // Étape 5 « ai » (mission E) : démonstrations, fournisseur simulé (scénario PLEY_PROBE_AI), jamais de réseau.
        pages.Register(new Ai.OnboardingAiPage(Ai.OnboardingAiProbe.Create()));

        // Étape 6 « memory » (mission F) : remplacer ce commentaire par pages.Register(...).
    }
}
