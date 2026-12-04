// Les pages d’étape du cadre de l’accueil (mission C) : bienvenue, défi du launcher, première note et fin. Enregistrées
// par OnboardingModule dans l’application et par OnboardingProbePages dans la sonde.

namespace OpenClicky.Windows.Onboarding.Steps;

internal static class OnboardingCorePages
{
    public static void Register(OnboardingStepPages pages, IOnboardingServices services)
    {
        pages.Register(new WelcomeStepPage());
        pages.Register(new LauncherStepPage());
        pages.Register(new NotesStepPage());
        pages.Register(new FinishStepPage());
    }
}
