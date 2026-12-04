// Le contrat d’étape de l’accueil (refonte du 4 décembre 2026).
//
// La fenêtre d’accueil (OnboardingWindow) possède le cadre : illustration, titre, texte, indicateur de progression,
// « Précédent », « Passer », « Suivant », célébrations, sauvegarde de la progression et récapitulatif. Le contenu
// interactif d’une étape vient d’une page (IOnboardingStepPage), écrite dans son propre fichier par la mission qui
// possède la fonctionnalité, et enregistrée par une seule ligne :
//
//   - dans l’application : AppComposition, juste après la création de l’accueil
//       onboarding.Pages.Register(new Voice.VoiceOnboardingPage(...));
//   - dans la sonde de la CI : OnboardingProbePages.Register, sur la ligne réservée à l’étape.
//
// Étapes et propriétaires :
//   Welcome, Launcher, Notes, Finish  → mission C (Onboarding/Steps/*.cs)
//   Voice  « voice »                   → mission D (Onboarding/Voice/**)
//   Ai     « ai »                      → mission E (Onboarding/Ai/**)
//   Memory « memory »                  → mission F (PersonalSpace/**)
// Sans page enregistrée, la fenêtre montre un contenu de repli (OnboardingFallbackPages) qui garde la fonction
// d’avant : modèles vocaux et essai de dictée, fournisseur IA, Pley Memory et Obsidian.
//
// Règles d’une page :
//   - Enter construit le contenu (sur le fil de l’interface) ; Leave libère tout (abonnements, minuteurs, dictée,
//     téléchargement suivi) : il est appelé quand on quitte l’étape et quand la fenêtre se ferme.
//   - Ne jamais simuler une réussite : host.Succeeded seulement quand l’exercice a vraiment fonctionné.
//   - Ne jamais proposer un exercice dont les prérequis manquent : expliquer, et proposer de les installer.
//   - Textes en français, au vouvoiement ; composants et clés Pley.* (PleyTheme), réglage Réduire les animations
//     respecté (host.ReduceMotion).

using System.Windows;
using System.Windows.Threading;
using OpenClicky.Core.Onboarding;

namespace OpenClicky.Windows.Onboarding;

/// <summary>Le contenu interactif d’une étape de l’accueil.</summary>
internal interface IOnboardingStepPage
{
    OnboardingStep Step { get; }

    /// <summary>
    /// Titre, introduction, points et phrase dite, si la page veut remplacer ceux d’OnboardingTexts.For(Step) (par
    /// exemple selon ce qui est installé). Lu à chaque entrée dans l’étape.
    /// </summary>
    OnboardingPage? Texts(OnboardingStepHost host) => null;

    /// <summary>On entre dans l’étape : le contenu placé sous le texte de l’étape.</summary>
    FrameworkElement Enter(OnboardingStepHost host);

    /// <summary>On quitte l’étape ou la fenêtre se ferme : tout ce que Enter a ouvert est libéré.</summary>
    void Leave();
}

/// <summary>Ce que la fenêtre d’accueil donne à une page pendant qu’elle est affichée.</summary>
internal sealed class OnboardingStepHost
{
    private readonly Action<string> celebrate;
    private readonly Action<bool> setNextEnabled;
    private readonly Action next;
    private readonly Action refresh;
    private readonly Func<bool> isCurrent;
    private readonly OnboardingSession session;

    internal OnboardingStepHost(
        OnboardingStep step,
        OnboardingSession session,
        IOnboardingServices services,
        Window window,
        bool reduceMotion,
        Action<string> celebrate,
        Action<bool> setNextEnabled,
        Action next,
        Action refresh,
        Func<bool> isCurrent)
    {
        Step = step;
        this.session = session;
        Services = services;
        Window = window;
        ReduceMotion = reduceMotion;
        this.celebrate = celebrate;
        this.setNextEnabled = setNextEnabled;
        this.next = next;
        this.refresh = refresh;
        this.isCurrent = isCurrent;
    }

    public OnboardingStep Step { get; }

    /// <summary>Les services de l’application (modèles vocaux, essai de dictée, fournisseurs, paramètres…).</summary>
    public IOnboardingServices Services { get; }

    /// <summary>La fenêtre d’accueil, pour poser une fenêtre enfant (Owner) ou revenir devant.</summary>
    public Window Window { get; }

    public Dispatcher Dispatcher => Window.Dispatcher;

    /// <summary>Réduire les animations (réglage de PleyCompanion ou préférence de Windows) : pas de mouvement.</summary>
    public bool ReduceMotion { get; }

    /// <summary>La personne a laissé la lecture à voix haute.</summary>
    public bool VoiceOn => session.Voice;

    /// <summary>Visite en cours : présentation générale, visite IA ou visite Obsidian.</summary>
    public OnboardingTour Tour => session.Tour;

    /// <summary>L’exercice de l’étape a déjà réussi (dans ce passage ou un précédent).</summary>
    public bool WasAchieved => session.WasAchieved(Step);

    /// <summary>False dès que la personne a quitté l’étape : un résultat qui arrive après ne touche plus à l’affichage.</summary>
    public bool IsCurrent => isCurrent();

    /// <summary>
    /// L’exercice a vraiment réussi : l’étape est notée réussie (récapitulatif, progression) et une petite célébration
    /// se joue avec ce message. Rien ne se rejoue si l’étape avait déjà réussi.
    /// </summary>
    public void Succeeded(string message)
    {
        if (session.Achieve(Step)) celebrate(message);
    }

    /// <summary>Une célébration sans noter de réussite (une sous-étape d’un mini-accueil, par exemple).</summary>
    public void Celebrate(string message) => celebrate(message);

    /// <summary>Grise « Suivant » et « Passer » pendant une opération qui ne doit pas être quittée ; true les rend.</summary>
    public void SetNextEnabled(bool enabled) => setNextEnabled(enabled);

    /// <summary>Va à une autre étape de la visite (sans effet si elle n’en fait pas partie).</summary>
    public void GoTo(OnboardingStep step) => session.GoTo(step);

    /// <summary>L’étape fait partie de la visite en cours.</summary>
    public bool HasStep(OnboardingStep step) => session.Steps.Contains(step);

    /// <summary>Le passage en cours (réservé aux pages du cadre : note de démonstration, récapitulatif).</summary>
    internal OnboardingSession Session => session;

    /// <summary>Passe à l’étape suivante, comme « Suivant ».</summary>
    public void Next() => next();

    /// <summary>Reconstruit la page (Leave puis Enter), par exemple après un changement fait dans une autre fenêtre.</summary>
    public void Refresh() => refresh();

    /// <summary>Dit une phrase si la lecture à voix haute est active (Estelle, sinon une voix française du PC, sinon rien).</summary>
    public void Say(string sentence)
    {
        if (session.Voice) _ = Services.Narrator.SayAsync(sentence, voiceWanted: true);
    }
}

/// <summary>Les pages enregistrées, une par étape.</summary>
internal sealed class OnboardingStepPages
{
    private readonly Dictionary<OnboardingStep, IOnboardingStepPage> pages = [];

    /// <summary>Enregistre la page de son étape ; une seconde page pour la même étape remplace la première.</summary>
    public void Register(IOnboardingStepPage page) => pages[page.Step] = page;

    public bool TryGet(OnboardingStep step, out IOnboardingStepPage page) => pages.TryGetValue(step, out page!);

    public bool Has(OnboardingStep step) => pages.ContainsKey(step);
}
